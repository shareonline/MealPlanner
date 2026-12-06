using System.Text.Json;
using MealPlanner.Application;
using MealPlanner.Domain;

namespace MealPlanner.WebApi.Hosting;

internal static class DinnerPrompt
{
    public static string Build(DateOnly start, PlannerSettings s, string? language, int days = 7)
    {
        var schedule = ProteinMix.Week(s.ProteinWeights).Take(days).Select((protein, i) => new {
            date = start.AddDays(i), protein,
            maxMinutes = start.AddDays(i).DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? s.WeekendMinutes : s.WeekdayMinutes
        });
        return (days == 7 ? "Create seven different dinner recipes. " : "Create one dinner recipe. ") + """
            Follow schedule order. Use the specified main protein for each day.
            Other means a free choice. Write the recipe text in the requested language. Respect household preferences.
            Return only JSON with a recipes array. Each recipe needs name, description, baseServings, preparationMinutes,
            cookingMinutes, difficulty (Easy, Medium or Advanced), nutritionPerServing (calories, proteinGrams,
            carbohydrateGrams, fatGrams), tags including the main protein, ingredients (name, quantity, unit), and
            steps (ordered instructions). Use Gram, Kilogram, Millilitre, Litre, Piece, Teaspoon, Tablespoon, Pinch
            or ToTaste as units. Only ToTaste has null quantity. Scale ingredients to baseServings, nutrition to one serving.
            Household and schedule:
            """ + JsonSerializer.Serialize(new { language = language?.StartsWith("en", StringComparison.OrdinalIgnoreCase) == true ? "English" : "Danish",
                s.Servings, s.MinCalories, s.MaxCalories, s.MinProtein, s.MaxProtein, s.PreferredIngredients, s.Preferences, schedule }) + SuggestionFilter.Instructions(s);
    }
}
