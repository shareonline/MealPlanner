namespace MealPlanner.Domain;

public enum Difficulty { Easy, Medium, Advanced }
public enum MealType { Breakfast, Lunch, Dinner, Snack }
public enum PlanStatus { Draft, Published }
public enum Unit { Gram, Kilogram, Millilitre, Litre, Piece, Teaspoon, Tablespoon, Pinch, ToTaste }

public sealed class Recipe
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public int LatestNumber { get; set; }
    public Guid Version { get; set; } = Guid.NewGuid();
    public bool Favorite { get; set; }
    public bool IsStandard { get; set; } = true;
    public string? SourceSlug { get; set; }
    public int? Rating { get; set; }
    public RecipeImage? Image { get; set; }
    public List<RecipeRevision> Revisions { get; } = [];
}

public sealed class RecipeRevision
{
    public Guid RecipeId { get; set; }
    public Recipe Recipe { get; set; } = null!;
    public int Number { get; set; }
    public DateTime CreatedUtc { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string? AdaptationNotes { get; set; }
    public int BaseServings { get; set; }
    public int PreparationMinutes { get; set; }
    public int CookingMinutes { get; set; }
    public Difficulty Difficulty { get; set; }
    public Nutrition NutritionPerServing { get; set; } = new();
    public decimal? EstimatedCostDkkPerServing { get; set; }
    public int[] SeasonMonths { get; set; } = [];
    public string[] Tags { get; set; } = [];
    public List<RecipeIngredient> Ingredients { get; } = [];
    public List<RecipeStep> Steps { get; } = [];
}

public sealed record Nutrition(decimal Calories = 0, decimal ProteinGrams = 0,
    decimal CarbohydrateGrams = 0, decimal FatGrams = 0);

public sealed class Ingredient
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class RecipeIngredient
{
    public Guid RecipeId { get; set; }
    public int Number { get; set; }
    public int Position { get; set; }
    public string IngredientKey { get; set; } = "";
    public Ingredient Ingredient { get; set; } = null!;
    public decimal? Quantity { get; set; }
    public Unit Unit { get; set; }
    public string? Note { get; set; }
}

public sealed class RecipeStep
{
    public Guid RecipeId { get; set; }
    public int Number { get; set; }
    public int Position { get; set; }
    public string Instruction { get; set; } = "";
}

public sealed class RecipeImage
{
    public string? SourceSlug { get; set; }
    public string? CreditName { get; set; }
    public string? CreditUrl { get; set; }
    public string? License { get; set; }
    public string? LicenseUrl { get; set; }
    public Guid RecipeId { get; set; }
    public Guid Version { get; set; } = Guid.NewGuid();
    public byte[] Full { get; set; } = [];
    public byte[] Thumbnail { get; set; } = [];
}
