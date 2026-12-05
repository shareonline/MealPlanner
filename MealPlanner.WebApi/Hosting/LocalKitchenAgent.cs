using MealPlanner.Application;

namespace MealPlanner.WebApi.Hosting;

// One household, one outstanding generation. Jobs live only as long as the initiating request.
public sealed class LocalKitchenAgent(TimeProvider clock)
{
    private readonly object gate = new();
    private DateTimeOffset seen;
    private AgentJob? job;
    private TaskCompletionSource<WeekRecipes>? result;
    private bool claimed;

    public bool Online { get { lock (gate) return clock.GetUtcNow() - seen <= TimeSpan.FromSeconds(20); } }

    public AgentJob? Claim()
    {
        lock (gate)
        {
            seen = clock.GetUtcNow();
            if (job is null || claimed) return null;
            claimed = true;
            return job;
        }
    }

    public async Task<WeekRecipes?> TryGenerateAsync(string prompt, CancellationToken ct, int days = 7)
    {
        TaskCompletionSource<WeekRecipes> pending;
        lock (gate)
        {
            if (job is not null) throw PlannerException.Conflict("The local agent is already preparing a week.");
            if (clock.GetUtcNow() - seen > TimeSpan.FromSeconds(20)) return null;
            job = new(Guid.NewGuid(), prompt, days);
            claimed = false;
            result = pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        try { return await pending.Task.WaitAsync(TimeSpan.FromSeconds(175), ct); }
        catch (TimeoutException) { throw new PlannerException(504, "The local agent did not finish in time."); }
        finally { lock (gate) { job = null; result = null; } }
    }

    public void Complete(Guid id, WeekRecipes? menu)
    {
        lock (gate)
        {
            if (!claimed || job?.Id != id || result is null || result.Task.IsCompleted)
                throw PlannerException.Missing("Active generation");
            if (menu is null || menu.Recipes.Length != job.Days) result.SetException(new PlannerException(502, "Agenten returnerede ikke det ønskede antal retter."));
            else result.SetResult(menu);
        }
    }
}

public sealed record AgentJob(Guid Id, string Prompt, int Days);
