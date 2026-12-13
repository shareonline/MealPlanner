using MealPlanner.Application;
using MealPlanner.WebApi.Hosting;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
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
    public async Task LostPickupCanBeReplayedWithoutRunningASecondJob()
    {
        var agent = new LocalKitchenAgent(TimeProvider.System);
        var claimId = Guid.NewGuid();
        var settings = new CodexOptions("gpt-6-luna", "low");
        agent.Claim(true, true);
        var task = agent.GenerateJsonAsync("prompt", TestContext.Current.CancellationToken, settings);
        var job = Assert.IsType<AgentJob>(agent.Claim(true, true, claimId: claimId));
        Assert.Equal(settings, job.Codex);
        Assert.Equal(job, agent.Claim(true, true, claimId: claimId));
        Assert.Null(agent.Claim(true, true, claimId: Guid.NewGuid()));
        Assert.Null(agent.Claim(false, true, claimId: claimId));
        agent.Heartbeat(job.Id);
        agent.CompleteJson(job.Id, System.Text.Json.JsonSerializer.SerializeToElement(new { ok = true }));
        Assert.True((await task).GetProperty("ok").GetBoolean());
        Assert.Null(agent.Claim(true, true, claimId: claimId));
        var external = agent.TryGenerateAsync("test", TestContext.Current.CancellationToken, codex: settings);
        var local = Assert.IsType<AgentJob>(agent.Claim(false, true, claimId: Guid.NewGuid()));
        Assert.Null(local.Codex);
        agent.Fail(local.Id, false);
        await Assert.ThrowsAsync<PlannerException>(() => external);
        var legacy = agent.GenerateJsonAsync("prompt", TestContext.Current.CancellationToken, settings);
        Assert.Null(agent.Claim(true, true));
        Assert.Equal("worker_update", (await Assert.ThrowsAsync<PlannerException>(() => legacy)).Target);
    }

    private sealed class DisconnectedClock : TimeProvider
    {
        private long elapsed;
        public override long GetTimestamp() => elapsed;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime == TimeSpan.FromSeconds(45))
            {
                elapsed += 46 * TimestampFrequency;
                dueTime = TimeSpan.FromMilliseconds(1);
            }
            return base.CreateTimer(callback, state, dueTime, period);
        }
    }

    [Fact]
    public async Task DeadWorkerReleasesQueueBeforeFullWeekDeadline()
    {
        var agent = new LocalKitchenAgent(new DisconnectedClock());
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        agent.Claim(true);
        var task = agent.TryGenerateAsync("week", cancel.Token);
        var job = Assert.IsType<AgentJob>(agent.Claim(true,claimId:Guid.NewGuid()));
        Assert.Equal(504, (await Assert.ThrowsAsync<PlannerException>(() => task)).Status);
        Assert.False(agent.ContainerBusy);
        Assert.Throws<PlannerException>(() => agent.Heartbeat(job.Id));
    }

    [Fact]
    public async Task SavedContainerOptionsReachProbeAndInvalidOverridesAreRejected()
    {
        await using var api = new ApiFixture();
        await api.InitializeAsync();
        var ct = TestContext.Current.CancellationToken;
        const string url = "/api/kitchen/connection";
        api.Agent.Claim(true, true);
        var status = (await api.Admin.GetFromJsonAsync<JsonObject>(url,ct))!;
        object Config(string? model, string? effort) => new { provider="environment", model="", endpoint="",
            version=(string?)status["version"], codex=new { model, effort } };
        Assert.Equal(HttpStatusCode.BadRequest, (await api.Admin.PutAsJsonAsync(url,Config("--bad","low"),ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.Admin.PutAsJsonAsync(url,Config("gpt-6-luna","unknown"),ct)).StatusCode);
        var response = await api.Admin.PutAsJsonAsync(url,Config("gpt-6.3-astra","low"),ct);
        status = (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct))!;
        Assert.Equal("gpt-6.3-astra",(string?)status["codex"]!["model"]);
        var probe = api.Admin.PostAsync(url+"/test",null,ct);
        AgentJob? job = null;
        for (int i=0; i<100 && job==null; i++)
        {
            job = api.Agent.Claim(true, true, claimId:Guid.NewGuid());
            if (job==null) await Task.Delay(30,ct);
        }
        Assert.NotNull(job);
        Assert.Equal(new CodexOptions("gpt-6.3-astra","low"),job.Codex);
        api.Agent.Fail(job.Id,false,"cli_model");
        Assert.Equal("cli_model",(string?)(await (await probe).Content.ReadFromJsonAsync<JsonObject>(ct))!["target"]);
        var report = await api.Admin.GetFromJsonAsync<JsonObject>("/api/kitchen/diagnostics",ct);
        Assert.Equal("gpt-6.3-astra",(string?)report!["runs"]![0]!["requestedCodex"]!["model"]);
        var reset = await api.Admin.PutAsJsonAsync(url,Config(null,null),ct);
        Assert.Null((await reset.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct))!["codex"]!["model"]);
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
