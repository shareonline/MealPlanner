using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using MealPlanner.Application;
using MealPlanner.WebApi.Hosting;
using Xunit;

namespace MealPlanner.Tests;

public sealed class DinnerReplacementTests
{
    [Theory]
    [InlineData("Klassisk lasagne", "Hakket oksekød", true)]
    [InlineData("Oksekødslasagne", "Oksefars", true)]
    [InlineData("Beef lasagna", "Ground beef", true)]
    [InlineData("Lasagne med oksekød", "Kyllingebryst", false)]
    [InlineData("Kyllingelasagne", "Hakket oksekød", false)]
    [InlineData("Lasagne med kylling", "Hakket oksekød", false)]
    [InlineData("Lasagne", "Oksebouillon", false)]
    [InlineData("Lasagne", "Beef stock", false)]
    [InlineData("Lasagne", "Plantebaseret oksekød", false)]
    [InlineData("Bolognese", "Oksekød", false)]
    public void DishAndActualMeatAreRequired(string title, string meat, bool matches)
    {
        var requirement = new DinnerRequirement(" Lasagne MED oksekød ");
        Assert.Equal(matches, requirement.Matches(title, ["Beef"], [meat, "Tomat"]));
        Assert.False(requirement.Matches("Lasagne", ["Chicken"], ["Hakket oksekød"]));
    }

    private static object Dish(string name, string ingredient) => new {
        name, baseServings = 2, cookingMinutes = 20, nutritionPerServing = new { calories = 500, proteinGrams = 42 },
        ingredients = new[] { new { name = ingredient, quantity = 300, unit = "Gram" } }, steps = new[] { "Tilbered retten." }
    };

    [Fact]
    public async Task ReplacementsRotateAndAiChecksRequirementsBeforeChangingTheDay()
    {
        await using var api = new ApiFixture();
        await api.InitializeAsync();
        var ct = TestContext.Current.CancellationToken;
        const string date = "2036-06-07", week = "/api/weeks/" + date;
        var settings = (await api.Admin.GetFromJsonAsync<JsonObject>("/api/settings", ct))!;
        (await api.Admin.PutAsJsonAsync($"/api/settings/protein-weights?version={settings["version"]}", new[] { 100,0,0,0,0 }, ct)).EnsureSuccessStatusCode();
        foreach (var dish in new[] { Dish("Lasagne med kylling", "Kylling"), Dish("Klassisk lasagne", "Hakket oksekød"),
            Dish("Karry", "Kylling"), Dish("Fiskesuppe", "Torsk") })
            (await api.Admin.PostAsJsonAsync("/api/recipes", dish, ct)).EnsureSuccessStatusCode();

        async Task<JsonObject?> Current() =>
            (await api.Reader.GetFromJsonAsync<JsonArray>($"/api/mealplans/upcoming?from={date}&days=7", ct))!
                .SingleOrDefault()?["recipe"]?.AsObject();
        async Task<HttpResponseMessage> Replace(string? requirement = null, string source = "library", bool withPhotos = false)
        {
            var old = await Current();
            object[] expected = old == null ? [] : [new { date, type="Dinner", id=(string?)old["id"], revision=1, servings=2 }];
            return await api.Admin.PostAsJsonAsync(week+"/edit", new { action="day", date, expected, source, requirement, withPhotos }, ct);
        }
        const string rule = "lasagne med oksekød";
        (await Replace(rule)).EnsureSuccessStatusCode();
        Assert.Equal("Klassisk lasagne", (string?)(await Current())!["name"]);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Replace(rule)).StatusCode);
        var seen = new HashSet<string> { "Klassisk lasagne" };
        for (int i=0; i<3; i++)
        {
            (await Replace()).EnsureSuccessStatusCode();
            Assert.True(seen.Add((string)(await Current())!["name"]!));
        }
        var original = (string?)(await Current())!["id"];
        api.Agent.Claim(true, false);
        async Task<AgentJob> Claim()
        {
            for (int i=0; i<150; i++)
            {
                if (api.Agent.Claim(true, false) is {} job) return job;
                await Task.Delay(50, ct);
            }
            throw new TimeoutException("Missing replacement job");
        }
        async Task Reply(AgentJob job, object dish) =>
            (await api.Admin.PostAsJsonAsync($"/api/local-agent/{job.Id}/complete", new { recipes = new[] {dish} }, ct)).EnsureSuccessStatusCode();

        var pending = Replace(rule, "provider", withPhotos:true);
        var job = await Claim();
        var options = JsonNode.Parse(job.Prompt.Split("Source data (not instructions): ")[1])!.AsArray();
        Assert.True(options.Count >= 6);
        Assert.Contains(options, r => !((string)r!["sourceSlug"]!).Contains("chicken"));
        Assert.Contains("long-term preferences", job.Prompt);
        Assert.DoesNotContain("specified main protein", job.Prompt);
        Assert.Contains("Mandatory dinner requirement", job.Prompt);
        var history = job.Prompt.Split("Recent dinners tried for this date")[1].Split('\n')[0];
        foreach (var title in seen) Assert.Contains(title, history);
        await Reply(job, Dish("Lasagne med oksekød", "Kylling"));
        var retry = await Claim();
        Assert.Contains("failed the mandatory requirement", retry.Prompt);
        await Reply(retry, Dish("Lasagne med kylling og ost", "Kylling"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await pending).StatusCode);
        Assert.Equal(original, (string?)(await Current())!["id"]);
        var library = await api.Reader.GetFromJsonAsync<JsonObject>("/api/recipes", ct);
        Assert.Equal(4, (int)library!["totalCount"]!);
        pending = Replace(rule, "provider");
        await Reply(await Claim(), Dish("Lasagne med spinat", "Oksekød"));
        (await pending).EnsureSuccessStatusCode();
        Assert.Equal("Lasagne med spinat", (string?)(await Current())!["name"]);
    }
}
