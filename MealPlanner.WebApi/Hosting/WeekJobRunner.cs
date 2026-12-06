using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
using MealPlanner.Application;
using MealPlanner.Infrastructure.Planning;

namespace MealPlanner.WebApi.Hosting;

// Accept the command before calling photo sources or an agent. Only application shutdown cancels accepted work.
public sealed class WeekJobRunner(WeekDiagnostics journal, IServiceScopeFactory scopes, ILogger<WeekJobRunner> log) : BackgroundService
{
    private sealed record Work(Guid Id, DateOnly Start, WeekEdit Input);
    private readonly Channel<Work> queue = Channel.CreateBounded<Work>(1);
    private readonly object gate = new();

    public WeekReport Status(DateOnly start, Guid id)
        => journal.Snapshot().FirstOrDefault(r => r.Id == id && r.Week == start && r.RequestHash != null)
            ?? throw new PlannerException(410, "Status for denne opgave er ikke længere tilgængelig. Kontrollér ugeplanen.", "job_gone");

    public WeekReport Start(Guid id, DateOnly start, WeekEdit input)
    {
        if (id == Guid.Empty || start.DayNumber > DateOnly.MaxValue.DayNumber - 6 ||
            input.Source is not ("local" or "auto" or "provider") || input.Expected is null ||
            input.Action is not ("generate" or "week" or "day") || input.Action == "generate" && input.Expected.Length != 0 ||
            input.Action == "day" && (input.Date is null || input.Date < start || input.Date > start.AddDays(6)))
            throw PlannerException.Invalid("Ugyldig anmodning om AI-planlægning.");
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input)));
        lock (gate)
        {
            var runs = journal.Snapshot();
            if (runs.FirstOrDefault(r => r.Id == id) is {} prior)
            {
                if (prior.Week == start && prior.RequestHash == hash) return prior;
                throw PlannerException.Conflict("Opgavens id tilhører en anden anmodning.");
            }
            if (runs.Any(r => r.RequestHash != null && r.Status == "running"))
                throw new PlannerException(409, "Der kører allerede en planlægning.", "active_job");
            journal.Begin(start, input.Action, input.Source, input.WithPhotos, id, hash);
            queue.Writer.TryWrite(new(id, start, input));
            return Status(start, id);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var work in queue.Reader.ReadAllAsync(stoppingToken))
        {
            await using var scope = scopes.CreateAsyncScope();
            var trace = scope.ServiceProvider.GetRequiredService<WeekActivity>();
            trace.Id = work.Id;
            try
            {
                var planning = scope.ServiceProvider.GetRequiredService<WeekPlanning>();
                await planning.RunJob(work.Start, work.Input, stoppingToken);
                trace.End();
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                journal.Update(work.Id, (r,t) => r with { Status = "interrupted", Finished = t, Reason = "restart" });
            }
            catch (Exception ex)
            {
                trace.End(ex);
                log.LogWarning("Planning job {Id} ended with {Error}", work.Id, ex.GetType().Name);
            }
        }
    }
}
