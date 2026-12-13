using System.Text.Json;
using System.Text.Json.Serialization;
using MealPlanner.Application;
using MealPlanner.Domain;
using MealPlanner.Infrastructure.Persistence;
using MealPlanner.Infrastructure.Planning;
using MealPlanner.Infrastructure.Recipes;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.WebApi.Hosting;

public sealed class WeekPlanning(PlannerDbContext db, SettingsService settings, GenerationService generator,
    RecipeService recipes, PlanService plans, ShoppingService shopping, TimeProvider clock, PhotoRecipeCatalog catalog, WeekKitchen kitchen, WeekActivity activity)
{
    private static DateOnly End(DateOnly start) => start.DayNumber <= DateOnly.MaxValue.DayNumber - 6
        ? start.AddDays(6) : throw PlannerException.Invalid("Choose a valid seven-day period.");
    public async Task RunJob(DateOnly start, WeekEdit input, CancellationToken ct)
    {
        if (input.Action == "generate")
        {
            var end = End(start);
            if (!await db.MealPlans.AnyAsync(p => p.Status == PlanStatus.Published && p.StartDate <= end && p.EndDate >= start, ct))
            {
                await Generate(start, ct, input.Source, input.Language, input.WithPhotos, input.Instructions);
                return;
            }
            // An empty displayed week can fall inside a longer plan. Edit checks the expected slots again.
            input = input with { Action = "week" };
        }
        await Edit(start, input, ct);
    }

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

    public async Task<object> Prompt(DateOnly start, string? language, CancellationToken ct, bool withPhotos = true, string? instructions = null)
    {
        await EnsureEmptyAsync(start, ct);
        var household = await settings.ReadAsync(ct);
        var prompt = DinnerPrompt.Build(start, household, language, instructions: instructions) + await recipes.ExclusionPromptAsync(ct);
        if (withPhotos) prompt += PhotoRecipeCatalog.Instructions(await catalog.ForWeekAsync(household, 7, ct, keywords: instructions), !string.IsNullOrWhiteSpace(instructions));
        return new { prompt };
    }

    public async Task<PlanView> Generate(DateOnly start, CancellationToken ct, string source = "library", string? language = null, bool withPhotos = true, string? instructions = null)
    {
        await EnsureEmptyAsync(start, ct);
        if (source is "provider" or "local" or "auto")
        {
            var household = await settings.ReadAsync(ct);
            var options = await kitchen.Photos(household, 7, withPhotos, ct, instructions);
            var (menu, origin) = await kitchen.Suggest(DinnerPrompt.Build(start, household, language, instructions: instructions), source, 7, options, household, ct, !string.IsNullOrWhiteSpace(instructions));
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
        if (!await db.Recipes.AnyAsync(ct))
        {
            var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
            foreach (var resource in new[] { "DecemberWeek", "MoreDinners" })
            {
                using var stream = typeof(WeekPlanning).Assembly.GetManifestResourceStream($"MealPlanner.WebApi.Examples.{resource}.json")!;
                foreach (var recipe in (await JsonSerializer.DeserializeAsync<RecipeInput[]>(stream, json, ct))!)
                    await recipes.SaveAsync(null, default, recipe, ct);
            }
        }
    }

    public async Task<object> Edit(DateOnly start, WeekEdit input, CancellationToken ct)
    {
        var requirement = string.IsNullOrWhiteSpace(input.Requirement) ? null : new DinnerRequirement(input.Requirement);
        if (requirement != null && input.Action != "day")
            throw PlannerException.Invalid("Faste krav gælder kun for én dag.");
        await new WeekEditing(db, plans).EditAsync(start, input, async (first, count, excluded, token) => {
            var household = await settings.ReadAsync(token);
            var history = count == 1 ? await db.DinnerHistories.FindAsync([first], token) : null;
            var prior = history?.RecipeIds ?? [];
            MealInput[] meals;
            if (input.Source == "library")
            {
                await SeedLibrary(token);
                meals = await generator.SelectMealsAsync(new(first, count, null), household, first, count, token, excluded, requirement, prior);
            }
            else
            {
                meals = await SuggestAlternatives(start, first, count, input, household, requirement, prior, token);
            }
            // WeekEditing commits the history and replacement together. Never retain prompts.
            if (count == 1)
            {
                if (history == null) db.Add(history = new DinnerHistory { Date = first });
                history.RecipeIds = new[] { meals[0].RecipeId, excluded.GetValueOrDefault(first) }
                    .Concat(prior).Where(id => id != Guid.Empty).Distinct().Take(12).ToArray();
                await db.SaveChangesAsync(token);
            }
            return meals;
        }, ct);
        return new { start };
    }

    private async Task<MealInput[]> SuggestAlternatives(DateOnly start, DateOnly first, int count, WeekEdit input,
        PlannerSettings household, DinnerRequirement? requirement, Guid[] prior, CancellationToken ct)
    {
        var custom = requirement != null || !string.IsNullOrWhiteSpace(input.Instructions);
        var prompt = DinnerPrompt.Build(first, household, input.Language, count, input.Instructions);
        var keywords = requirement?.Text ?? input.Instructions;
        var end = End(start);
        var scheduled = await db.MealPlans.Where(p => p.Status == PlanStatus.Published).SelectMany(p => p.Meals)
            .Where(m => m.Date >= start && m.Date <= end && m.MealType == MealType.Dinner).OrderBy(m => m.Date)
            .Select(m => new { m.Date, m.Revision.Name, m.Revision.Description,
                ingredients = m.Revision.Ingredients.OrderBy(i => i.Position).Select(i => i.IngredientKey).ToArray() })
            .ToListAsync(ct);
        prompt += "\nChoose alternatives to this week's dinners: " + JsonSerializer.Serialize(scheduled.Select(m => new { m.Date, m.Name }));
        if (count == 1 && prior.Length > 0)
        {
            var previous = await db.RecipeRevisions.Where(r => prior.Contains(r.RecipeId) && r.Number == r.Recipe.LatestNumber)
                .Select(r => new { r.RecipeId, r.Name, ingredients = r.Ingredients.OrderBy(i => i.Position).Take(5).Select(i => i.IngredientKey).ToArray() })
                .ToDictionaryAsync(r => r.RecipeId, ct);
            prompt += "\nRecent dinners tried for this date, newest first. Avoid close variants too. Vary cooking style, base and sides unless specifically requested: " +
                JsonSerializer.Serialize(prior.Where(previous.ContainsKey).Select(id => new { previous[id].Name, previous[id].ingredients }));
        }
        if (!string.IsNullOrWhiteSpace(input.Instructions))
        {
            var current = scheduled.Where(m => count == 7 || m.Date == first).ToArray();
            if (count == 1 && requirement == null && current.Length > 0) keywords += " " + current[0].Name;
            prompt += "\nCurrently scheduled dinners referenced by the one-time request: " + JsonSerializer.Serialize(current);
        }
        if (requirement != null)
            prompt += "\nMandatory dinner requirement. Keep the requested dish in the title and use the actual required ingredients. Never substitute another protein. This overrides preferences and variety, while household exclusions and limits still apply. " +
                JsonSerializer.Serialize(new { requirement.Text, requirement.MainProtein });
        var options = await kitchen.Photos(household, count, input.WithPhotos, ct, keywords);
        var (menu, _) = await kitchen.Suggest(prompt, input.Source, count, options, household, ct, custom, requirement);
        return await kitchen.StoreDinners(first, menu, household, ct, options);
    }

    public async Task<PlanView> FromAgent(DateOnly start, WeekRecipes menu, CancellationToken ct)
    {
        await EnsureEmptyAsync(start, ct);
        if (menu.Recipes.Length != 7 || menu.Recipes.Any(r => r is null)) throw PlannerException.Invalid("Each day needs a recipe.");
        List<PhotoRecipe>? options = null;
        var household = await settings.ReadAsync(ct);
        if (menu.Recipes.Any(r => r.SourceSlug != null))
        {
            await recipes.EnsureNewAsync(menu.Recipes, ct);
            options = [];
            foreach (var recipe in menu.Recipes.Where(r => r.SourceSlug != null))
            {
                if (await catalog.ReadAsync(recipe.SourceSlug!, ct) is not { } photo)
                    throw new PlannerException(422, "Den valgte opskriftskilde kunne ikke bekræftes.");
                options.Add(photo);
            }
            await catalog.SelectPhotosAsync(options, household.SameSourcePhotosOnly, ct);
        }
        return await SaveMenu(start, menu, household, "Household agent", ct, options);
    }

    private async Task<PlanView> SaveMenu(DateOnly start, WeekRecipes menu, PlannerSettings household, string source, CancellationToken ct, List<PhotoRecipe>? options = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await EnsureEmptyAsync(start, ct);
        var meals = await kitchen.StoreDinners(start, menu, household, ct, options);
        activity.Step("publish");
        var plan = await plans.SaveAsync(null, default, new() { StartDate = start, EndDate = End(start), Meals = meals }, ct,
            new GenerationRecord { Source = source, GeneratedUtc = clock.GetUtcNow().UtcDateTime });
        await tx.CommitAsync(ct);
        return plan;
    }

}
