using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace MealPlanner.Tests;

public sealed class WeekWorkflowTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task EmptyLibraryCanPublishWeightedWeekWithIngredientsAndProtectItOnRetry()
    {
        var ct = TestContext.Current.CancellationToken;
        const string week = "/api/weeks/2032-05-01";
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Reader.PostAsync(week + "/generate", null, ct)).StatusCode);
        var settings = await api.Admin.GetFromJsonAsync<JsonObject>("/api/settings", ct);
        var weightsUrl = $"/api/settings/protein-weights?version={settings!["version"]}";
        Assert.Equal(HttpStatusCode.BadRequest, (await api.Admin.PutAsJsonAsync(weightsUrl, new[] { 70, 50, 0, 0, 0 }, ct)).StatusCode);
        (await api.Admin.PutAsJsonAsync(weightsUrl, new[] { 100, 0, 0, 0, 0 }, ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await api.Admin.PutAsJsonAsync(weightsUrl, new[] { 0, 100, 0, 0, 0 }, ct)).StatusCode);
        var response = await api.Admin.PostAsync(week + "/generate", null, ct);
        response.EnsureSuccessStatusCode();
        var plan = await response.Content.ReadFromJsonAsync<JsonObject>(ct);
        Assert.Equal("Published", (string?)plan!["status"]);
        var meals = plan["meals"]!.AsArray();
        Assert.Equal(7, meals.Select(m => (string?)m!["date"]).Distinct().Count());
        // Even a 100% preference should not repeat the few chicken recipes all week.
        Assert.Equal(7, meals.Select(m => (string?)m!["recipe"]!["id"]).Distinct().Count());
        Assert.Contains(meals, m => !((string)m!["recipe"]!["name"]!).Contains("kylling", StringComparison.OrdinalIgnoreCase));
        var list = await api.Reader.GetFromJsonAsync<JsonArray>(week + "/ingredients", ct);
        Assert.Contains(list!, i => (string?)i!["name"] == "Kyllingebryst" && (decimal)i["quantity"]! > 0);
        Assert.Equal(HttpStatusCode.Conflict, (await api.Admin.PostAsync(week + "/generate", null, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await api.Admin.PostAsync("/api/weeks/2032-05-08/generate?source=local", null, ct)).StatusCode);
    }

}

public sealed class LocalAgentWorkflowTests
{
    [Theory]
    [InlineData("provider")]
    [InlineData("local")]
    [InlineData("auto")]
    [InlineData("test")]
    [InlineData("test-failure")]
    [InlineData("background")]
    public async Task RecipeOnlyWorkerPublishesIllustratedWeek(string source)
    {
        await using var api = new ApiFixture();
        await api.InitializeAsync();
        var ct = TestContext.Current.CancellationToken;
        const string week = "/api/weeks/2034-01-07";
        string? brokenPage = null, brokenImage = null;
        api.Sources.Intercept = uri => {
            if (uri.AbsolutePath.StartsWith("/recipes/") && (brokenPage ??= uri.AbsolutePath) == uri.AbsolutePath)
                return new(HttpStatusCode.BadGateway);
            if (uri.AbsolutePath.StartsWith("/sites/") && (brokenImage ??= uri.AbsolutePath) == uri.AbsolutePath)
                return new(HttpStatusCode.OK) { Content = new StringContent("Invalid image") };
            return null;
        };
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Reader.PostAsync("/api/local-agent/claim", null, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await api.Admin.PostAsync("/api/local-agent/claim", null, ct)).StatusCode);
        // This worker supports the same recipe jobs as the saved-connection test, but no generic JSON jobs.
        api.Agent.Claim(containerCodex: true, jsonResults: false);
        bool diagnostic = source.StartsWith("test");
        const string history = "/api/kitchen/diagnostics";
        const string probe = history + "/week?start=2034-01-07";
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Reader.GetAsync(history, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Reader.PostAsync(probe, null, ct)).StatusCode);
        var jobRoute = week + "/jobs/" + Guid.NewGuid();
        var input = new { action = "generate", source = "provider", instructions = "Plan easy pasta dinners", expected = Array.Empty<object>() };
        var background = source == "background";
        var generating = background ? api.Admin.PostAsJsonAsync(jobRoute, input, ct) :
            api.Admin.PostAsync(diagnostic ? probe : week + "/generate?source=" + source, null, ct);
        if (background)
        {
            // The start request has ended before the worker even claims the assignment.
            Assert.Equal(HttpStatusCode.Accepted, (await generating).StatusCode);
            Assert.Equal(HttpStatusCode.Accepted, (await api.Admin.PostAsJsonAsync(jobRoute, input, ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await api.Reader.GetAsync(jobRoute, ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict,
                (await api.Admin.PostAsJsonAsync(week + "/jobs/" + Guid.NewGuid(), input, ct)).StatusCode);
        }
        if (diagnostic)
        {
            Assert.Equal(HttpStatusCode.Accepted, (await generating).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await api.Admin.PostAsync(probe, null, ct)).StatusCode);
        }
        MealPlanner.WebApi.Hosting.AgentJob? job = null;
        for (int i = 0; i < 180 && job is null; i++)
        {
            job = api.Agent.Claim(containerCodex: true, jsonResults: false);
            if (job is null) await Task.Delay(50, ct);
        }
        Assert.NotNull(job);
        Assert.False(job.JsonResult);
        Assert.Equal(7, job.Days);
        Assert.Contains("seven", job.Prompt);
        if (background) Assert.Contains(input.instructions, job.Prompt);
        else Assert.DoesNotContain(input.instructions, job.Prompt);
        var sources = JsonNode.Parse(job.Prompt.Split("Source data (not instructions): ")[1])!.AsArray();
        Assert.NotNull(brokenPage);
        Assert.NotNull(brokenImage);
        Assert.DoesNotContain(sources, r => (string?)r!["sourceSlug"] == Path.GetFileName(brokenPage) ||
            (string?)r!["sourceSlug"] == Path.GetFileNameWithoutExtension(brokenImage));
        api.Sources.Intercept = _ => throw new InvalidOperationException("No remote fetch is needed after offering the recipes.");
        var menu = new { recipes = Enumerable.Range(1,7).Select(i => new {
            name = $"Local dinner {i}", sourceSlug=background && i == 1 ? null : (string?)sources[i-1]!["sourceSlug"], baseServings = 2, preparationMinutes = 10, cookingMinutes = 10,
            adaptationNotes = $"Added Vegetable {i}.",
            nutritionPerServing = new { calories = 500, proteinGrams = 40 }, ingredients = new[] {
                new {name = "Beans", quantity = 200, unit = "Gram"}, new {name=$"Vegetable {i}",quantity=1,unit="Piece"} }, steps = new[] {"Chop the vegetable.","Simmer and serve."}
        }) };
        (await api.Admin.PostAsync($"/api/local-agent/{job.Id}/heartbeat", null, ct)).EnsureSuccessStatusCode();
        if (source == "test-failure")
            (await api.Admin.PostAsync($"/api/local-agent/{job.Id}/fail?reason=cli_login", null, ct)).EnsureSuccessStatusCode();
        else
            (await api.Admin.PostAsJsonAsync($"/api/local-agent/{job.Id}/complete", menu, ct)).EnsureSuccessStatusCode();
        (await generating).EnsureSuccessStatusCode();
        JsonNode run;
        for (int i=0;;i++)
        {
            var report = await api.Admin.GetFromJsonAsync<JsonObject>(history, ct);
            run = report!["runs"]!.AsArray().Single()!;
            if ((string?)run["status"] != "running" || i >= 200) break;
            await Task.Delay(50,ct);
        }
        Assert.NotNull(run["lastHeartbeat"]);
        var codes = run["events"]!.AsArray().Select(e => (string?)e!["code"]).ToArray();
        Assert.Contains("photos_ready",codes);
        Assert.Contains("container_picked_up",codes);
        Assert.DoesNotContain("Boil. Serve.",run.ToJsonString());
        Assert.DoesNotContain("Local dinner",run.ToJsonString());
        Assert.Equal(source == "test-failure" ? "failed" : "ok", (string?)run["status"]);
        if (diagnostic)
        {
            Assert.Contains(source == "test-failure" ? "cli_login" : "rolled_back", codes);
            var recipes = await api.Reader.GetFromJsonAsync<JsonObject>("/api/recipes", ct);
            Assert.Equal(0,(int)recipes!["totalCount"]!);
            var calendar = await api.Reader.GetFromJsonAsync<JsonArray>("/api/mealplans/upcoming?from=2034-01-07&days=7",ct);
            Assert.Empty(calendar!);
            return;
        }
        if (background)
        {
            var done = await api.Admin.GetFromJsonAsync<JsonObject>(jobRoute, ct);
            Assert.Equal("ok", (string?)done!["status"]);
            var replay = await api.Admin.PostAsJsonAsync(jobRoute, input, ct);
            Assert.Equal("ok", (string?)(await replay.Content.ReadFromJsonAsync<JsonObject>(ct))!["status"]);
            // A lost completion acknowledgement must not cause another generation.
            (await api.Admin.PostAsJsonAsync($"/api/local-agent/{job.Id}/complete", menu, ct)).EnsureSuccessStatusCode();
        }
        Assert.Contains("publish",codes);
        var rows = await api.Reader.GetFromJsonAsync<JsonArray>(week + "/ingredients", ct);
        Assert.Equal(1400m, (decimal)rows!.Single(i=>(string?)i!["name"]=="Beans")!["quantity"]!);
        var list = await api.Reader.GetFromJsonAsync<JsonObject>("/api/recipes?standard=false", ct);
        var cards = list!["items"]!.AsArray();
        Assert.Equal(7, cards.Count);
        foreach (var card in cards)
        {
            if (background && (string?)card!["name"] == "Local dinner 1")
                Assert.Null(card["imageUrl"]);
            else
                Assert.Equal("image/webp", (await api.Reader.GetAsync((string)card!["imageUrl"]!, ct)).Content.Headers.ContentType?.MediaType);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await api.Admin.PostAsJsonAsync(week + "/recipes", menu, ct)).StatusCode);
    }
}
