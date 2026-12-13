using MealPlanner.Domain;

namespace MealPlanner.Application;

public sealed record DayChoices(DateOnly Date, RecipeCard[] Recipes, Guid[]? LessOftenRecipeIds = null);

public static class DinnerPlanner
{
    // Each slot describes a cooking day. Its cost includes all portions reserved for leftovers.
    private sealed record CookingDay(DateOnly Date, int Portions, RecipeCard[] Options, decimal Cheapest);

    public static List<DayChoices> BuildChoices(DateOnly start, int days, int servings, GeneratePlan request,
        PlannerSettings settings, IReadOnlyList<RecipeCard> catalog, IReadOnlyDictionary<Guid, DateOnly> history,
        ILookup<Guid, string> ingredients, IReadOnlyDictionary<DateOnly, Guid>? excluded = null,
        DinnerRequirement? requirement = null, Guid[]? previousDinners = null)
    {
        int interval = request.ReuseLeftovers ? 2 : 1;
        var filter = new SuggestionFilter(settings);
        var eligible = catalog.Where(r => filter.Allows(r.Name, r.SourceSlug, ingredients[r.Id])).ToArray();
        var lessOften = eligible.Where(r => filter.LessOften(ingredients[r.Id])).Select(r => r.Id).ToHashSet();
        var slots = new List<CookingDay>();
        for (int offset = 0; offset < days; offset += interval)
        {
            var date = start.AddDays(offset);
            int minutes = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? settings.WeekendMinutes : settings.WeekdayMinutes;
            int portions = servings * Math.Min(interval, days - offset);
            var options = eligible.Where(r => (excluded is null || r.Id != excluded.GetValueOrDefault(date)) && r.TotalMinutes <= minutes &&
                (requirement == null || requirement.Matches(r.Name, r.Tags, ingredients[r.Id])) &&
                (!request.BudgetDkk.HasValue || r.EstimatedCostDkkPerServing.HasValue)).ToArray();
            if (options.Length == 0 && requirement != null)
                throw new PlannerException(422, "Ingen anden ret i biblioteket opfylder dagens krav og husstandens grænser.", "dinner_requirement");
            if (options.Length == 0 && eligible.Length < catalog.Count)
                throw new PlannerException(422, $"Ingen ret opfylder husstandens fravalg og øvrige krav den {date:yyyy-MM-dd}.", "household_exclusions");
            if (options.Length == 0) throw new PlannerException(422, $"No recipe meets the nutrition, time and price requirements on {date:yyyy-MM-dd}.");
            slots.Add(new(date, portions, options, options.Min(r => r.EstimatedCostDkkPerServing ?? 0) * portions));
        }
        // Split discretionary spending across cooking days. Any combination offered to the AI stays within budget.
        decimal? allowance = (request.BudgetDkk - slots.Sum(s => s.Cheapest)) / slots.Count;
        if (allowance < 0) throw new PlannerException(422, "The least expensive eligible menu exceeds the plan budget.");

        var choices = new List<DayChoices>();
        var recent = new Dictionary<Guid, DateOnly>(history);
        var lastLessOften = history.Where(entry => lessOften.Contains(entry.Key)).Select(entry => (DateOnly?)entry.Value).Max();
        var selectedIngredients = new HashSet<string>();
        var preferred = settings.PreferredIngredients.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var counts = new int[ProteinMix.Groups.Length];
        var groups = catalog.ToDictionary(r => r.Id, r => ProteinMix.Classify(r.Tags, ingredients[r.Id]));
        var thisWeek = days == 1 && excluded != null ? excluded.Values.ToHashSet() : [];
        // Most recent first. Cycle back to the oldest option only after exhausting alternatives.
        var seen = (previousDinners ?? []).Reverse().Select((id, i) => (id, rank: i + 1)).ToDictionary(x => x.id, x => x.rank);
        int ryeDays = 0;
        foreach (var slot in slots)
        {
            if ((slot.Date.DayNumber - start.DayNumber) % 7 < interval) ryeDays = 0;
            var options = slot.Options.Where(r => allowance == null ||
                    r.EstimatedCostDkkPerServing * slot.Portions <= slot.Cheapest + allowance)
                .OrderBy(r => thisWeek.Contains(r.Id))
                .ThenBy(r => seen.GetValueOrDefault(r.Id))
                .ThenBy(r => lessOften.Contains(r.Id) && lastLessOften.HasValue && slot.Date.DayNumber - lastLessOften.Value.DayNumber < 7)
                .ThenBy(r => recent.GetValueOrDefault(r.Id) >= start)
                .ThenBy(r => recent.TryGetValue(r.Id, out var last) && slot.Date.DayNumber - last.DayNumber < 7)
                .ThenBy(r => lessOften.Contains(r.Id))
                .ThenByDescending(r => IsRyeBread(r) == (ryeDays < settings.RyeBreadDays))
                .ThenByDescending(r => request.PreferSeasonal && r.SeasonMonths.Contains(slot.Date.Month))
                .ThenByDescending(r => ingredients[r.Id].Count(preferred.Contains))
                .ThenByDescending(r => request.FavorSharedIngredients ? ingredients[r.Id].Count(selectedIngredients.Contains) : 0)
                .ThenByDescending(r => ProteinMix.Priority(groups[r.Id], settings.ProteinWeights, counts, choices.Count))
                .ThenByDescending(r => recent.TryGetValue(r.Id, out var last)
                    ? (slot.Date.DayNumber - last.DayNumber) * (r.IsStandard ? 2 : 1)
                    : int.MaxValue)
                .ThenByDescending(r => r.IsStandard).ThenByDescending(r => r.Favorite)
                .ThenByDescending(r => r.Rating).ThenBy(r => r.Id).Take(30).ToArray();
            var first = options[0];
            if (lessOften.Contains(first.Id)) lastLessOften = slot.Date;
            counts[groups[first.Id]]++;
            recent[first.Id] = slot.Date;
            selectedIngredients.UnionWith(ingredients[first.Id]);
            if (IsRyeBread(first)) ryeDays += slot.Portions / servings;
            choices.Add(new(slot.Date, options, options.Where(r => lessOften.Contains(r.Id)).Select(r => r.Id).ToArray()));
        }
        return choices;
    }

    private static bool IsRyeBread(RecipeCard recipe) => recipe.Tags.Contains("RyeBread", StringComparer.OrdinalIgnoreCase);
}
