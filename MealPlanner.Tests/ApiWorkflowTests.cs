using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using SkiaSharp;
using Xunit;

namespace MealPlanner.Tests;

public sealed class ApiWorkflowTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private static object Recipe(string name, decimal amount = 0.5m) => new
    {
        name, description = "Household recipe", baseServings = 2, preparationMinutes = 10, cookingMinutes = 15,
        estimatedCostDkkPerServing = 25m, seasonMonths = new[] { 2 }, difficulty = "Easy", nutritionPerServing = new { calories = 550, proteinGrams = 42, carbohydrateGrams = 40, fatGrams = 15 },
        tags = new[] { "Dinner" }, ingredients = new object[]
        {
            new { name = "Potatoes", quantity = amount, unit = "Kilogram" },
            new { name = "potatoes", quantity = 50, unit = "Gram" },
            new { name = "Salt", quantity = (decimal?)null, unit = "ToTaste" }
        }, steps = new[] { "Prepare the ingredients.", "Cook and serve." }
    };

    private static async Task<JsonNode> JsonAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {expected}, got {response.StatusCode}: {body}");
        return JsonNode.Parse(body)!;
    }

    private async Task<JsonNode> CreateRecipe(string name)
    {
        var result = await JsonAsync(await api.Admin.PostAsJsonAsync("/api/recipes", Recipe(name)), HttpStatusCode.Created);
        return result["recipe"]!;
    }

    [Fact]
    public async Task MigratesDatabaseAndPublishesProtectedOpenApiDocument()
    {
        await api.AssertMigrationAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.Anonymous.GetAsync("/api/recipes", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Reader.PostAsJsonAsync("/api/recipes", Recipe("Reader"), cancellationToken: TestContext.Current.CancellationToken)).StatusCode);
        var schema = await JsonAsync(await api.Reader.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken));
        Assert.NotNull(schema["paths"]!["/api/mealplans/current"]);
        Assert.NotNull(schema["components"]!["securitySchemes"]!["Bearer"]);
    }

    [Fact]
    public async Task RecipeRevisionsKeepPublishedMenusAndShoppingQuantitiesStable()
    {
        var recipe = await CreateRecipe("Original potatoes");
        string path = $"/api/recipes/{recipe["id"]}";
        var input = new
        {
            startDate = "2030-01-05", endDate = "2030-01-07", meals = new[] {
                new { date = "2030-01-05", mealType = "Dinner", servings = 3, recipeId = recipe["id"] },
                new { date = "2030-01-07", mealType = "Dinner", servings = 1, recipeId = recipe["id"] } }
        };
        var plan = await JsonAsync(await api.Admin.PostAsJsonAsync("/api/mealplans", input, cancellationToken: TestContext.Current.CancellationToken), HttpStatusCode.Created);
        var planPath = $"/api/mealplans/{plan["id"]}";
        var revision = await JsonAsync(await api.Admin.PutAsJsonAsync($"{path}?version={recipe["version"]}", Recipe("New potatoes", 1), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(2, (int)revision["recipe"]!["revision"]!);
        var ct = TestContext.Current.CancellationToken;
        const string copyPath = "/api/weeks/2030-01-12/edit";
        var copy = new {action="copy", date="2030-01-18", expected=Array.Empty<object>(),
            fromMeal=new {date="2030-01-05", type="Dinner", id=recipe["id"], revision=1, servings=3}};
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Reader.PostAsJsonAsync(copyPath, copy, ct)).StatusCode);
        await JsonAsync(await api.Admin.PostAsJsonAsync(copyPath, copy, ct));
        Assert.Equal(HttpStatusCode.Conflict, (await api.Admin.PostAsJsonAsync(copyPath, copy, ct)).StatusCode);
        var copied = await JsonAsync(await api.Reader.GetAsync("/api/mealplans/current?date=2030-01-18", ct));
        var copiedMeal = Assert.Single(copied["meals"]!.AsArray());
        Assert.Equal("Original potatoes", (string?)copiedMeal!["recipe"]!["name"]);
        Assert.Equal("2030-01-18", (string?)copiedMeal["date"]);
        Assert.Equal(3, (int)copiedMeal["servings"]!);
        Assert.Equal(HttpStatusCode.NoContent, (await api.Admin.DeleteAsync($"/api/mealplans/{copied["id"]}?version={copied["version"]}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await api.Admin.PutAsJsonAsync($"{path}?version={recipe["version"]}", Recipe("Stale potatoes"), cancellationToken: TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await api.Admin.DeleteAsync($"{path}?version={revision["recipe"]!["version"]}", TestContext.Current.CancellationToken)).StatusCode);
        var current = await JsonAsync(await api.Reader.GetAsync("/api/mealplans/current?date=2030-01-06", TestContext.Current.CancellationToken));
        Assert.Equal("Original potatoes", (string?)current["meals"]![0]!["recipe"]!["name"]);
        Assert.Equal(550m, (decimal)current["averageCalories"]!);
        var calendar = await JsonAsync(await api.Reader.GetAsync("/api/mealplans/upcoming?from=2030-01-05&days=3", TestContext.Current.CancellationToken));
        Assert.Equal(2, calendar.AsArray().Count);
        var list = (await JsonAsync(await api.Reader.GetAsync(planPath + "/shopping-list", TestContext.Current.CancellationToken))).AsArray();
        var potatoes = list.Single(x => (string?)x!["ingredientKey"] == "potatoes")!;
        Assert.Equal("Gram", (string?)potatoes["unit"]);
        Assert.Equal(1100m, (decimal)potatoes["quantity"]!);
        Assert.Null(list.Single(x => (string?)x!["ingredientKey"] == "salt")!["quantity"]);
        var check = await api.Admin.PutAsJsonAsync($"{planPath}/shopping-list?version={plan["version"]}", new { ingredientKey = "potatoes", unit = "Gram", @checked = true }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, check.StatusCode);
        var checkedList = (await JsonAsync(await api.Reader.GetAsync(planPath + "/shopping-list", TestContext.Current.CancellationToken))).AsArray();
        Assert.True((bool)checkedList.Single(x => (string?)x!["ingredientKey"] == "potatoes")!["checked"]!);
        Assert.Equal(HttpStatusCode.Conflict, (await api.Admin.PostAsJsonAsync("/api/mealplans", input, cancellationToken: TestContext.Current.CancellationToken)).StatusCode);
        var edited = await JsonAsync(await api.Admin.PutAsJsonAsync($"{planPath}?version={plan["version"]}", input, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(1, (int)edited["meals"]![0]!["recipe"]!["revision"]!);
        Assert.Equal(HttpStatusCode.NoContent, (await api.Admin.DeleteAsync($"{planPath}?version={edited["version"]}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await api.Admin.DeleteAsync($"{path}?version={revision["recipe"]!["version"]}", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task GeneratesDraftAndPublishesUsingOptimisticConcurrency()
    {
        var recipe = await CreateRecipe("Candidate for planning");
        var generated = await JsonAsync(await api.Admin.PostAsJsonAsync("/api/mealplans/generate", new { startDate = "2031-02-08", days = 2, servings = 4, reuseLeftovers = true, budgetDkk = 200m }, cancellationToken: TestContext.Current.CancellationToken), HttpStatusCode.Created);
        Assert.Equal(8, (int)generated["meals"]![0]!["cookServings"]!);
        Assert.Equal(0, (int)generated["meals"]![1]!["cookServings"]!);
        Assert.Equal(200m, (decimal)generated["estimatedCostDkk"]!);
        Assert.Equal("Draft", (string?)generated["status"]);
        Assert.Equal(2, generated["meals"]!.AsArray().Count);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Reader.GetAsync("/api/mealplans/current?date=2031-02-08", TestContext.Current.CancellationToken)).StatusCode);
        var publish = $"/api/mealplans/{generated["id"]}/publish?version={generated["version"]}";
        var attempts = await Task.WhenAll(api.Admin.PostAsync(publish, null, TestContext.Current.CancellationToken), api.Admin.PostAsync(publish, null, TestContext.Current.CancellationToken));
        Assert.Contains(attempts, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Contains(attempts, r => r.StatusCode == HttpStatusCode.Conflict);
        var query = await JsonAsync(await api.Reader.GetAsync("/api/recipes?search=Candidate&tag=Dinner", TestContext.Current.CancellationToken));
        Assert.Contains(query["items"]!.AsArray(), r => (string?)r!["id"] == (string?)recipe["id"]);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await api.Admin.PostAsJsonAsync("/api/recipes/suggest", new { description = "Easy dinner" }, cancellationToken: TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task ScheduledDraftUsesHouseholdTimeAndCanBeEditedBeforePublication()
    {
        var ct = TestContext.Current.CancellationToken;
        var active = await JsonAsync(await api.Admin.GetAsync("/api/settings", ct));
        var settings = active.DeepClone();
        settings["scheduleEnabled"] = true;
        await JsonAsync(await api.Admin.PutAsJsonAsync($"/api/settings?version={active["version"]}", settings, ct));
        await CreateRecipe("Scheduled dinner");
        await api.RunScheduleAsync(ct);
        await api.RunScheduleAsync(ct);
        var list = await JsonAsync(await api.Admin.GetAsync("/api/mealplans?status=Draft", ct));
        var plan = list["items"]!.AsArray().Single(p => (string?)p!["startDate"] == "2026-12-05")!;
        var planPath = $"/api/mealplans/{plan["id"]}";
        var replacement = await CreateRecipe("Replacement dinner");
        var edited = await JsonAsync(await api.Admin.PutAsJsonAsync($"{planPath}/meals/2026-12-05/Dinner?version={plan["version"]}",
            new { recipeId = replacement["id"], servings = 3 }, ct));
        var published = await JsonAsync(await api.Admin.PostAsync($"{planPath}/publish?version={edited["version"]}", null, ct));
        Assert.Equal("Published", (string?)published["status"]);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Reader.GetAsync("/api/mealplans/today", ct)).StatusCode);
        var tomorrow = await JsonAsync(await api.Reader.GetAsync("/api/mealplans/tomorrow", ct));
        Assert.Equal("Replacement dinner", (string?)tomorrow["recipe"]!["name"]);
        Assert.Equal(3, (int)tomorrow["servings"]!);
        var stats = await JsonAsync(await api.Reader.GetAsync("/api/mealplans/statistics?from=2026-12-05&to=2026-12-10", ct));
        Assert.Equal(6, (int)stats["meals"]!);
        Assert.Equal(13, (int)stats["servings"]!);
        Assert.Equal(550m, (decimal)stats["averageCaloriesPerServing"]!);
    }

    [Fact]
    public async Task RejectsInvalidMealInputAndInfeasibleBudgets()
    {
        var ct = TestContext.Current.CancellationToken;
        var recipe = await CreateRecipe("Budget dinner");
        var input = new
        {
            startDate = "2032-05-01", endDate = "2032-05-03",
            meals = new[] { new { date = "2032-05-02", mealType = "Dinner", servings = 2, recipeId = recipe["id"], leftoverFrom = "2032-05-01" } }
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await api.Admin.PostAsJsonAsync("/api/mealplans", input, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await api.Admin.PostAsJsonAsync("/api/mealplans/generate",
            new { startDate = "2032-05-01", days = 2, budgetDkk = 1 }, ct)).StatusCode);
        var wrongDates = new { startDate = "2032-05-03", endDate = "2032-05-01", input.meals };
        Assert.Equal(HttpStatusCode.BadRequest, (await api.Admin.PostAsJsonAsync("/api/mealplans", wrongDates, ct)).StatusCode);
        var settings = await JsonAsync(await api.Admin.GetAsync("/api/settings", ct));
        settings["timeZoneId"] = "Unknown/Time";
        Assert.Equal(HttpStatusCode.BadRequest,
            (await api.Admin.PutAsJsonAsync($"/api/settings?version={settings["version"]}", settings, ct)).StatusCode);
    }

    [Fact]
    public async Task ValidatesRequestsAndSupportsConditionalImageReads()
    {
        var recipe = await CreateRecipe("Recipe with image");
        var imagePath = $"/api/recipes/{recipe["id"]}/image";
        Assert.Equal(HttpStatusCode.NotFound, (await api.Reader.GetAsync(imagePath, TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.Admin.PostAsJsonAsync("/api/recipes", Recipe("  "), cancellationToken: TestContext.Current.CancellationToken)).StatusCode);
        using var form = new MultipartFormDataContent();
        using var bitmap = new SKBitmap(400, 200);
        bitmap.Erase(SKColors.Green);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        form.Add(new ByteArrayContent(png.ToArray()), "file", "meal.png");
        await JsonAsync(await api.Admin.PutAsync($"{imagePath}?version={recipe["version"]}", form, TestContext.Current.CancellationToken));
        var photo = await api.Reader.GetAsync(imagePath + "?thumbnail=true", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);
        Assert.Equal("image/webp", photo.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("RIFF", System.Text.Encoding.ASCII.GetString(await photo.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)));
        using var request = new HttpRequestMessage(HttpMethod.Get, imagePath + "?thumbnail=true");
        request.Headers.IfNoneMatch.Add(photo.Headers.ETag!);
        Assert.Equal(HttpStatusCode.NotModified, (await api.Reader.SendAsync(request, TestContext.Current.CancellationToken)).StatusCode);
    }
}
