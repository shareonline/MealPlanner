using MealPlanner.Application;
using System.Text.Json;

namespace MealPlanner.WebApi.Hosting;

// One household, one outstanding generation. Jobs live only as long as the initiating request.
public sealed class LocalKitchenAgent(TimeProvider clock)
{
    private readonly object gate = new();
    private DateTimeOffset seen;
    private DateTimeOffset containerCodexSeen;
    private DateTimeOffset jsonWorkerSeen;
    private bool requiresContainerCodex;
    private AgentJob? job;
    private sealed record Reply(WeekRecipes? Menu = null, JsonElement? Json = null);
    private TaskCompletionSource<Reply>? result;
    private bool claimed;

    public bool Online { get { lock (gate) return clock.GetUtcNow() - seen <= TimeSpan.FromSeconds(20); } }
    public bool ContainerOnline { get { lock (gate) return clock.GetUtcNow() - containerCodexSeen <= TimeSpan.FromSeconds(20); } }
    public bool ContainerConfigured
    {
        get { lock (gate) return containerCodexSeen != default || File.Exists("/etc/systemd/system/mealplanner-codex.service"); }
    }

    public AgentJob? Claim(bool containerCodex = false, bool jsonResults = false)
    {
        lock (gate)
        {
            seen = clock.GetUtcNow();
            if (containerCodex) containerCodexSeen = seen;
            if (containerCodex && jsonResults) jsonWorkerSeen = seen;
            if (job is null || claimed || (requiresContainerCodex && !containerCodex) || (job.JsonResult && !jsonResults)) return null;
            claimed = true;
            return job;
        }
    }

    public async Task<WeekRecipes?> TryGenerateAsync(string prompt, CancellationToken ct, int days = 7, bool containerCodexOnly = false)
        => (await Dispatch(prompt, ct, days, containerCodexOnly, false))?.Menu;

    public async Task<JsonElement> GenerateJsonAsync(string prompt, CancellationToken ct)
        => (await Dispatch(prompt, ct, 0, true, true))?.Json
            ?? throw new PlannerException(503, "Containerens Codex-agent er offline eller skal opdateres med mealplanner update.");

    private async Task<Reply?> Dispatch(string prompt, CancellationToken ct, int days, bool containerCodexOnly, bool jsonResult)
    {
        TaskCompletionSource<Reply> pending;
        lock (gate)
        {
            if (job is not null) throw PlannerException.Conflict("The local agent is already preparing a week.");
            var lastSeen = jsonResult ? jsonWorkerSeen : containerCodexOnly ? containerCodexSeen : seen;
            if (clock.GetUtcNow() - lastSeen > TimeSpan.FromSeconds(20)) return null;
            job = new(Guid.NewGuid(), prompt, days, jsonResult);
            requiresContainerCodex = containerCodexOnly;
            claimed = false;
            result = pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        try { return await pending.Task.WaitAsync(TimeSpan.FromSeconds(175), ct); }
        catch (TimeoutException) { throw new PlannerException(504, "The local agent did not finish in time."); }
        finally { lock (gate) { job = null; result = null; } }
    }

    public void Complete(Guid id, WeekRecipes? menu)
    {
        Finish(id, menu is null ? null : new Reply(Menu: menu));
    }

    public void CompleteJson(Guid id, JsonElement json) => Finish(id, new Reply(Json: json));

    private void Finish(Guid id, Reply? reply)
    {
        lock (gate)
        {
            if (!claimed || job?.Id != id || result is null || result.Task.IsCompleted)
                throw PlannerException.Missing("Active generation");
            if (reply is null || (job.JsonResult ? reply.Json?.ValueKind != JsonValueKind.Object : reply.Menu?.Recipes.Length != job.Days))
                result.SetException(new PlannerException(502, "Agenten kunne ikke levere det ønskede resultat."));
            else result.SetResult(reply);
        }
    }
}

public sealed record AgentJob(Guid Id, string Prompt, int Days, bool JsonResult = false);
