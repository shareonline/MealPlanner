namespace MealPlanner.Application;

public sealed record RecipeCredit(string Name, string Url, string? License, string? LicenseUrl)
{
    public const string MakeBetterFoodPrefix = "mbf_";
    public static bool ValidHost(string? host) => host is { Length: > 0 and <= 200 } && host.Contains('.') &&
        !host.StartsWith("www.", StringComparison.Ordinal) && host.Split('.').All(label => label.Length is > 0 and <= 63 &&
            label[0] != '-' && label[^1] != '-' && label.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-')) &&
        host.Split('.')[^1].All(char.IsAsciiLetterLower) && Uri.CheckHostName(host) == UriHostNameType.Dns;

    public static string DishSlug(string key) => key.StartsWith("web_", StringComparison.Ordinal)
        ? key.TrimEnd('~').Split('~')[^1] : key.StartsWith(MakeBetterFoodPrefix, StringComparison.Ordinal) ? key[MakeBetterFoodPrefix.Length..] : key;

    public static RecipeCredit? FromSlug(string? key)
    {
        if (key is null || key.Length > 200) return null;
        if (key.StartsWith("web_", StringComparison.Ordinal))
        {
            var split = key.IndexOf('~');
            if (split < 5) return null;
            var host = key[4..split];
            var domain = host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
            var path = key[(split + 1)..];
            if (!ValidHost(domain) || domain is "foodhero.org" or "makebetterfood.com" ||
                path.TrimEnd('~').Split('~').Any(part => part.Length == 0 || !part.All(c =>
                    char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '_')) || path.Contains("~~")) return null;
            var name = domain switch { "mummum.dk" => "Mummum", "arla.dk" => "Arla", "gourministeriet.dk" => "Gourministeriet", _ => domain };
            return new(name, $"https://{host}/{path.Replace('~', '/')}", null, null);
        }
        var slug = DishSlug(key);
        if (slug.Length == 0 || !slug.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-')) return null;
        return key == slug ? new("Food Hero", $"https://foodhero.org/recipes/{slug}", null, null)
            : new("Make Better Food · Kevin Conroy", $"https://www.makebetterfood.com/recipes/{slug}/",
                "CC BY-NC-SA 3.0", "https://creativecommons.org/licenses/by-nc-sa/3.0/");
    }
}
