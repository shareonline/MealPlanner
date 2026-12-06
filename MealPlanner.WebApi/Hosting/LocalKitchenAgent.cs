using MealPlanner.Application;
using System.Text.Json;

namespace MealPlanner.WebApi.Hosting;

// One household, one outstanding generation. Jobs live only as long as the initiating request.
public sealed class LocalKitchenAgent(TimeProvider clock)
{
    private readonly object gate = new();
    private DateTimeOffset seen, containerCodexSeen, jsonWorkerSeen;
    private Pending? active;
    private sealed record Reply(WeekRecipes? Menu = null, JsonElement? Json = null);
    private sealed class Pending(AgentJob job, bool containerOnly)
    {
        public AgentJob Job { get; } = job;
        public bool ContainerOnly { get; } = containerOnly;
        public bool ClaimedByContainer { get; set; }
        public bool CanReturnJson { get; set; }
        public TaskCompletionSource Pickup { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<Reply> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private bool Recent(DateTimeOffset contact) => contact != default && clock.GetUtcNow() - contact <= TimeSpan.FromSeconds(30);
    public bool Online { get { lock (gate) return Recent(seen); } }
    public bool ContainerOnline { get { lock (gate) return Recent(containerCodexSeen); } }
    public bool ContainerBusy { get { lock (gate) return active is { ClaimedByContainer: true } p && !p.Result.Task.IsCompleted; } }
    public bool ContainerConfigured
    {
        get { lock (gate) return containerCodexSeen != default || File.Exists("/etc/systemd/system/mealplanner-codex.service"); }
    }

    private void Contact(bool container, bool json)
    {
        seen = clock.GetUtcNow();
        if (container) containerCodexSeen = seen;
        if (container && json) jsonWorkerSeen = seen;
    }

    public AgentJob? Claim(bool containerCodex = false, bool jsonResults = false)
    {
        lock (gate)
        {
            Contact(containerCodex, jsonResults);
            if (active is not {} p || p.Pickup.Task.IsCompleted || (p.ContainerOnly && !containerCodex) ||
                (p.Job.JsonResult && !jsonResults)) return null;
            p.ClaimedByContainer = containerCodex;
            p.CanReturnJson = jsonResults;
            p.Pickup.SetResult();
            return p.Job;
        }
    }

    private Pending Claimed(Guid id)
    {
        if (active is not {} p || p.Job.Id != id || !p.Pickup.Task.IsCompleted || p.Result.Task.IsCompleted)
            throw PlannerException.Missing("Active generation");
        Contact(p.ClaimedByContainer, p.CanReturnJson);
        return p;
    }

    public void Heartbeat(Guid id) { lock (gate) Claimed(id); }

    public async Task<WeekRecipes?> TryGenerateAsync(string prompt, CancellationToken ct, int days = 7,
        bool containerCodexOnly = false, bool waitForWorker = false)
        => (await Dispatch(prompt, ct, days, containerCodexOnly, false, waitForWorker))?.Menu;

    public async Task<JsonElement> GenerateJsonAsync(string prompt, CancellationToken ct)
        => (await Dispatch(prompt, ct, 0, true, true, ContainerConfigured))?.Json
            ?? throw new PlannerException(503, "Containerens agent hentede ikke opgaven. Kontrollér agentens status og version med systemctl status mealplanner-codex --no-pager.");

    private async Task<Reply?> Dispatch(string prompt, CancellationToken ct, int days, bool containerOnly, bool json,
        bool waitForWorker)
    {
        Pending p;
        lock (gate)
        {
            if (active != null) throw new PlannerException(409, "Den lokale agent arbejder allerede på en opgave.", "local_agent");
            var contact = json ? jsonWorkerSeen : containerOnly ? containerCodexSeen : seen;
            if (!waitForWorker && !Recent(contact)) return null;
            active = p = new(new(Guid.NewGuid(), prompt, days, json), containerOnly);
        }
        try
        {
            try { await p.Pickup.Task.WaitAsync(TimeSpan.FromSeconds(15), clock, ct); }
            catch (TimeoutException)
            {
                lock (gate)
                {
                    if (!p.Pickup.Task.IsCompleted) { active = null; return null; }
                }
            }
            // Start the execution deadline at pickup. The worker allows five minutes for a full week.
            return await p.Result.Task.WaitAsync(TimeSpan.FromSeconds(days > 1 ? 320 : 175), clock, ct);
        }
        catch (TimeoutException) { throw TimedOut(); }
        finally { lock (gate) { if (active == p) active = null; } }
    }

    private static PlannerException TimedOut() => new(504, "Den lokale agent hentede opgaven, men nåede ikke at afslutte den.", "local_agent");

    public void Fail(Guid id, bool timedOut)
    {
        lock (gate) Claimed(id).Result.SetException(timedOut ? TimedOut() :
            new PlannerException(502, "Agenten kunne ikke levere det ønskede resultat.", "local_agent"));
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
            var p = Claimed(id);
            if (p.Job.JsonResult ? reply.Json?.ValueKind != JsonValueKind.Object : reply.Menu?.Recipes.Length != p.Job.Days)
                p.Result.SetException(new PlannerException(502, "Agenten kunne ikke levere det ønskede resultat.", "local_agent"));
            else p.Result.SetResult(reply);
        }
    }
}

public sealed record AgentJob(Guid Id, string Prompt, int Days, bool JsonResult = false, bool Heartbeat = true);
