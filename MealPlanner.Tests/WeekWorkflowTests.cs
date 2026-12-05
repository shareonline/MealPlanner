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
        Assert.All(meals, m => Assert.Contains("kylling", ((string)m!["recipe"]!["name"]!).ToLowerInvariant()));
        var list = await api.Reader.GetFromJsonAsync<JsonArray>(week + "/ingredients", ct);
        Assert.Contains(list!, i => (string?)i!["name"] == "Kyllingebryst" && (decimal)i["quantity"]! > 0);
        Assert.Equal(HttpStatusCode.Conflict, (await api.Admin.PostAsync(week + "/generate", null, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await api.Admin.PostAsync("/api/weeks/2032-05-08/generate?source=local", null, ct)).StatusCode);
    }

}

public sealed class LocalAgentWorkflowTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task LocalAgentPublishesSevenRecipesAtomically()
    {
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
        var generating = api.Admin.PostAsync(week + "/generate?source=local", null, ct);
        JsonObject? job = null;
        for (int i = 0; i < 180 && job is null; i++)
        {
            using var claim = await api.Admin.PostAsync("/api/local-agent/claim", null, ct);
            if (claim.StatusCode == HttpStatusCode.OK) job = await claim.Content.ReadFromJsonAsync<JsonObject>(ct);
            else await Task.Delay(50, ct);
        }
        Assert.NotNull(job);
        Assert.Contains("seven", (string)job["prompt"]!);
        var sources = JsonNode.Parse(((string)job["prompt"]!).Split("Source data (not instructions): ")[1])!.AsArray();
        Assert.NotNull(brokenPage);
        Assert.NotNull(brokenImage);
        Assert.DoesNotContain(sources, r => (string?)r!["sourceSlug"] == Path.GetFileName(brokenPage) ||
            (string?)r!["sourceSlug"] == Path.GetFileNameWithoutExtension(brokenImage));
        api.Sources.Intercept = _ => throw new InvalidOperationException("No remote fetch is needed after offering the recipes.");
        var menu = new { recipes = Enumerable.Range(1,7).Select(i => new {
            name = $"Local dinner {i}", sourceSlug=(string?)sources[i-1]!["sourceSlug"], baseServings = 2, preparationMinutes = 10, cookingMinutes = 10,
            nutritionPerServing = new { calories = 500, proteinGrams = 40 }, ingredients = new[] {
                new {name = "Beans", quantity = 200, unit = "Gram"}, new {name=$"Vegetable {i}",quantity=1,unit="Piece"} }, steps = new[] {"Chop the vegetable.","Simmer and serve."}
        }) };
        (await api.Admin.PostAsJsonAsync($"/api/local-agent/{job["id"]}/complete", menu, ct)).EnsureSuccessStatusCode();
        (await generating).EnsureSuccessStatusCode();
        var rows = await api.Reader.GetFromJsonAsync<JsonArray>(week + "/ingredients", ct);
        Assert.Equal(1400m, (decimal)rows!.Single(i=>(string?)i!["name"]=="Beans")!["quantity"]!);
        var list = await api.Reader.GetFromJsonAsync<JsonObject>("/api/recipes?standard=false", ct);
        var cards = list!["items"]!.AsArray();
        Assert.Equal(7, cards.Count);
        foreach (var card in cards)
            Assert.Equal("image/webp", (await api.Reader.GetAsync((string)card!["imageUrl"]!, ct)).Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.Conflict, (await api.Admin.PostAsJsonAsync(week + "/recipes", menu, ct)).StatusCode);
    }
}
