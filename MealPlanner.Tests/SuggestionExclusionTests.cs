using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace MealPlanner.Tests;

public sealed class SuggestionExclusionTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task HouseholdListsFilterLibraryAndSubmittedWeeks()
    {
        var ct = TestContext.Current.CancellationToken;
        var settings = (await api.Reader.GetFromJsonAsync<JsonObject>("/api/settings", ct))!;
        async Task SaveSettings()
        {
            var response = await api.Admin.PutAsJsonAsync($"/api/settings?version={settings["version"]}", settings, ct);
            settings = (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct))!;
        }
        static object Dish(string name, string ingredient) => new {
            name, baseServings = 2, cookingMinutes = 15, nutritionPerServing = new { calories = 500, proteinGrams = 42 },
            ingredients = new[] { new { name = ingredient, quantity = 100, unit = "Gram" } }, steps = new[] { "Kog og servér." }
        };
        async Task<string?> Pick()
        {
            var response = await api.Admin.PostAsJsonAsync("/api/mealplans/generate", new { startDate = "2042-06-07", days = 1 }, ct);
            var plan = await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct);
            return (string?)plan!["meals"]![0]!["recipe"]!["name"];
        }
        foreach (var dish in new[] { Dish("Chili con carne med ris", "Oksekød"), Dish("Mild karry", "Frisk kyllingebryst"),
                     Dish("Bønnesuppe", "Hvide bønner"), Dish("Sommersalat", "Kartofler") })
            (await api.Admin.PostAsJsonAsync("/api/recipes", dish, ct)).EnsureSuccessStatusCode();

        settings["avoidedIngredients"] = new JsonArray(" Kylling ", "KYLLING");
        settings["lessOftenIngredients"] = new JsonArray("bønner");
        settings["avoidedRecipes"] = new JsonArray("Chili con carne");
        await SaveSettings();
        Assert.Equal("Kylling", (string?)Assert.Single(settings["avoidedIngredients"]!.AsArray()));
        settings.Remove("avoidedRecipes"); // Older clients can still edit other household preferences.
        await SaveSettings();
        Assert.Equal("Chili con carne", (string?)Assert.Single(settings["avoidedRecipes"]!.AsArray()));
        Assert.Equal("Sommersalat", await Pick());

        settings["avoidedRecipes"]!.AsArray().Add("Sommersalat");
        await SaveSettings();
        Assert.Equal("Bønnesuppe", await Pick());
        settings["avoidedRecipes"]!.AsArray().Add("Bønnesuppe");
        await SaveSettings();
        var empty = await api.Admin.PostAsJsonAsync("/api/mealplans/generate", new { startDate = "2042-06-14", days = 1 }, ct);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, empty.StatusCode);

        var menu = Enumerable.Range(1, 7).Select(i => Dish($"Ny ret {i}", i == 7 ? "Kyllingebryst" : $"Grøntsag {i}"));
        var submitted = await api.Admin.PostAsJsonAsync("/api/weeks/2042-06-14/recipes", new { recipes = menu }, ct);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, submitted.StatusCode);
        var library = await api.Reader.GetFromJsonAsync<JsonObject>("/api/recipes", ct);
        Assert.Equal(4, (int)library!["totalCount"]!);

        settings["avoidedRecipes"] = new JsonArray();
        await SaveSettings();
        Assert.Contains(await Pick(), new[] { "Chili con carne med ris", "Sommersalat" });
    }
}
