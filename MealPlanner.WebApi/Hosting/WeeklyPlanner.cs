using MealPlanner.Infrastructure.Planning;

namespace MealPlanner.WebApi.Hosting;

public sealed class WeeklyPlanner(IServiceScopeFactory scopes, IConfiguration config, ILogger<WeeklyPlanner> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<GenerationService>()
                    .GenerateIfDueAsync(config.GetValue<bool>("OpenAI:UseForScheduledPlans"), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { log.LogWarning(ex, "Weekly meal plan generation will retry at the next check."); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
