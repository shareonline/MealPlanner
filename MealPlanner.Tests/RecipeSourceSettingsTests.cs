using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using MealPlanner.Application;
using Xunit;

namespace MealPlanner.Tests;

public sealed class RecipeSourceSettingsTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task HouseholdPriorityControlsDiscoveryAndDisabledSourcesStayOutOfTheCacheResults()
    {
        var ct = TestContext.Current.CancellationToken;
        var settings = (await api.Admin.GetFromJsonAsync<JsonObject>("/api/settings", ct))!;
        Assert.True(JsonNode.DeepEquals(new JsonArray("mummum.dk", "arla.dk", "foodhero.org", "makebetterfood.com"), settings["recipeSources"]));
        Assert.Equal("", (string?)settings["preferences"]);
        settings["recipeSources"] = new JsonArray("kitchen.example", "mummum.dk", "foodhero.org", "makebetterfood.com");
        settings["disabledRecipeSources"] = new JsonArray("foodhero.org", "makebetterfood.com");
        settings["preferences"] = "Simple retter med få ingredienser";
        settings["sameSourcePhotosOnly"] = true;
        async Task<JsonObject> Save() => (await (await api.Admin.PutAsJsonAsync($"/api/settings?version={settings["version"]}", settings, ct))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct))!;
        settings = await Save();
        var visited = new System.Collections.Concurrent.ConcurrentQueue<string>();
        api.Sources.Intercept = uri => {
            visited.Enqueue(uri.Host);
            Assert.DoesNotContain(uri.Host, new[] {"foodhero.org", "www.makebetterfood.com"});
            if(uri.AbsolutePath.StartsWith("/wp-json/"))
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new[] {"chicken", "pork", "beef", "fish", "lentil"}
                    .SelectMany(group => Enumerable.Range(1, 6).Select(i => new { link = $"https://{uri.Host}/{group}-stew-{i}/" }))) };
            if (uri.AbsolutePath.EndsWith(".webp")) return null;
            return new(HttpStatusCode.OK) { Content = new StringContent($$"""
                <script type="application/ld+json">{"@graph":[{"@type":"Recipe","name":"{{uri.AbsolutePath}}",
                "recipeIngredient":["beans","onions"],"image":["/picture.webp"],"recipeInstructions":[{"itemListElement":[{"text":"Boil."}]}]}]}</script>
                """) };
        };
        const string endpoint = "/api/weeks/2037-09-07/prompt";
        var prompt = (string?)(await api.Admin.GetFromJsonAsync<JsonObject>(endpoint, ct))!["prompt"];
        Assert.Contains("kitchen.example", prompt);
        Assert.Contains("Simple retter", prompt);
        Assert.All(visited, host => Assert.Equal("kitchen.example", host));
        settings["disabledRecipeSources"]!.AsArray().Add("kitchen.example");
        settings = await Save();
        visited.Clear();
        prompt = (string?)(await api.Admin.GetFromJsonAsync<JsonObject>(endpoint, ct))!["prompt"];
        Assert.DoesNotContain("kitchen.example", prompt);
        Assert.All(visited, host => Assert.Equal("mummum.dk", host));
        var credit = RecipeCredit.FromSlug("web_mummum.dk~pulled-chicken-pita~");
        Assert.Equal("https://mummum.dk/pulled-chicken-pita/", credit?.Url);
        settings["recipeSources"]!.AsArray().RemoveAt(1);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.Admin.PutAsJsonAsync($"/api/settings?version={settings["version"]}", settings, ct)).StatusCode);
    }
}
