using System.Text.Json;
using System.Text.Json.Serialization;
using MealPlanner.Application;
using MealPlanner.Domain;
using MealPlanner.Infrastructure.Persistence;
using MealPlanner.Infrastructure.Planning;
using MealPlanner.Infrastructure.Recipes;
using MealPlanner.WebApi.Hosting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.WebApi.Controllers;

[ApiController, Route("api/weeks/{start}")]
public sealed class WeeksController(PlannerDbContext db, SettingsService settings, GenerationService generator,
    RecipeService recipes, PlanService plans, ShoppingService shopping, AiKitchen ai, LocalKitchenAgent agent, TimeProvider clock) : ControllerBase
{
    private static DateOnly End(DateOnly start) => start.DayNumber <= DateOnly.MaxValue.DayNumber - 6
        ? start.AddDays(6) : throw PlannerException.Invalid("Choose a valid seven-day period.");

    [HttpGet("ingredients")]
    public Task<List<ShoppingItem>> Ingredients(DateOnly start, CancellationToken ct)
    {
        End(start);
        return shopping.WeekAsync(start, ct);
    }

    private async Task EnsureEmptyAsync(DateOnly start, CancellationToken ct)
    {
        var end = End(start);
        if (await db.MealPlans.AnyAsync(p => p.Status == PlanStatus.Published && p.StartDate <= end && p.EndDate >= start, ct))
            throw PlannerException.Conflict("This week overlaps a published plan. Choose another week.");
    }

    [HttpGet("prompt"), Authorize(Policy = "Plan")]
    public async Task<object> Prompt(DateOnly start, string? language, CancellationToken ct)
    {
        await EnsureEmptyAsync(start, ct);
        return new { prompt = Instructions(start, await settings.ReadAsync(ct), language) };
    }

    private static string Instructions(DateOnly start, PlannerSettings s, string? language, int days = 7)
    {
        var schedule = ProteinMix.Week(s.ProteinWeights).Take(days).Select((protein, i) => new {
            date = start.AddDays(i), protein,
            maxMinutes = start.AddDays(i).DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? s.WeekendMinutes : s.WeekdayMinutes
        });
        return (days == 7 ? "Create seven different dinner recipes. " : "Create one dinner recipe. ") + """
            Follow schedule order. Use the specified main protein for each day.
            Other means a free choice. Write the recipe text in the requested language. Respect household preferences.
            Return only JSON with a recipes array. Each recipe needs name, description, baseServings, preparationMinutes,
            cookingMinutes, difficulty (Easy, Medium or Advanced), nutritionPerServing (calories, proteinGrams,
            carbohydrateGrams, fatGrams), tags including the main protein, ingredients (name, quantity, unit), and
            steps (ordered instructions). Use Gram, Kilogram, Millilitre, Litre, Piece, Teaspoon, Tablespoon, Pinch
            or ToTaste as units. Only ToTaste has null quantity. Scale ingredients to baseServings, nutrition to one serving.
            Household and schedule:
            """ + JsonSerializer.Serialize(new { language = language?.StartsWith("en", StringComparison.OrdinalIgnoreCase) == true ? "English" : "Danish",
                s.Servings, s.MinCalories, s.MaxCalories, s.MinProtein, s.MaxProtein, s.PreferredIngredients, s.Preferences, schedule });
    }

    [HttpPost("generate"), Authorize(Policy = "Plan")]
    public async Task<PlanView> Generate(DateOnly start, CancellationToken ct, string source = "library", string? language = null)
    {
        await EnsureEmptyAsync(start, ct);
        if (source is "provider" or "local" or "auto")
        {
            var household = await settings.ReadAsync(ct);
            var (menu, origin) = await Suggest(Instructions(start, household, language), source, 7, ct);
            return await SaveMenu(start, menu, household, origin, ct);
        }
        if (source != "library") throw PlannerException.Invalid("Unknown recipe source.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Seed the empty library only once, including when two weeks are requested concurrently.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(60412026)", ct);
        await EnsureEmptyAsync(start, ct);
        await SeedLibrary(ct);
        var plan = await generator.GenerateAsync(new(start, 7, null), ct, publish: true);
        await tx.CommitAsync(ct);
        return plan;
    }

    private async Task SeedLibrary(CancellationToken ct)
    {
        if (!await db.Recipes.AnyAsync(ct))
        {
            var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
            foreach (var resource in new[] { "DecemberWeek", "MoreDinners" })
            {
                using var stream = typeof(WeeksController).Assembly.GetManifestResourceStream($"MealPlanner.WebApi.Examples.{resource}.json")!;
                foreach (var recipe in (await JsonSerializer.DeserializeAsync<RecipeInput[]>(stream, json, ct))!)
                    await recipes.SaveAsync(null, default, recipe, ct);
            }
        }
    }

    private async Task<(WeekRecipes, string)> Suggest(string prompt, string source, int days, CancellationToken ct)
    {
        if (source is not ("local" or "auto" or "provider")) throw PlannerException.Invalid("Ukendt opskriftskilde.");
        var menu = source == "provider" ? null : await agent.TryGenerateAsync(prompt, ct, days);
        var origin = menu is null ? "AI provider" : "Local agent";
        if (menu is null && source == "local") throw new PlannerException(503, "Start den lokale MealPlanner-agent og prøv igen.");
        menu ??= await ai.SuggestWeekAsync(prompt, ct);
        if (!TryValidateModel(menu) || menu.Recipes.Length != days || menu.Recipes.Any(r => r is null))
            throw new PlannerException(502, "AI-udbyderen returnerede en ufuldstændig madplan.");
        return (menu, origin);
    }

    [HttpPost("edit"), Authorize(Policy = "Plan")]
    public async Task<object> Edit(DateOnly start, WeekEdit input, CancellationToken ct)
    {
        await new WeekEditing(db, plans).EditAsync(start, input, async (first, count, excluded, token) => {
            var household = await settings.ReadAsync(token);
            if (input.Source == "library")
            {
                await SeedLibrary(token);
                return await generator.SelectMealsAsync(new(first, count, null), household, first, count, token, excluded);
            }
            var ids = excluded.Values.ToArray();
            var oldNames = await db.RecipeRevisions.Where(r => ids.Contains(r.RecipeId) && r.Number == r.Recipe.LatestNumber)
                .Select(r => r.Name).ToListAsync(token);
            var prompt = Instructions(first, household, input.Language, count) + "\nChoose alternatives to " + JsonSerializer.Serialize(oldNames);
            var (menu, _) = await Suggest(prompt, input.Source, count, token);
            return await StoreDinners(first, menu, household, token);
        }, ct);
        return new { start };
    }

    [HttpPost("recipes"), Authorize(Policy = "Plan")]
    public async Task<PlanView> FromAgent(DateOnly start, WeekRecipes menu, CancellationToken ct)
    {
        await EnsureEmptyAsync(start, ct);
        if (menu.Recipes.Length != 7 || menu.Recipes.Any(r => r is null)) throw PlannerException.Invalid("Each day needs a recipe.");
        return await SaveMenu(start, menu, await settings.ReadAsync(ct), "Household agent", ct);
    }

    private async Task<PlanView> SaveMenu(DateOnly start, WeekRecipes menu, PlannerSettings household, string source, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var meals = await StoreDinners(start, menu, household, ct);
        var plan = await plans.SaveAsync(null, default, new() { StartDate = start, EndDate = End(start), Meals = meals }, ct,
            new GenerationRecord { Source = source, GeneratedUtc = clock.GetUtcNow().UtcDateTime });
        await tx.CommitAsync(ct);
        return plan;
    }

    private async Task<MealInput[]> StoreDinners(DateOnly start, WeekRecipes menu, PlannerSettings household, CancellationToken ct)
    {
        var meals = new List<MealInput>();
        foreach (var recipe in menu.Recipes)
        {
            var date = start.AddDays(meals.Count);
            var minutes = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? household.WeekendMinutes : household.WeekdayMinutes;
            if (recipe.NutritionPerServing.Calories < household.MinCalories || recipe.NutritionPerServing.Calories > household.MaxCalories ||
                recipe.NutritionPerServing.ProteinGrams < household.MinProtein || recipe.NutritionPerServing.ProteinGrams > household.MaxProtein ||
                recipe.PreparationMinutes + recipe.CookingMinutes > minutes)
                throw new PlannerException(422, $"The dinner for {date:yyyy-MM-dd} exceeds the household time or nutrition limits.");
            var detail = await recipes.SaveAsync(null, default, recipe, ct);
            meals.Add(new(date, MealType.Dinner, detail.Recipe.Id, household.Servings, detail.Recipe.Revision));
        }
        return meals.ToArray();
    }
}
