using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MealPlanner.Application;

namespace MealPlanner.Infrastructure.Recipes;

internal sealed record RecipePage(string Name, string[] Ingredients, string Method, string[] Images);

internal sealed record PhotoSource(string Host, string Index)
{
    internal static readonly PhotoSource FoodHero = new("foodhero.org", "https://foodhero.org/sitemap.xml");
    internal static readonly PhotoSource MakeBetterFood = new("makebetterfood.com", "https://www.makebetterfood.com/recipes/entrees/");
    internal static readonly PhotoSource[] All = [FoodHero, MakeBetterFood];
    internal static PhotoSource ForKey(string key) => key.StartsWith(RecipeCredit.MakeBetterFoodPrefix, StringComparison.Ordinal)
        ? MakeBetterFood : FoodHero;

    private static Regex Pattern(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline,
        TimeSpan.FromSeconds(1));
    private static readonly Regex IndexLink = Pattern("""<h2\b[^>]*>\s*<a\b[^>]*\bhref=["']/recipes/([a-z0-9-]{1,196})/["']""");
    private static readonly Regex Title = Pattern("""<h1\b[^>]*\bitemprop=["']name["'][^>]*>(.*?)</h1>""");
    private static readonly Regex Steps = Pattern("""<li\b[^>]*\bclass=["'](ingredient|direction)\b[^"']*["'][^>]*>(.*?)</li>""");
    private static readonly Regex ImageTag = Pattern("""(?:<a\b[^>]*\bhref=["'](?<full>[^"']+)["'][^>]*>\s*)?<img\b(?=[^>]*\bitemprop=["']image["'])[^>]*\bsrc=["'](?<display>[^"']+)["']""");
    private static readonly Regex Tags = Pattern("<[^>]+>");

    internal bool Trusted(Uri uri) => uri.Scheme == "https" && (uri.Host == Host || uri.Host == "www." + Host)
        && uri.IsDefaultPort && uri.UserInfo.Length == 0;

    internal string[] Keys(string body)
    {
        if (this == MakeBetterFood)
            return IndexLink.Matches(body).Select(m => RecipeCredit.MakeBetterFoodPrefix + m.Groups[1].Value)
                .Where(k => RecipeCredit.FromSlug(k) != null).Distinct().ToArray();
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        return XDocument.Parse(body).Descendants(ns + "loc").Select(n =>
            Uri.TryCreate(n.Value, UriKind.Absolute, out var uri) && Trusted(uri) && uri.AbsolutePath.StartsWith("/recipes/", StringComparison.Ordinal)
                ? uri.AbsolutePath[9..].TrimEnd('/') : "").Where(k => RecipeCredit.FromSlug(k) != null && ForKey(k) == FoodHero)
            .Distinct().ToArray();
    }

    internal static RecipePage? ParseMakeBetterFood(string html)
    {
        static string Clean(string raw) => WebUtility.HtmlDecode(Tags.Replace(raw, "")).Trim();
        var name = Clean(Title.Match(html).Groups[1].Value);
        var steps = Steps.Matches(html).ToLookup(m => m.Groups[1].Value, m => Clean(m.Groups[2].Value));
        var ingredients = steps["ingredient"].Where(s => s.Length > 0).ToArray();
        var method = string.Join("\n", steps["direction"].Where(s => s.Length > 0));
        var image = ImageTag.Match(html);
        var photos = new[] { image.Groups["full"].Value, image.Groups["display"].Value }
            .Where(s => s.Length > 0).Select(s => WebUtility.HtmlDecode(s)).ToArray();
        return name.Length > 0 && ingredients.Length > 0 && method.Length > 0 && photos.Length > 0
            ? new(name, ingredients, method, photos) : null;
    }
}
