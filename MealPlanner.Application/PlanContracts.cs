using System.ComponentModel.DataAnnotations;
using MealPlanner.Domain;

namespace MealPlanner.Application;

public sealed record MealInput(DateOnly Date, MealType MealType, Guid RecipeId,
    [Range(1, 1000)] int Servings, [Range(1, int.MaxValue)] int? Revision = null, DateOnly? LeftoverFrom = null);

public sealed record MealReplacement(Guid RecipeId, [Range(1, 1000)] int Servings,
    [Range(1, int.MaxValue)] int? Revision = null, DateOnly? LeftoverFrom = null);

public sealed class PlanInput : IValidatableObject
{
    public required DateOnly StartDate { get; init; }
    public required DateOnly EndDate { get; init; }
    public PlanStatus Status { get; init; } = PlanStatus.Published;
    [MinLength(1), MaxLength(1464)] public required MealInput[] Meals { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (EndDate < StartDate || EndDate.DayNumber - StartDate.DayNumber >= 366)
            yield return new("A plan covers between 1 and 366 calendar days.");
        if (Meals.Any(m => m is null || m.Date < StartDate || m.Date > EndDate))
            yield return new("Every meal must fall within the plan's dates.", [nameof(Meals)]);
        else if (Meals.DistinctBy(m => (m.Date, m.MealType)).Count() != Meals.Length)
            yield return new("Each date and meal type can be scheduled once.", [nameof(Meals)]);
    }
}

public sealed record PlannedMealView(DateOnly Date, MealType MealType, int Servings, RecipeCard Recipe, DateOnly? LeftoverFrom, int CookServings);
public sealed record GenerationView(string Source, DateTime GeneratedUtc);
public sealed record PlanSummary(Guid Id, Guid Version, DateOnly StartDate, DateOnly EndDate, PlanStatus Status, int MealCount);
public sealed record PlanView(Guid Id, Guid Version, DateOnly StartDate, DateOnly EndDate, PlanStatus Status,
    IReadOnlyList<PlannedMealView> Meals, GenerationView? Generation)
{
    public decimal? EstimatedCostDkk => Meals.Any(m => m.Recipe.EstimatedCostDkkPerServing is null)
        ? null : Meals.Sum(m => m.Recipe.EstimatedCostDkkPerServing * m.Servings);
    public decimal? AverageCalories => Meals.Count == 0 ? null : decimal.Round(Meals.Average(m => m.Recipe.NutritionPerServing.Calories), 1);
    public decimal? AverageProteinGrams => Meals.Count == 0 ? null : decimal.Round(Meals.Average(m => m.Recipe.NutritionPerServing.ProteinGrams), 1);
}

public sealed record RecipeFrequency(Guid RecipeId, string Name, int Meals, int Servings);
public sealed record PlanStatistics(int Meals, int Servings, int CookingSessions, int LeftoverMeals,
    decimal? AverageCaloriesPerServing, decimal? AverageProteinGramsPerServing, decimal? EstimatedCostDkk,
    IReadOnlyList<RecipeFrequency> Recipes)
{
    public static PlanStatistics From(IReadOnlyList<PlannedMealView> meals)
    {
        int servings = meals.Sum(m => m.Servings);
        var frequencies = meals.GroupBy(m => m.Recipe.Id)
            .Select(g => new RecipeFrequency(g.Key, g.Last().Recipe.Name, g.Count(), g.Sum(m => m.Servings)))
            .OrderByDescending(r => r.Meals).ThenBy(r => r.Name).ToList();
        return new(meals.Count, servings, meals.Count(m => m.LeftoverFrom == null), meals.Count(m => m.LeftoverFrom != null),
            servings == 0 ? null : decimal.Round(meals.Sum(m => m.Recipe.NutritionPerServing.Calories * m.Servings) / servings, 1),
            servings == 0 ? null : decimal.Round(meals.Sum(m => m.Recipe.NutritionPerServing.ProteinGrams * m.Servings) / servings, 1),
            meals.Any(m => m.Recipe.EstimatedCostDkkPerServing == null) ? null : meals.Sum(m => m.Recipe.EstimatedCostDkkPerServing * m.Servings),
            frequencies);
    }
}

public sealed record ShoppingItem(string IngredientKey, string Name, Unit Unit, decimal? Quantity, bool Checked);
public sealed record ShoppingUpdate([Required, MaxLength(160)] string IngredientKey, Unit Unit, bool Checked);
public sealed record GeneratePlan(DateOnly? StartDate, [Range(1, 31)] int? Days,
    [Range(1, 1000)] int? Servings, bool UseAi = false, bool ReuseLeftovers = false,
    bool PreferSeasonal = true, bool FavorSharedIngredients = true,
    [Range(typeof(decimal), "0", "1000000000")] decimal? BudgetDkk = null);

public sealed class SettingsInput : IValidatableObject
{
    [Required, MaxLength(120)] public required string TimeZoneId { get; init; }
    public required DayOfWeek WeekStartsOn { get; init; }
    [Range(1, 31)] public required int Days { get; init; }
    [Range(1, 1000)] public required int Servings { get; init; }
    [Range(0, 100000)] public required int MinCalories { get; init; }
    [Range(0, 100000)] public required int MaxCalories { get; init; }
    [Range(0, 100000)] public required int MinProtein { get; init; }
    [Range(0, 100000)] public required int MaxProtein { get; init; }
    [Range(1, 10080)] public required int WeekdayMinutes { get; init; }
    [Range(1, 10080)] public required int WeekendMinutes { get; init; }
    [MaxLength(2000)] public string Preferences { get; init; } = "";
    [MaxLength(30)] public string[]? RecipeSources { get; init; }
    [MaxLength(30)] public string[]? DisabledRecipeSources { get; init; }
    [Range(0, 7)] public int RyeBreadDays { get; init; } = 1;
    [MaxLength(50)] public string[] PreferredIngredients { get; init; } = [];
    [MaxLength(100)] public string[]? AvoidedIngredients { get; init; }
    [MaxLength(100)] public string[]? LessOftenIngredients { get; init; }
    [MaxLength(100)] public string[]? AvoidedRecipes { get; init; }
    public bool? SameSourcePhotosOnly { get; init; }
    public bool ScheduleEnabled { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (PreferredIngredients.Any(i => string.IsNullOrWhiteSpace(i) || i.Length > 160))
            yield return new("Preferred ingredients must contain 1–160 characters.", [nameof(PreferredIngredients)]);
        foreach (var (list, field, limit) in new[] {
            (AvoidedIngredients, nameof(AvoidedIngredients), 160), (LessOftenIngredients, nameof(LessOftenIngredients), 160),
            (AvoidedRecipes, nameof(AvoidedRecipes), 200) })
            if (list?.Any(item => string.IsNullOrWhiteSpace(item) || item.Length > limit || !item.Any(char.IsLetterOrDigit)) == true)
                yield return new($"Each entry must contain a name of at most {limit} characters.", [field]);
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(TimeZoneId, out _))
            yield return new("Unknown time zone.", [nameof(TimeZoneId)]);
        if (MinCalories > MaxCalories || MinProtein > MaxProtein)
            yield return new("Minimum nutrition targets must be at most their maximum.");
    }
}
