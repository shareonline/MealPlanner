using MealPlanner.Application;
using System.Text.Json;

namespace MealPlanner.WebApi.Hosting;

// One household, one outstanding agent assignment. Week jobs own their assignment across client reconnects.
public sealed class LocalKitchenAgent(TimeProvider clock)
{
    private readonly object gate = new();
    private DateTimeOffset seen, containerCodexSeen, jsonWorkerSeen, externalJsonSeen;
    private Pending? active;
    private readonly Queue<Guid> delivered = new();
    private string? containerRelease;
    private sealed record Reply(WeekRecipes? Menu = null, JsonElement? Json = null);
    private sealed class Pending(AgentJob job, bool containerOnly, WeekActivity? activity)
    {
        public WeekActivity? Activity { get; } = activity;
        public AgentJob Job { get; } = job;
        public bool ContainerOnly { get; } = containerOnly;
        public bool ClaimedByContainer { get; set; }
        public bool CanReturnJson { get; set; }
        public Guid? ClaimId { get; set; }
        public long LastContact { get; set; }
        public AgentJob Assignment => ClaimedByContainer ? Job : Job with { Codex = null };
        public TaskCompletionSource Pickup { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<Reply> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private bool Recent(DateTimeOffset contact) => contact != default && clock.GetUtcNow() - contact <= TimeSpan.FromSeconds(30);
    public bool Online { get { lock (gate) return Recent(seen); } }
    public bool ContainerOnline { get { lock (gate) return Recent(containerCodexSeen); } }
    public bool ContainerSupportsJson { get { lock (gate) return Recent(jsonWorkerSeen); } }
    public bool ExternalSupportsJson { get { lock (gate) return Recent(externalJsonSeen); } }
    public bool ContainerBusy { get { lock (gate) return active is { ClaimedByContainer: true } p && !p.Result.Task.IsCompleted; } }
    public bool ContainerConfigured
    {
        get { lock (gate) return containerCodexSeen != default || File.Exists("/etc/systemd/system/mealplanner-codex.service"); }
    }

    public object DiagnosticStatus()
    {
        lock (gate) return new { online = Recent(seen), containerOnline = Recent(containerCodexSeen),
            containerRelease, jsonCapable = Recent(jsonWorkerSeen),
            lastSeen = seen == default ? (DateTimeOffset?)null : seen,
            lastContainerSeen = containerCodexSeen == default ? (DateTimeOffset?)null : containerCodexSeen,
            busy = active != null, pickedUp = active?.Pickup.Task.IsCompleted ?? false, days = active?.Job.Days };
    }

    private void Contact(bool container, bool json)
    {
        seen = clock.GetUtcNow();
        if (container) containerCodexSeen = seen;
        if (container && json) jsonWorkerSeen = seen;
        if (!container && json) externalJsonSeen = seen;
    }

    public AgentJob? Claim(bool containerCodex = false, bool jsonResults = false, string? release = null, Guid? claimId = null)
    {
        lock (gate)
        {
            if (containerCodex)
                containerRelease = release is { Length: <= 32 } && System.Text.RegularExpressions.Regex.IsMatch(release, @"^v[0-9]+\.[0-9]+\.[0-9]+\z") ? release : null;
            Contact(containerCodex, jsonResults);
            if (active is not {} p || p.Result.Task.IsCompleted || (p.ContainerOnly && !containerCodex) ||
                (p.Job.JsonResult && !jsonResults)) return null;
            // Repeat only a lost pickup response. A new poll must never run the same CLI request again.
            if (claimId == Guid.Empty) claimId = null;
            if (p.Pickup.Task.IsCompleted)
                return claimId != null && p.ClaimId == claimId && p.ClaimedByContainer == containerCodex ? p.Assignment : null;
            p.ClaimedByContainer = containerCodex;
            p.CanReturnJson = jsonResults;
            p.ClaimId = claimId;
            p.LastContact = clock.GetTimestamp();
            if (containerCodex) p.Activity?.RecordCodex(p.Job.Codex);
            if (containerCodex && p.Job.Codex != null && claimId == null)
            {
                p.Activity?.Step("worker_update");
                p.Pickup.SetResult();
                p.Result.SetException(new PlannerException(502, "Opdatér containeragenten for at bruge modelvalg.", "worker_update"));
                return null;
            }
            p.Activity?.Step(containerCodex ? "container_picked_up" : "local_picked_up");
            p.Pickup.SetResult();
            return p.Assignment;
        }
    }

    private Pending Claimed(Guid id)
    {
        if (active is not {} p || p.Job.Id != id || !p.Pickup.Task.IsCompleted || p.Result.Task.IsCompleted)
            throw PlannerException.Missing("Active generation");
        Contact(p.ClaimedByContainer, p.CanReturnJson);
        p.LastContact = clock.GetTimestamp();
        return p;
    }

    public void Heartbeat(Guid id) { lock (gate) Claimed(id).Activity?.Heartbeat(); }

    public async Task<WeekRecipes?> TryGenerateAsync(string prompt, CancellationToken ct, int days = 7,
        bool containerCodexOnly = false, bool waitForWorker = false, WeekActivity? activity = null, CodexOptions? codex = null)
        => (await Dispatch(prompt, ct, days, containerCodexOnly, false, waitForWorker, activity, codex))?.Menu;

    public async Task<JsonElement> GenerateJsonAsync(string prompt, CancellationToken ct, CodexOptions? codex = null)
        => (await Dispatch(prompt, ct, 0, true, true, ContainerConfigured, codex: codex))?.Json
            ?? throw new PlannerException(503, "Containerens agent hentede ikke opgaven. Kontrollér agentens status og version med systemctl status mealplanner-codex --no-pager.");

    public async Task<JsonElement> GenerateWorkerJsonAsync(string prompt, CancellationToken ct)
        => (await Dispatch(prompt, ct, 0, false, true, false))?.Json
            ?? throw new PlannerException(503, "Den tilsluttede agent hentede ikke opgaven. Kontrollér, at den kører.");

    private async Task<Reply?> Dispatch(string prompt, CancellationToken ct, int days, bool containerOnly, bool json,
        bool waitForWorker, WeekActivity? activity = null, CodexOptions? codex = null)
    {
        Pending p;
        lock (gate)
        {
            if (active != null) throw new PlannerException(409, "Den lokale agent arbejder allerede på en opgave.", "local_agent");
            var contact = json ? (containerOnly ? jsonWorkerSeen : externalJsonSeen) : containerOnly ? containerCodexSeen : seen;
            if (!waitForWorker && !Recent(contact)) return null;
            activity?.Step(containerOnly ? "wait_container" : "wait_local");
            active = p = new(new(Guid.NewGuid(), prompt, days, json, Codex: codex), containerOnly, activity);
        }
        try
        {
            try { await p.Pickup.Task.WaitAsync(TimeSpan.FromSeconds(15), clock, ct); }
            catch (TimeoutException)
            {
                lock (gate)
                {
                    if (!p.Pickup.Task.IsCompleted) { activity?.Step("no_pickup"); active = null; return null; }
                }
            }
            // New workers send a heartbeat every six seconds. Keep the absolute cap even if the CLI hangs.
            var start = clock.GetTimestamp();
            var limit = TimeSpan.FromSeconds(days > 1 ? 330 : 185);
            while (!p.Result.Task.IsCompleted)
            {
                var remaining = limit - clock.GetElapsedTime(start);
                if (remaining <= TimeSpan.Zero) throw TimedOut();
                if (p.ClaimId != null)
                {
                    lock (gate)
                    {
                        if (p.Result.Task.IsCompleted) break;
                        var lease = TimeSpan.FromSeconds(45) - clock.GetElapsedTime(p.LastContact);
                        if (lease <= TimeSpan.Zero)
                        {
                            activity?.Step("agent_lost");
                            throw TimedOut();
                        }
                        if (lease < remaining) remaining = lease;
                    }
                }
                try { return await p.Result.Task.WaitAsync(remaining, clock, ct); }
                catch (TimeoutException) { /* Recheck the latest heartbeat under the lock. */ }
            }
            return await p.Result.Task;
        }
        finally { lock (gate) { if (active == p) active = null; } }
    }

    private static PlannerException TimedOut() => new(504, "Den lokale agent hentede opgaven, men nåede ikke at afslutte den.", "local_agent");

    public void Fail(Guid id, bool timedOut, string? reason = null)
    {
        lock (gate)
        {
            var p = Claimed(id);
            var code = timedOut ? "timeout" : reason is "cli_exit" or "cli_quota" or "cli_login" or "cli_rate_limit" or
                "cli_model" or "cli_network" or "invalid_json" or "cli_io" or "delivery" or "invalid_recipe" ? reason : "agent_failed";
            p.Activity?.Step(code);
            p.Result.SetException(timedOut ? TimedOut() :
                new PlannerException(502, "Agenten kunne ikke levere det ønskede resultat.", code.StartsWith("cli_", StringComparison.Ordinal) ? code : "local_agent"));
        }
    }

    public void Complete(Guid id, WeekRecipes? menu)
    {
        if (menu is null) { Fail(id, false); return; }
        Finish(id, new Reply(Menu: menu));
    }

    public void CompleteJson(Guid id, JsonElement json) => Finish(id, new Reply(Json: json));

    private void Finish(Guid id, Reply reply)
    {
        lock (gate)
        {
            // A worker can lose the HTTP acknowledgement after its result was accepted.
            if (delivered.Contains(id)) return;
            var p = Claimed(id);
            if (p.Job.JsonResult ? reply.Json?.ValueKind != JsonValueKind.Object : reply.Menu?.Recipes.Length != p.Job.Days)
                p.Result.SetException(new PlannerException(502, "Agenten kunne ikke levere det ønskede resultat.", "local_agent"));
            else
            {
                delivered.Enqueue(id);
                if (delivered.Count > 20) delivered.Dequeue();
                p.Activity?.Step("reply");
                p.Result.SetResult(reply);
            }
        }
    }
}

public sealed record AgentJob(Guid Id, string Prompt, int Days, bool JsonResult = false, bool Heartbeat = true,
    CodexOptions? Codex = null);
