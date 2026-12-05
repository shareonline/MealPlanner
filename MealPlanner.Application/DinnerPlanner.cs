using MealPlanner.Domain;

namespace MealPlanner.Application;

public sealed record DayChoices(DateOnly Date, RecipeCard[] Recipes);

public static class DinnerPlanner
{
    // Each slot describes a cooking day. Its cost includes all portions reserved for leftovers.
    private sealed record CookingDay(DateOnly Date, int Portions, RecipeCard[] Options, decimal Cheapest);

    public static List<DayChoices> BuildChoices(DateOnly start, int days, int servings, GeneratePlan request,
        PlannerSettings settings, IReadOnlyList<RecipeCard> catalog, IReadOnlyDictionary<Guid, DateOnly> history,
        ILookup<Guid, string> ingredients, IReadOnlyDictionary<DateOnly, Guid>? excluded = null)
    {
        int interval = request.ReuseLeftovers ? 2 : 1;
        var slots = new List<CookingDay>();
        for (int offset = 0; offset < days; offset += interval)
        {
            var date = start.AddDays(offset);
            int minutes = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? settings.WeekendMinutes : settings.WeekdayMinutes;
            int portions = servings * Math.Min(interval, days - offset);
            var options = catalog.Where(r => (excluded is null || r.Id != excluded.GetValueOrDefault(date)) && r.TotalMinutes <= minutes &&
                (!request.BudgetDkk.HasValue || r.EstimatedCostDkkPerServing.HasValue)).ToArray();
            if (options.Length == 0) throw new PlannerException(422, $"No recipe meets the nutrition, time and price requirements on {date:yyyy-MM-dd}.");
            slots.Add(new(date, portions, options, options.Min(r => r.EstimatedCostDkkPerServing ?? 0) * portions));
        }
        // Split discretionary spending across cooking days. Any combination offered to the AI stays within budget.
        decimal? allowance = (request.BudgetDkk - slots.Sum(s => s.Cheapest)) / slots.Count;
        if (allowance < 0) throw new PlannerException(422, "The least expensive eligible menu exceeds the plan budget.");

        var choices = new List<DayChoices>();
        var recent = new Dictionary<Guid, DateOnly>(history);
        var selectedIngredients = new HashSet<string>();
        var preferred = settings.PreferredIngredients.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var counts = new int[ProteinMix.Groups.Length];
        var groups = catalog.ToDictionary(r => r.Id, r => ProteinMix.Classify(r.Tags, ingredients[r.Id]));
        int ryeDays = 0;
        foreach (var slot in slots)
        {
            if ((slot.Date.DayNumber - start.DayNumber) % 7 < interval) ryeDays = 0;
            var options = slot.Options.Where(r => allowance == null ||
                    r.EstimatedCostDkkPerServing * slot.Portions <= slot.Cheapest + allowance)
                .OrderByDescending(r => ProteinMix.Priority(groups[r.Id], settings.ProteinWeights, counts, choices.Count))
                .ThenBy(r => recent.GetValueOrDefault(r.Id) >= start)
                .ThenByDescending(r => IsRyeBread(r) == (ryeDays < settings.RyeBreadDays))
                .ThenByDescending(r => request.PreferSeasonal && r.SeasonMonths.Contains(slot.Date.Month))
                .ThenByDescending(r => ingredients[r.Id].Count(preferred.Contains))
                .ThenByDescending(r => request.FavorSharedIngredients ? ingredients[r.Id].Count(selectedIngredients.Contains) : 0)
                .ThenBy(r => recent.GetValueOrDefault(r.Id)).ThenByDescending(r => r.Favorite)
                .ThenByDescending(r => r.Rating).ThenBy(r => r.Id).Take(30).ToArray();
            var first = options[0];
            counts[groups[first.Id]]++;
            recent[first.Id] = slot.Date;
            selectedIngredients.UnionWith(ingredients[first.Id]);
            if (IsRyeBread(first)) ryeDays += slot.Portions / servings;
            choices.Add(new(slot.Date, options));
        }
        return choices;
    }

    private static bool IsRyeBread(RecipeCard recipe) => recipe.Tags.Contains("RyeBread", StringComparer.OrdinalIgnoreCase);
}
