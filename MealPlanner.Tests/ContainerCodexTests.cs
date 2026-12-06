using MealPlanner.Application;
using MealPlanner.WebApi.Hosting;
using Xunit;

namespace MealPlanner.Tests;

public sealed class ContainerCodexTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task LongRunningWorkerKeepsPresenceAndCanClaimTheNextJobAfterADelay()
    {
        var clock = new Clock();
        var agent = new LocalKitchenAgent(clock);
        agent.Claim(true);
        clock.Now += TimeSpan.FromMinutes(1);
        Assert.False(agent.ContainerOnline);
        var week = agent.TryGenerateAsync("week", CancellationToken.None, containerCodexOnly: true, waitForWorker: true);
        Assert.Null(agent.Claim());
        var job = Assert.IsType<AgentJob>(agent.Claim(true));
        Assert.False(job.JsonResult);
        Assert.True(agent.ContainerBusy);
        clock.Now += TimeSpan.FromMinutes(2);
        Assert.Throws<PlannerException>(() => agent.Heartbeat(Guid.NewGuid()));
        agent.Heartbeat(job.Id);
        Assert.True(agent.ContainerOnline);
        clock.Now += TimeSpan.FromMinutes(1);
        agent.Fail(job.Id, timedOut: true);
        Assert.Equal(504, (await Assert.ThrowsAsync<PlannerException>(() => week)).Status);
        Assert.True(agent.ContainerOnline);
        Assert.False(agent.ContainerBusy);
        var next = agent.TryGenerateAsync("next", CancellationToken.None, days: 1, containerCodexOnly: true);
        var replacement = Assert.IsType<AgentJob>(agent.Claim(true));
        Assert.NotEqual(job.Id, replacement.Id);
        Assert.Throws<PlannerException>(() => agent.Heartbeat(job.Id));
        agent.Fail(replacement.Id, timedOut: false);
        Assert.Equal(502, (await Assert.ThrowsAsync<PlannerException>(() => next)).Status);
    }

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
