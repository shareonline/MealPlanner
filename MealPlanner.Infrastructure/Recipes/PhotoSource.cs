using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MealPlanner.Application;

namespace MealPlanner.Infrastructure.Recipes;

internal sealed record RecipePage(string Name, string[] Ingredients, string Method, string[] Images);

internal sealed record PhotoSource(string Host, string Index)
{
    internal static readonly PhotoSource FoodHero = new("foodhero.org", "https://foodhero.org/sitemap.xml");
    internal static readonly PhotoSource MakeBetterFood = new("makebetterfood.com", "https://www.makebetterfood.com/recipes/entrees/");
    internal static readonly PhotoSource Arla = new("arla.dk", "https://www.arla.dk/sitemap.xml?type=Modules.Recipes.Business.SitemapUrlWriter.RecipeSitemapUrlWriter");
    internal static readonly PhotoSource Gourministeriet = new("gourministeriet.dk", "https://gourministeriet.dk/kategori/her-finder-du-de-seneste-opskrifter-paa-gourministeriet/");
    internal bool UsesWordPress => this != FoodHero && this != MakeBetterFood && this != Arla && this != Gourministeriet;
    internal static PhotoSource FromHost(string host) => host switch {
        "foodhero.org" => FoodHero, "makebetterfood.com" => MakeBetterFood, "arla.dk" => Arla,
        "gourministeriet.dk" => Gourministeriet,
        "mummum.dk" => new(host, "https://mummum.dk/wp-json/wp/v2/posts?categories=12&per_page=100&_fields=link"),
        _ => new(host, $"https://{host}/wp-json/wp/v2/posts?per_page=100&_fields=link")
    };

    internal string? ToKey(Uri uri)
    {
        if (!Trusted(uri) || uri.Query.Length > 0 || uri.Fragment.Length > 0) return null;
        var path = uri.AbsolutePath;
        if (this == Arla && (!path.StartsWith("/opskrifter/", StringComparison.Ordinal) || uri.Segments.Length != 3)) return null;
        string key;
        if (this == FoodHero || this == MakeBetterFood)
        {
            var parts = path.Trim('/').Split('/');
            if (parts.Length != 2 || parts[0] != "recipes" || parts[1].Contains('_')) return null;
            key = (this == FoodHero ? "" : RecipeCredit.MakeBetterFoodPrefix) + parts[1];
        }
        else key = "web_" + uri.Host + path.Replace('/', '~');
        return RecipeCredit.FromSlug(key) != null ? key : null;
    }

    internal bool Owns(string key) => RecipeCredit.FromSlug(key) is {} credit && Trusted(new Uri(credit.Url));

    internal static bool IsRecipeHost(string? slug, Uri photo)
    {
        if (RecipeCredit.FromSlug(slug) is not {} credit) return false;
        var host = new Uri(credit.Url).Host;
        var domain = host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
        return FromHost(domain).Trusted(photo, image: true);
    }

    private static Regex Pattern(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline,
        TimeSpan.FromSeconds(1));
    private static readonly Regex IndexLink = Pattern("""<h2\b[^>]*>\s*<a\b[^>]*\bhref=["']/recipes/([a-z0-9-]{1,196})/["']""");
    private static readonly Regex Title = Pattern("""<h1\b[^>]*\bitemprop=["']name["'][^>]*>(.*?)</h1>""");
    private static readonly Regex Steps = Pattern("""<li\b[^>]*\bclass=["'](ingredient|direction)\b[^"']*["'][^>]*>(.*?)</li>""");
    private static readonly Regex ImageTag = Pattern("""(?:<a\b[^>]*\bhref=["'](?<full>[^"']+)["'][^>]*>\s*)?<img\b(?=[^>]*\bitemprop=["']image["'])[^>]*\bsrc=["'](?<display>[^"']+)["']""");
    private static readonly Regex Tags = Pattern("<[^>]+>");
    private static readonly Regex PageLinks = Pattern("""<a\b[^>]*?\shref\s*=\s*["'](?<url>[^"'#]+)["']""");

    internal string[] LinkedRecipes(string html, Uri index) => PageLinks.Matches(html)
        .Select(match => Uri.TryCreate(index, WebUtility.HtmlDecode(match.Groups["url"].Value), out var uri) ? ToKey(uri) : null)
        .OfType<string>().Distinct().Take(150).ToArray();

    internal bool Trusted(Uri uri, bool image = false) => uri.Scheme == "https" && (uri.Host == Host || uri.Host == "www." + Host
        || image && this == Arla && uri.Host == "images.arla.com")
        && uri.IsDefaultPort && uri.UserInfo.Length == 0;

    internal string[] Keys(string body)
    {
        if (this == Gourministeriet) return GourministerietHtml.RecipeLinks(body, this);
        if (UsesWordPress)
        {
            using var index = JsonDocument.Parse(body);
            if (index.RootElement.ValueKind != JsonValueKind.Array) return [];
            return index.RootElement.EnumerateArray().Select(entry => entry.ValueKind == JsonValueKind.Object &&
                entry.TryGetProperty("link", out var link) && link.ValueKind == JsonValueKind.String &&
                Uri.TryCreate(link.GetString(), UriKind.Absolute, out var uri) ? ToKey(uri) : null)
                .OfType<string>().Distinct().ToArray();
        }
        if (this == MakeBetterFood)
            return IndexLink.Matches(body).Select(m => RecipeCredit.MakeBetterFoodPrefix + m.Groups[1].Value)
                .Where(k => RecipeCredit.FromSlug(k) != null).Distinct().ToArray();
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        return XDocument.Parse(body).Descendants(ns + "loc").Select(n =>
            Uri.TryCreate(n.Value, UriKind.Absolute, out var uri)
                ? ToKey(uri) : null).OfType<string>()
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
        return name.Length > 0 && ingredients.Length > 0 && method.Length > 0
            ? new(name, ingredients, method, photos) : null;
    }
}
