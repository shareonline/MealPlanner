namespace MealPlanner.Application;

public static class ProteinMix
{
    public static readonly string[] Groups = ["Chicken", "Pork", "Beef", "Fish", "Other"];
    private static readonly string[][] Ingredients = [
        ["chicken", "kylling"], ["pork", "svin", "gris", "hamburgerryg", "bacon", "skinke"],
        ["beef", "okse"], ["fish", "fisk", "salmon", "laks", "torsk", "cod fillet", "tuna", "tunfilet"]
    ];

    public static int Classify(string[] tags, IEnumerable<string> ingredients)
    {
        int tagged = Array.FindIndex(Groups, group => tags.Contains(group, StringComparer.OrdinalIgnoreCase));
        if (tagged >= 0) return tagged;
        foreach (var ingredient in ingredients)
            for (int i = 0; i < Ingredients.Length; i++)
                if (Ingredients[i].Any(term => ingredient.Contains(term, StringComparison.OrdinalIgnoreCase))) return i;
        return Groups.Length - 1;
    }

    // Largest deficit against the requested cumulative shares. A zero share is a last resort.
    public static int Priority(int group, int[] weights, int[] counts, int planned) =>
        weights[group] == 0 ? int.MinValue : weights[group] * (planned + 1) - counts[group] * 100;

    public static string[] Week(int[] weights)
    {
        var counts = new int[Groups.Length];
        return Enumerable.Range(0, 7).Select(day =>
        {
            int group = Enumerable.Range(0, Groups.Length).MaxBy(i => Priority(i, weights, counts, day));
            counts[group]++;
            return Groups[group];
        }).ToArray();
    }
}
