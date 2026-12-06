using System.Text.Json;
using System.Text.RegularExpressions;
using MealPlanner.Domain;

namespace MealPlanner.Application;

public sealed class SuggestionFilter(PlannerSettings settings)
{
    private static readonly Regex Separators = new(@"[^\p{L}\p{Nd}]+");
    private static string Words(string value) => Separators.Replace(value.Normalize().ToLowerInvariant(), " ").Trim();
    private readonly string[] dishes = settings.AvoidedRecipes.Select(Words).ToArray();
    private readonly string[] avoided = settings.AvoidedIngredients.Select(Words).ToArray();
    private readonly string[] lessOften = settings.LessOftenIngredients.Select(Words).ToArray();

    private static bool Matches(string value, string[] terms, bool ingredient = false)
    {
        if (terms.Length == 0) return false;
        var words = " " + Words(value) + " ";
        // Long ingredient names also match compounds such as "kyllingebryst".
        return terms.Any(term => words.Contains(" " + term + (ingredient && term.Length >= 4 ? "" : " "), StringComparison.Ordinal));
    }

    public bool Allows(string name, string? sourceSlug, IEnumerable<string> ingredients) =>
        !Matches(name, dishes) && (sourceSlug == null || !Matches(RecipeCredit.DishSlug(sourceSlug), dishes))
        && (avoided.Length == 0 || !ingredients.Any(i => Matches(i, avoided, ingredient: true)));

    public bool LessOften(IEnumerable<string> ingredients) =>
        lessOften.Length > 0 && ingredients.Any(i => Matches(i, lessOften, ingredient: true));

    public void Check(RecipeInput recipe)
    {
        if (!Allows(recipe.Name, recipe.SourceSlug, recipe.Ingredients.Select(i => i.Name)))
            throw new PlannerException(422, $"Retten {recipe.Name} rammer husstandens fravalg.", "household_exclusions");
    }

    public static string Instructions(PlannerSettings s) =>
        s.AvoidedRecipes.Length + s.AvoidedIngredients.Length + s.LessOftenIngredients.Length == 0 ? "" :
        "\nNever suggest the listed avoided dishes or use avoided ingredients, including translations and variants. " +
        "Prefer alternatives to lessOftenIngredients, allowing them occasionally. These exclusions take precedence over the requested protein and other preferences. " +
        JsonSerializer.Serialize(new { avoidedRecipes = s.AvoidedRecipes, avoidedIngredients = s.AvoidedIngredients, lessOftenIngredients = s.LessOftenIngredients });
}
