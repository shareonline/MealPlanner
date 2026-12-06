namespace MealPlanner.Application;

public sealed record RecipeCredit(string Name, string Url, string? License, string? LicenseUrl)
{
    public const string MakeBetterFoodPrefix = "mbf_";
    public static string DishSlug(string key) => key.StartsWith(MakeBetterFoodPrefix, StringComparison.Ordinal)
        ? key[MakeBetterFoodPrefix.Length..] : key;

    public static RecipeCredit? FromSlug(string? key)
    {
        if (key is null || key.Length > 200) return null;
        var slug = DishSlug(key);
        if (slug.Length == 0 || !slug.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-')) return null;
        return key == slug ? new("Food Hero", $"https://foodhero.org/recipes/{slug}", null, null)
            : new("Make Better Food · Kevin Conroy", $"https://www.makebetterfood.com/recipes/{slug}/",
                "CC BY-NC-SA 3.0", "https://creativecommons.org/licenses/by-nc-sa/3.0/");
    }
}
