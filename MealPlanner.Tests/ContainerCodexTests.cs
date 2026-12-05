using MealPlanner.Application;
using MealPlanner.WebApi.Hosting;
using Xunit;

namespace MealPlanner.Tests;

public sealed class ContainerCodexTests
{
    [Fact]
    public async Task OnlyTheContainerCanClaimItsTestAndFailureReleasesTheQueue()
    {
        var agent = new LocalKitchenAgent(TimeProvider.System);
        agent.Claim();
        Assert.Null(await agent.TryGenerateAsync("test", CancellationToken.None, 1, containerCodexOnly: true));

        agent.Claim(containerCodex: true);
        var test = agent.TryGenerateAsync("test", CancellationToken.None, 1, containerCodexOnly: true);
        Assert.Null(agent.Claim());
        var busy = await Assert.ThrowsAsync<PlannerException>(() => agent.TryGenerateAsync("week", CancellationToken.None));
        Assert.Equal(409, busy.Status);
        var job = Assert.IsType<AgentJob>(agent.Claim(containerCodex: true));
        Assert.Equal(1, job.Days);
        agent.Complete(job.Id, null);
        Assert.Equal(502, (await Assert.ThrowsAsync<PlannerException>(() => test)).Status);

        using var cancel = new CancellationTokenSource();
        var week = agent.TryGenerateAsync("week", cancel.Token);
        Assert.Equal(7, Assert.IsType<AgentJob>(agent.Claim()).Days);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => week);
    }
}
