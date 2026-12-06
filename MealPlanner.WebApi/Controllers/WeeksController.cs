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
    RecipeService recipes, PlanService plans, ShoppingService shopping, AiKitchen ai, LocalKitchenAgent agent, TimeProvider clock,
    PhotoRecipeCatalog catalog, IllustratedRecipeService illustrated, KitchenConfiguration configuration) : ControllerBase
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
    public async Task<object> Prompt(DateOnly start, string? language, CancellationToken ct, bool withPhotos = true)
    {
        await EnsureEmptyAsync(start, ct);
        var household = await settings.ReadAsync(ct);
        var prompt = DinnerPrompt.Build(start, household, language) + await recipes.ExclusionPromptAsync(ct);
        if (withPhotos) prompt += PhotoRecipeCatalog.Instructions(await catalog.ForWeekAsync(household, 7, ct));
        return new { prompt };
    }

    [HttpPost("generate"), Authorize(Policy = "Plan")]
    public async Task<PlanView> Generate(DateOnly start, CancellationToken ct, string source = "library", string? language = null, bool withPhotos = true)
    {
        await EnsureEmptyAsync(start, ct);
        if (source is "provider" or "local" or "auto")
        {
            var household = await settings.ReadAsync(ct);
            var options = withPhotos ? await catalog.ForWeekAsync(household, 7, ct) : null;
            var (menu, origin) = await Suggest(DinnerPrompt.Build(start, household, language), source, 7, options, ct);
            return await SaveMenu(start, menu, household, origin, ct, options);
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
        if (!await db.Recipes.AnyAsync(r => r.IsStandard || r.SourceSlug == null, ct))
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

    private async Task<(WeekRecipes, string)> Suggest(string prompt, string source, int days, List<PhotoRecipe>? options, CancellationToken ct)
    {
        if (source is not ("local" or "auto" or "provider")) throw PlannerException.Invalid("Ukendt opskriftskilde.");
        prompt += await recipes.ExclusionPromptAsync(ct);
        if (options != null) prompt += PhotoRecipeCatalog.Instructions(options);
        for (var attempt = 0; ; attempt++)
        {
            WeekRecipes? menu = null;
            var origin = "Local agent";
            if (source != "provider")
                menu = await agent.TryGenerateAsync(prompt, ct, days, waitForWorker: source == "local");
            if (menu is null)
            {
                if (source == "local")
                    throw new PlannerException(503, "Ingen lokal agent hentede opgaven. Kontrollér agentens status.", "local_agent");
                if (await configuration.SavedTargetAsync(ct) == "codex")
                {
                    menu = await agent.TryGenerateAsync(prompt, ct, days, containerCodexOnly: true, waitForWorker: true)
                        ?? throw new PlannerException(503, "Containerens Codex-agent hentede ikke opgaven. Kør systemctl status mealplanner-codex --no-pager i containeren.", "local_agent");
                }
                else
                {
                    menu = await ai.SuggestWeekAsync(prompt, ct);
                    origin = "AI provider";
                }
            }
            if (!TryValidateModel(menu) || menu.Recipes.Length != days || menu.Recipes.Any(r => r is null))
                throw new PlannerException(502, "AI-udbyderen returnerede en ufuldstændig madplan.");
            try { await recipes.EnsureNewAsync(menu.Recipes, ct); return (menu, origin); }
            catch (PlannerException ex) when (ex.Status == 409 && attempt == 0)
            {
                prompt += "\nYour previous proposal contained a duplicate. Select other dishes. " + ex.Message;
            }
        }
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
            var prompt = DinnerPrompt.Build(first, household, input.Language, count) + "\nChoose alternatives to " + JsonSerializer.Serialize(oldNames);
            var options = input.WithPhotos ? await catalog.ForWeekAsync(household, count, token) : null;
            var (menu, _) = await Suggest(prompt, input.Source, count, options, token);
            return await StoreDinners(first, menu, household, token, options);
        }, ct);
        return new { start };
    }

    [HttpPost("recipes"), Authorize(Policy = "Plan")]
    public async Task<PlanView> FromAgent(DateOnly start, WeekRecipes menu, CancellationToken ct)
    {
        await EnsureEmptyAsync(start, ct);
        if (menu.Recipes.Length != 7 || menu.Recipes.Any(r => r is null)) throw PlannerException.Invalid("Each day needs a recipe.");
        List<PhotoRecipe>? options = null;
        if (menu.Recipes.Any(r => r.SourceSlug != null))
        {
            await recipes.EnsureNewAsync(menu.Recipes, ct);
            options = [];
            foreach (var recipe in menu.Recipes)
            {
                if (recipe.SourceSlug == null || await catalog.ReadAsync(recipe.SourceSlug, ct) is not { } photo)
                    throw new PlannerException(422, "Vælg en kilde med billede for hver af ugens retter.");
                options.Add(photo);
            }
        }
        return await SaveMenu(start, menu, await settings.ReadAsync(ct), "Household agent", ct, options);
    }

    private async Task<PlanView> SaveMenu(DateOnly start, WeekRecipes menu, PlannerSettings household, string source, CancellationToken ct, List<PhotoRecipe>? options = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await EnsureEmptyAsync(start, ct);
        var meals = await StoreDinners(start, menu, household, ct, options);
        var plan = await plans.SaveAsync(null, default, new() { StartDate = start, EndDate = End(start), Meals = meals }, ct,
            new GenerationRecord { Source = source, GeneratedUtc = clock.GetUtcNow().UtcDateTime });
        await tx.CommitAsync(ct);
        return plan;
    }

    private async Task<MealInput[]> StoreDinners(DateOnly start, WeekRecipes menu, PlannerSettings household, CancellationToken ct, List<PhotoRecipe>? options)
    {
        await recipes.EnsureNewAsync(menu.Recipes, ct);
        var meals = new List<MealInput>();
        foreach (var recipe in menu.Recipes)
        {
            var date = start.AddDays(meals.Count);
            var minutes = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? household.WeekendMinutes : household.WeekdayMinutes;
            if (recipe.NutritionPerServing.Calories < household.MinCalories || recipe.NutritionPerServing.Calories > household.MaxCalories ||
                recipe.NutritionPerServing.ProteinGrams < household.MinProtein || recipe.NutritionPerServing.ProteinGrams > household.MaxProtein ||
                recipe.PreparationMinutes + recipe.CookingMinutes > minutes)
                throw new PlannerException(422, $"The dinner for {date:yyyy-MM-dd} exceeds the household time or nutrition limits.");
            var detail = options != null ? await illustrated.SaveAsync(recipe, options, ct) :
                await recipes.SaveAsync(null, default, recipe, ct, generated: true);
            meals.Add(new(date, MealType.Dinner, detail.Recipe.Id, household.Servings, detail.Recipe.Revision));
        }
        return meals.ToArray();
    }
}
