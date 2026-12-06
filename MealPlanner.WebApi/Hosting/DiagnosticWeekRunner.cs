using System.Threading.Channels;
using MealPlanner.Infrastructure.Persistence;
using MealPlanner.Infrastructure.Planning;
using MealPlanner.Infrastructure.Recipes;

namespace MealPlanner.WebApi.Hosting;

public sealed class DiagnosticWeekRunner(WeekDiagnostics journal, IServiceScopeFactory scopes, ILogger<DiagnosticWeekRunner> log) : BackgroundService
{
    private sealed record Work(Guid Id, DateOnly Start, bool Photos, string Language);
    private readonly Channel<Work> queue = Channel.CreateUnbounded<Work>(new() { SingleReader = true });

    public Guid Start(DateOnly start, bool photos, string? language)
    {
        if (start.DayNumber > DateOnly.MaxValue.DayNumber - 6)
            throw MealPlanner.Application.PlannerException.Invalid("Ugyldig uge.");
        var id = journal.Begin(start, "test", "container", photos);
        queue.Writer.TryWrite(new(id, start, photos, language == "en" ? "en" : "da"));
        return id;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var work in queue.Reader.ReadAllAsync(stoppingToken))
        {
            await using var scope = scopes.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var trace = services.GetRequiredService<WeekActivity>();
            trace.Id = work.Id;
            try
            {
                var household = await services.GetRequiredService<SettingsService>().ReadAsync(stoppingToken);
                var kitchen = services.GetRequiredService<WeekKitchen>();
                var options = await kitchen.Photos(household, 7, work.Photos, stoppingToken);
                var (menu, _) = await kitchen.Suggest(DinnerPrompt.Build(work.Start, household, work.Language),
                    "container", 7, options, household, stoppingToken);
                var db = services.GetRequiredService<PlannerDbContext>();
                await using var tx = await db.Database.BeginTransactionAsync(stoppingToken);
                var dinners = await kitchen.StoreDinners(work.Start, menu, household, stoppingToken, options);
                if (options != null)
                {
                    var images = services.GetRequiredService<RecipeImageService>();
                    trace.Step("verify_images", dinners.Length);
                    foreach (var dinner in dinners) await images.ReadAsync(dinner.RecipeId, true, stoppingToken);
                }
                await tx.RollbackAsync(stoppingToken);
                trace.Step("rolled_back", dinners.Length);
                trace.End();
            }
            catch (Exception ex)
            {
                trace.End(ex);
                log.LogInformation("Diagnostic week {Id} ended with {Error}", work.Id, ex.GetType().Name);
            }
        }
    }
}
