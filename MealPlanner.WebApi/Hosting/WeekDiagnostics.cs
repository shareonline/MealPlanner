using System.Text.Json;
using MealPlanner.Application;
using Microsoft.AspNetCore.Mvc.Filters;
using MealPlanner.Infrastructure.Planning;

namespace MealPlanner.WebApi.Hosting;

public sealed record WeekEvent(DateTimeOffset At, string Code, int? Count);
public sealed record WeekReport(Guid Id, DateOnly Week, string Action, string Source, bool Photos,
    DateTimeOffset Started, string Status, WeekEvent[] Events, DateTimeOffset? LastHeartbeat = null,
    DateTimeOffset? Finished = null, int? HttpStatus = null, string? Reason = null, string? RequestHash = null,
    CodexOptions? RequestedCodex = null);

// Only server-defined codes, validated model options, dates and counts. Never store prompts, credentials or CLI output.
public sealed class WeekDiagnostics
{
    private readonly object gate = new();
    private readonly List<WeekReport> runs = [];
    private readonly string? file;
    private readonly TimeProvider clock;
    private readonly ILogger<WeekDiagnostics> log;
    public DateTimeOffset Started { get; }

    public WeekDiagnostics(TimeProvider clock, ILogger<WeekDiagnostics> log)
    {
        this.clock = clock;
        this.log = log;
        Started = clock.GetUtcNow();
        if (Environment.GetEnvironmentVariable("STATE_DIRECTORY") is not {Length: > 0} dir) return;
        file = Path.Combine(dir, "week-diagnostics.json");
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > 4_000_000) return;
            foreach (var run in (JsonSerializer.Deserialize<WeekReport[]>(File.ReadAllText(file)) ?? []).Take(20))
                runs.Add(run.Status == "running" ? run with { Status = "interrupted", Finished = Started, Reason = "restart" } : run);
            Persist();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        { log.LogWarning("Cannot restore week diagnostics ({Error})", e.GetType().Name); }
    }

    private void Persist()
    {
        if (file is null) return;
        try
        {
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(runs.Take(20)));
            File.Move(file + ".tmp", file, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { log.LogWarning("Cannot save week diagnostics ({Error})", e.GetType().Name); }
    }

    public WeekReport[] Snapshot() { lock (gate) return runs.ToArray(); }

    public Guid Begin(DateOnly week, string action, string source, bool photos, Guid? requestId = null, string? requestHash = null)
    {
        lock (gate)
        {
            if ((action == "test" || requestHash != null) &&
                runs.Any(r => (r.Action == "test" || r.RequestHash != null) && r.Status == "running"))
                throw new PlannerException(409, "Der kører allerede en ugeopgave.", "active_job");
            var id = requestId ?? Guid.NewGuid();
            runs.Insert(0, new(id, week, action, source, photos, clock.GetUtcNow(), "running", [], RequestHash: requestHash));
            if (runs.Count > 20)
            {
                var old = runs.FindLastIndex(r => r.Status != "running");
                if (old >= 0) runs.RemoveAt(old);
            }
            Persist();
            return id;
        }
    }

    internal void Update(Guid id, Func<WeekReport, DateTimeOffset, WeekReport> change, bool persist = true)
    {
        lock (gate)
        {
            var index = runs.FindIndex(r => r.Id == id && r.Status == "running");
            if (index < 0) return;
            runs[index] = change(runs[index], clock.GetUtcNow());
            if (persist) Persist();
        }
    }
}

public sealed class WeekActivity(WeekDiagnostics journal)
{
    public Guid Id { get; set; }
    private int heartbeats;
    public void RecordCodex(CodexOptions? options)
    {
        if (Id != Guid.Empty) journal.Update(Id, (r,t) => r with { RequestedCodex = options ?? new() }, persist: false);
    }
    public void Step(string code, int? count = null)
    {
        if (Id != Guid.Empty) journal.Update(Id, (r,t) => r with { Events = [..r.Events, new(t,code,count)] });
    }
    public void Heartbeat()
    {
        if (Id != Guid.Empty) journal.Update(Id, (r,t) => r with { LastHeartbeat = t }, persist: Interlocked.Increment(ref heartbeats) % 5 == 1);
    }
    public void End(Exception? error = null)
    {
        var status = error == null || error is OperationCanceledException ? (int?)null : ApiExceptionHandler.Describe(error).Status;
        var reason = error switch {
            null => null,
            OperationCanceledException => "cancelled",
            PlannerException {Target: "provider_config" or "provider_auth" or "provider_limit" or
                "provider_rejected" or "provider_unavailable" or "provider_timeout"} e => e.Target,
            PlannerException {Target:"photo_source"} => "photos_missing",
            PlannerException {Target:"household_exclusions"} => "household_exclusions",
            PlannerException {Target:"dinner_requirement"} => "dinner_requirement",
            PlannerException {Target:"worker_update" or "cli_model" or "cli_network" or "cli_login" or "cli_quota" or "cli_rate_limit" or "cli_io" or "cli_exit"} e => e.Target,
            PlannerException {Target:"local_agent",Status:409} => "agent_busy",
            PlannerException {Target:"local_agent",Status:503} => "no_pickup",
            PlannerException {Target:"local_agent",Status:504} => "timeout",
            PlannerException {Target:"local_agent"} => "agent_failed",
            PlannerException {Status:409} => "conflict",
            PlannerException {Status:422 or 400} => "invalid_recipe",
            PlannerException {Status:502} => "invalid_reply",
            PlannerException {Status:503 or 504} => "provider_unavailable",
            _ when status == 409 => "conflict",
            _ => "unexpected"
        };
        journal.Update(Id,(r,t) => r with { Status = error == null ? "ok" : "failed", Finished = t,
            HttpStatus = status, Reason = reason });
    }
}

public sealed class TraceWeekAttribute : ActionFilterAttribute
{
    public override async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var args = context.ActionArguments;
        args.TryGetValue("input", out var input);
        args.TryGetValue("source", out var selected);
        args.TryGetValue("withPhotos", out var withPhotos);
        var edit = input as WeekEdit;
        var source = edit?.Source ?? selected as string;
        if (source is not ("local" or "provider" or "auto") || edit != null && edit.Action is not ("week" or "day"))
        { await next(); return; }
        var services = context.HttpContext.RequestServices;
        var activity = services.GetRequiredService<WeekActivity>();
        var photos = edit?.WithPhotos ?? withPhotos as bool? ?? true;
        activity.Id = services.GetRequiredService<WeekDiagnostics>().Begin((DateOnly)args["start"]!,
            edit?.Action ?? "generate",source,photos);
        try { var result = await next(); activity.End(result.Exception); }
        catch (Exception e) { activity.End(e); throw; }
    }
}
