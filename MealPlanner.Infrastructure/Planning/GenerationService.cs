using MealPlanner.Application;
using MealPlanner.Domain;
using MealPlanner.Infrastructure.Persistence;
using MealPlanner.Infrastructure.Recipes;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.Infrastructure.Planning;

public sealed class GenerationService(PlannerDbContext db, RecipeService recipes, PlanService plans,
    SettingsService preferences, AiKitchen ai, TimeProvider clock)
{
    public async Task<PlanView> GenerateAsync(GeneratePlan request, CancellationToken ct, bool scheduled = false, bool publish = false)
    {
        var settings = await preferences.ReadAsync(ct);
        var today = preferences.Today(settings);
        var start = request.StartDate ?? today.AddDays(((int)settings.WeekStartsOn - (int)today.DayOfWeek + 7) % 7);
        var days = request.Days ?? settings.Days;
        var meals = await SelectMealsAsync(request, settings, start, days, ct);
        var input = new PlanInput
        {
            StartDate = start, EndDate = start.AddDays(days - 1), Status = publish ? PlanStatus.Published : PlanStatus.Draft,
            Meals = meals
        };
        return await plans.SaveAsync(null, default, input, ct, new GenerationRecord
        {
            GeneratedUtc = clock.GetUtcNow().UtcDateTime, Source = request.UseAi ? ai.TextProvider : "Recipe library",
            ScheduledFor = scheduled ? start : null
        });
    }

    public async Task<MealInput[]> SelectMealsAsync(GeneratePlan request, PlannerSettings settings, DateOnly start, int days,
        CancellationToken ct, IReadOnlyDictionary<DateOnly, Guid>? excluded = null)
    {
        if (start.DayNumber > DateOnly.MaxValue.DayNumber - days + 1) throw PlannerException.Invalid("Date range exceeds the supported calendar.");
        var catalog = await recipes.Latest.Where(r => r.Recipe.IsStandard &&
                r.NutritionPerServing.Calories >= settings.MinCalories && r.NutritionPerServing.Calories <= settings.MaxCalories &&
                r.NutritionPerServing.ProteinGrams >= settings.MinProtein && r.NutritionPerServing.ProteinGrams <= settings.MaxProtein)
            .Select(RecipeService.Card).ToListAsync(ct);
        if (catalog.Count == 0 && !await db.Recipes.AnyAsync(r => r.IsStandard, ct))
            throw new PlannerException(422, "Markér mindst én ret som standardopskrift i biblioteket for at kunne generere en uge.");
        var history = await db.MealPlans.Where(p => p.Status == PlanStatus.Published).SelectMany(p => p.Meals)
            .Where(m => m.Date < start).GroupBy(m => m.RecipeId)
            .Select(g => new { Id = g.Key, Date = g.Max(m => m.Date) }).ToDictionaryAsync(x => x.Id, x => x.Date, ct);
        var ingredientRows = await recipes.Latest.SelectMany(r => r.Ingredients.Select(i => new { r.RecipeId, i.IngredientKey }))
            .Distinct().ToListAsync(ct);
        var servings = request.Servings ?? settings.Servings;
        var choices = DinnerPlanner.BuildChoices(start, days, servings, request, settings, catalog, history,
            ingredientRows.ToLookup(i => i.RecipeId, i => i.IngredientKey), excluded);
        var ids = request.UseAi ? await ai.SelectAsync(choices, settings, ct) : choices.Select(d => d.Recipes[0].Id).ToArray();
        var meals = new List<MealInput>();
        for (int index = 0; index < choices.Count; index++)
        {
            var day = choices[index];
            var recipe = day.Recipes.Single(r => r.Id == ids[index]);
            meals.Add(new(day.Date, MealType.Dinner, recipe.Id, servings, recipe.Revision));
            if (request.ReuseLeftovers && day.Date.DayNumber < start.DayNumber + days - 1)
                meals.Add(new(day.Date.AddDays(1), MealType.Dinner, recipe.Id, servings, recipe.Revision, day.Date));
        }
        return meals.ToArray();
    }

    public async Task GenerateIfDueAsync(bool useAi, CancellationToken ct)
    {
        var settings = await preferences.ReadAsync(ct);
        if (!settings.ScheduleEnabled) return;
        useAi = await db.KitchenConnections.Select(c => c.ScheduledAi).SingleAsync(ct) ?? useAi;
        var tomorrow = preferences.Today(settings).AddDays(1);
        if (tomorrow.DayOfWeek != settings.WeekStartsOn || await db.MealPlans.AnyAsync(p =>
            p.StartDate == tomorrow || (p.Status == PlanStatus.Published && p.StartDate <= tomorrow && p.EndDate >= tomorrow), ct)) return;
        await GenerateAsync(new(tomorrow, null, null, useAi), ct, scheduled: true);
    }
}
