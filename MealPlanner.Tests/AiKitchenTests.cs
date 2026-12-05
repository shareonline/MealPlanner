using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MealPlanner.Application;
using MealPlanner.Domain;
using MealPlanner.Infrastructure.Planning;
using Xunit;

namespace MealPlanner.Tests;

public sealed class AiKitchenTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private sealed class Reply(Func<HttpRequestMessage, object> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(response(request)) });
    }

    [Fact]
    public async Task SelectionAcceptsOnlyAnEligibleRecipeForEachDate()
    {
        var id = Guid.NewGuid();
        var recipe = new RecipeCard(id, 1, Guid.NewGuid(), "Dinner", "", 2, 10, 10, Difficulty.Easy, new(), [], null, [], false, null, null);
        var selected = id;
        using var http = new HttpClient(new Reply(request =>
        {
            Assert.Equal("/v1/chat/completions", request.RequestUri!.AbsolutePath);
            return new { choices = new[] { new { message = new { content = JsonSerializer.Serialize(new { ids = new[] { selected } }, Json) } } } };
        })) { BaseAddress = new Uri("https://example.invalid/v1/") };
        var ai = new AiKitchen(http, new("test", "text-model", "image-model"));
        var days = new List<DayChoices> { new(new DateOnly(2026, 12, 5), [recipe]) };
        Assert.Equal([id], await ai.SelectAsync(days, new(), TestContext.Current.CancellationToken));
        selected = Guid.NewGuid();
        var error = await Assert.ThrowsAsync<PlannerException>(() => ai.SelectAsync(days, new(), TestContext.Current.CancellationToken));
        Assert.Equal(502, error.Status);
    }

    [Fact]
    public async Task ClaudeWeekUsesMessagesEndpointAndReadsTextBlocks()
    {
        using var openAi = new HttpClient(new Reply(_ => throw new InvalidOperationException("Unexpected provider")));
        using var claude = new HttpClient(new Reply(request =>
        {
            Assert.Equal("/v1/messages", request.RequestUri!.AbsolutePath);
            return new { content = new[] { new { type = "text", text = "{\"recipes\":[]}" } } };
        })) { BaseAddress = new Uri("https://example.invalid/v1/") };
        var ai = new AiKitchen(openAi, new(null, null, null, "test", "claude-model"), claude);
        Assert.Empty((await ai.SuggestWeekAsync("Seven dinners", TestContext.Current.CancellationToken)).Recipes);
    }

    [Fact]
    public async Task ParsesRecipeSuggestionAndBase64ImageResponses()
    {
        using var http = new HttpClient(new Reply(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/v1/images/generations")
                return new { data = new[] { new { b64_json = "AQID" } } };
            var recipe = new { name = "Soup", baseServings = 2, nutritionPerServing = new { calories = 500, proteinGrams = 40 },
                ingredients = new[] { new { name = "Peas", quantity = 100, unit = "Gram" } }, steps = new[] { "Simmer." } };
            return new { choices = new[] { new { message = new { content = JsonSerializer.Serialize(recipe, Json) } } } };
        })) { BaseAddress = new Uri("https://example.invalid/v1/") };
        var ai = new AiKitchen(http, new("test", "text-model", "image-model"));
        var suggestion = await ai.SuggestRecipeAsync("Soup", new(), TestContext.Current.CancellationToken);
        Assert.Equal(Unit.Gram, Assert.Single(suggestion.Ingredients).Unit);
        Assert.Equal(new byte[] { 1, 2, 3 }, await ai.ImageAsync("Soup", "", TestContext.Current.CancellationToken));
    }
}
