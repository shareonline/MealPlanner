using System.Text.Json;
using MealPlanner.Application;
using MealPlanner.Domain;

namespace MealPlanner.WebApi.Hosting;

internal static class DinnerPrompt
{
    public static string Build(DateOnly start, PlannerSettings s, string? language, int days = 7, string? instructions = null)
    {
        var schedule = Enumerable.Range(0, days).Select(i => new {
            date = start.AddDays(i),
            maxMinutes = start.AddDays(i).DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? s.WeekendMinutes : s.WeekdayMinutes
        });
        return (days == 7 ? "Create seven different dinner recipes. " : "Create one dinner recipe. ") + """
            Follow schedule order. Protein percentages are long-term preferences only, never quotas or exclusions.
            Even 0% is allowed. Prioritize specific requests and variety over these percentages.
            Other means a free choice. Write the recipe text in the requested language. Respect household preferences.
            Return only JSON with a recipes array. Each recipe needs name, description, baseServings, preparationMinutes,
            cookingMinutes, difficulty (Easy, Medium or Advanced), nutritionPerServing (calories, proteinGrams,
            carbohydrateGrams, fatGrams), tags including the main protein, ingredients (name, quantity, unit), and
            steps (ordered instructions). Use Gram, Kilogram, Millilitre, Litre, Piece, Teaspoon, Tablespoon, Pinch
            or ToTaste as units. Only ToTaste has null quantity. Scale ingredients to baseServings, nutrition to one serving.
            Household and schedule:
            """ + JsonSerializer.Serialize(new { language = language?.StartsWith("en", StringComparison.OrdinalIgnoreCase) == true ? "English" : "Danish",
                s.Servings, s.MinCalories, s.MaxCalories, s.MinProtein, s.MaxProtein, s.PreferredIngredients, s.Preferences,
                proteinPercentages = ProteinMix.Groups.Zip(s.ProteinWeights).ToDictionary(p => p.First, p => p.Second), schedule }) + SuggestionFilter.Instructions(s)
            + (string.IsNullOrWhiteSpace(instructions) ? "" :
                "\nFor this request, follow these cooking instructions, including a requested change of main protein. " +
                "Keep household exclusions, nutrition and time limits. If asked for a variation, retain the defining elements and name the new dish distinctly. " +
                "One-time request: " + JsonSerializer.Serialize(instructions.Trim()));
    }
}
