using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MealPlanner.Application;
using MealPlanner.Domain;

namespace MealPlanner.Infrastructure.Planning;

public sealed record AiOptions(string? Key, string? TextModel, string? ImageModel);

public sealed class AiKitchen(HttpClient http, AiOptions options)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public async Task<Guid[]> SelectAsync(List<DayChoices> days, PlannerSettings settings, CancellationToken ct)
    {
        var menu = days.Select(d => new { d.Date, choices = d.Recipes.Select(r => new { r.Id, r.Name, r.Tags, r.Favorite, r.Rating }) });
        var result = await ChatAsync<Selection>(
            "Choose one recipe ID from each day's choices, in order. Prefer variety and honor household preferences. Choices are ranked by seasonality, household feedback and ingredient reuse. Return JSON with an ids array.",
            new { settings.Preferences, settings.PreferredIngredients, settings.RyeBreadDays, menu }, ct);
        if (result.Ids is null || result.Ids.Length != days.Count || days.Where((d, i) => d.Recipes.All(r => r.Id != result.Ids[i])).Any())
            throw InvalidResponse();
        return result.Ids;
    }

    public Task<RecipeInput> SuggestRecipeAsync(string description, PlannerSettings settings, CancellationToken ct) =>
        ChatAsync<RecipeInput>(
            "Create one practical recipe. Return only a JSON object with name, description, baseServings, preparationMinutes, cookingMinutes, difficulty (Easy, Medium, Advanced), nutritionPerServing (calories, proteinGrams, carbohydrateGrams, fatGrams), tags (strings), ingredients (name, quantity, unit, optional note), steps (strings). Quantities cover baseServings. Units are Gram, Kilogram, Millilitre, Litre, Piece, Teaspoon, Tablespoon, Pinch or ToTaste. Only ToTaste uses null quantity. Nutrients are estimates per portion.",
            new { description, settings.Servings, settings.MinCalories, settings.MaxCalories, settings.MinProtein, settings.MaxProtein, settings.Preferences, settings.PreferredIngredients }, ct);

    private async Task<T> ChatAsync<T>(string instruction, object data, CancellationToken ct) where T : class
    {
        RequireModel(options.TextModel);
        using var result = await PostAsync("chat/completions", new
        {
            model = options.TextModel, response_format = new { type = "json_object" },
            messages = new[] { new { role = "system", content = instruction }, new { role = "user", content = JsonSerializer.Serialize(data, Json) } }
        }, ct);
        try
        {
            var json = result.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            return json is null ? throw InvalidResponse() : JsonSerializer.Deserialize<T>(json, Json) ?? throw InvalidResponse();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw InvalidResponse();
        }
    }

    public async Task<byte[]> ImageAsync(string name, string description, CancellationToken ct)
    {
        RequireModel(options.ImageModel);
        using var result = await PostAsync("images/generations", new
        {
            model = options.ImageModel, prompt = $"Food photograph of the prepared dish {name}. {description}. No text or labels.",
            size = "1024x1024", n = 1, output_format = "webp"
        }, ct);
        try { return Convert.FromBase64String(result.RootElement.GetProperty("data")[0].GetProperty("b64_json").GetString()!); }
        catch (Exception ex) when (ex is FormatException or ArgumentNullException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        { throw InvalidResponse(); }
    }

    private void RequireModel(string? model)
    {
        if (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(options.Key))
            throw new PlannerException(503, "Configure an OpenAI API key and model to enable this feature.");
    }

    private async Task<JsonDocument> PostAsync(string path, object payload, CancellationToken ct)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(path, payload, Json, ct);
            if (!response.IsSuccessStatusCode) throw new PlannerException(502, $"The generation provider returned HTTP {(int)response.StatusCode}.");
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        }
        catch (HttpRequestException) { throw new PlannerException(502, "The generation provider is unreachable."); }
        catch (JsonException) { throw InvalidResponse(); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new PlannerException(504, "The generation provider timed out."); }
    }

    private sealed record Selection(Guid[] Ids);
    private static PlannerException InvalidResponse() => new(502, "The generation provider returned an invalid response.");
}
