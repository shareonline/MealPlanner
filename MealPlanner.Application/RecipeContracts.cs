using System.ComponentModel.DataAnnotations;
using MealPlanner.Domain;

namespace MealPlanner.Application;

public sealed class RecipeInput : IValidatableObject
{
    [MaxLength(200)] public string? SourceSlug { get; init; }
    [MaxLength(2000)] public string? AdaptationNotes { get; init; }
    [Required, MaxLength(200)] public required string Name { get; init; }
    [MaxLength(2000)] public string Description { get; init; } = "";
    [Range(1, 1000)] public int BaseServings { get; init; }
    [Range(0, 10080)] public int PreparationMinutes { get; init; }
    [Range(0, 10080)] public int CookingMinutes { get; init; }
    public Difficulty Difficulty { get; init; } = Difficulty.Easy;
    public required Nutrition NutritionPerServing { get; init; }
    [Range(typeof(decimal), "0", "1000000")] public decimal? EstimatedCostDkkPerServing { get; init; }
    [MaxLength(12)] public int[] SeasonMonths { get; init; } = [];
    [MaxLength(40)] public string[] Tags { get; init; } = [];
    [MinLength(1), MaxLength(200)] public required IngredientInput[] Ingredients { get; init; }
    [MinLength(1), MaxLength(200)] public required string[] Steps { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (SeasonMonths.Any(m => m is < 1 or > 12))
            yield return new("Season months must be between 1 and 12.", [nameof(SeasonMonths)]);
        if (Tags.Any(t => string.IsNullOrWhiteSpace(t) || t.Length > 80))
            yield return new("Tags must contain 1–80 characters.", [nameof(Tags)]);
        if (Steps.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 4000))
            yield return new("Each step must contain 1–4000 characters.", [nameof(Steps)]);
        if (Ingredients.Any(i => i is null))
            yield return new("Each ingredient requires a name and unit.", [nameof(Ingredients)]);
        if (new[] { NutritionPerServing.Calories, NutritionPerServing.ProteinGrams,
                NutritionPerServing.CarbohydrateGrams, NutritionPerServing.FatGrams }.Any(n => n is < 0 or > 100000))
            yield return new("Nutrient values must be between 0 and 100000.", [nameof(NutritionPerServing)]);
    }
}

public sealed class IngredientInput : IValidatableObject
{
    [Required, MaxLength(160)] public required string Name { get; init; }
    public decimal? Quantity { get; init; }
    public required Unit Unit { get; init; }
    [MaxLength(500)] public string? Note { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (Unit == Unit.ToTaste ? Quantity.HasValue : Quantity is null or < 0.0001m or > 1000000m)
            yield return new("Measured units require a positive quantity. Use null for ToTaste.", [nameof(Quantity)]);
    }
}

public sealed record RecipeCard(Guid Id, int Revision, Guid Version, string Name, string Description,
    int BaseServings, int PreparationMinutes, int CookingMinutes, Difficulty Difficulty, Nutrition NutritionPerServing,
    string[] Tags, decimal? EstimatedCostDkkPerServing, int[] SeasonMonths, bool Favorite, int? Rating, string? ImageUrl,
    bool IsStandard = true, string? SourceSlug = null, string? AdaptationNotes = null, string? ImageSourceSlug = null,
    [property: System.Text.Json.Serialization.JsonIgnore] RecipeCredit? WebPhotoCredit = null)
{
    public int TotalMinutes => PreparationMinutes + CookingMinutes;
    public RecipeCredit? SourceCredit => RecipeCredit.FromSlug(SourceSlug);
    public RecipeCredit? ImageCredit => WebPhotoCredit ?? RecipeCredit.FromSlug(ImageSourceSlug);
}

public sealed record RecipeDetail(RecipeCard Recipe, IReadOnlyList<IngredientInput> Ingredients, IReadOnlyList<string> Steps);
public sealed class WeekRecipes
{
    [MinLength(1), MaxLength(7)] public required RecipeInput[] Recipes { get; init; }
}
public sealed record Feedback(bool Favorite, [Range(1, 5)] int? Rating, bool? IsStandard = null);
public sealed record Page<T>(IReadOnlyList<T> Items, int PageNumber, int PageSize, int TotalCount)
{
    public int TotalPages => TotalCount == 0 ? 0 : 1 + (TotalCount - 1) / PageSize;
    public bool HasPreviousPage => PageNumber > 1 && TotalPages > 0;
    public bool HasNextPage => PageNumber < TotalPages;
}
public sealed class PlannerException(int status, string message, string? target = null) : Exception(message)
{
    public string? Target { get; } = target;
    public int Status { get; } = status;
    public static PlannerException Missing(string resource) => new(404, $"{resource} was not found.");
    public static PlannerException Conflict(string detail) => new(409, detail);
    public static PlannerException Invalid(string detail) => new(400, detail);
}
