namespace MealPlanner.Domain;

public sealed class MealPlan
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid Version { get; set; } = Guid.NewGuid();
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public PlanStatus Status { get; set; }
    public DateTime CreatedUtc { get; set; }
    public GenerationRecord? Generation { get; set; }
    public List<PlannedMeal> Meals { get; } = [];
}

public sealed class PlannedMeal
{
    public Guid MealPlanId { get; set; }
    public DateOnly Date { get; set; }
    public MealType MealType { get; set; }
    public int Servings { get; set; }
    public DateOnly? LeftoverFrom { get; set; }
    public Guid RecipeId { get; set; }
    public int RecipeNumber { get; set; }
    public RecipeRevision Revision { get; set; } = null!;
}

public sealed class ShoppingCheck
{
    public Guid MealPlanId { get; set; }
    public string IngredientKey { get; set; } = "";
    public Unit Unit { get; set; }
}

public sealed class GenerationRecord
{
    public Guid MealPlanId { get; set; }
    public DateOnly? ScheduledFor { get; set; }
    public string Source { get; set; } = "";
    public DateTime GeneratedUtc { get; set; }
}

public sealed class PlannerSettings
{
    public int Id { get; set; } = 1;
    public Guid Version { get; set; }
    public string TimeZoneId { get; set; } = "Europe/Copenhagen";
    public DayOfWeek WeekStartsOn { get; set; } = DayOfWeek.Saturday;
    public int Days { get; set; } = 6;
    public int Servings { get; set; } = 2;
    public int MinCalories { get; set; } = 450;
    public int MaxCalories { get; set; } = 600;
    public int MinProtein { get; set; } = 35;
    public int MaxProtein { get; set; } = 50;
    public int WeekdayMinutes { get; set; } = 35;
    public int WeekendMinutes { get; set; } = 90;
    public string Preferences { get; set; } = "";
    public static IReadOnlyList<string> BuiltInSources { get; } = Array.AsReadOnly(new[] { "mummum.dk", "foodhero.org", "makebetterfood.com" });
    public string[] RecipeSources { get; set; } = ["mummum.dk", "arla.dk", "foodhero.org", "makebetterfood.com"];
    public IReadOnlyList<string> BuiltInRecipeSources => BuiltInSources;
    public string[] DisabledRecipeSources { get; set; } = [];
    public int RyeBreadDays { get; set; } = 1;
    public string[] PreferredIngredients { get; set; } = [];
    public string[] AvoidedIngredients { get; set; } = [];
    public string[] LessOftenIngredients { get; set; } = [];
    public string[] AvoidedRecipes { get; set; } = [];
    public bool SameSourcePhotosOnly { get; set; }
    public int[] ProteinWeights { get; set; } = [30, 20, 20, 15, 15];
    public bool ScheduleEnabled { get; set; }
}

public sealed class KitchenConnection
{
    public int Id { get; set; } = 1;
    public Guid Version { get; set; }
    public string Provider { get; set; } = "environment";
    public string? CodexModel { get; set; }
    public string? CodexEffort { get; set; }
    public string Model { get; set; } = "";
    public string Endpoint { get; set; } = "";
    public string ImageModel { get; set; } = "";
    public bool? ScheduledAi { get; set; }
    public string? ProtectedKey { get; set; }
}

public sealed class KitchenMember
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Role { get; set; } = "Reader";
    public string? TokenHash { get; set; }
}
