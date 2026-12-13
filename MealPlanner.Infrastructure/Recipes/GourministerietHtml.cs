using System.Net;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace MealPlanner.Infrastructure.Recipes;

internal static class GourministerietHtml
{
    public static string[] RecipeLinks(string html, PhotoSource source)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        var index = new Uri(source.Index);
        var links = doc.DocumentNode.SelectNodes("//h3//a[@href] | //a[@href][.//h3]");
        if (links == null) return [];
        return links.Where(a => !a.Ancestors().Any(n => n.Name is "nav" or "aside" or "footer"))
            .Select(a => Uri.TryCreate(index, WebUtility.HtmlDecode(a.GetAttributeValue("href", "")), out var uri)
                && uri.Segments.Length == 2 ? source.ToKey(uri) : null)
            .OfType<string>().Distinct().Take(150).ToArray();
    }

    public static RecipePage? ReadRecipe(string html)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        var root = doc.DocumentNode;
        var card = root.Descendants().FirstOrDefault(n => n.HasClass("wprm-recipe"))
            ?? root.SelectSingleNode("//main") ?? root;
        var name = card.Descendants().FirstOrDefault(n => n.HasClass("wprm-recipe-name")) ?? root.SelectSingleNode("//h1");
        if (name == null) return null;
        var ingredients = Entries(card, "wprm-recipe-ingredient", "Ingredienser");
        var steps = Entries(card, "wprm-recipe-instruction-text", "Fremgangsmåde");
        var title = Text(name);
        if (title.Length == 0 || ingredients.Length == 0 || steps.Length == 0) return null;
        var image = root.SelectSingleNode("//meta[@property='og:image']")?.GetAttributeValue("content", "")
            ?? card.SelectSingleNode(".//*[contains(@class,'wprm-recipe-image')]//img")?.GetAttributeValue("src", "");
        return new(title, ingredients, string.Join("\n", steps), string.IsNullOrWhiteSpace(image) ? [] : [WebUtility.HtmlDecode(image)]);
    }

    private static string[] Entries(HtmlNode card, string cssClass, string heading)
    {
        var marked = card.Descendants().Where(n => n.HasClass(cssClass)).Select(Text).Where(t => t.Length > 0).ToArray();
        if (marked.Length > 0) return marked;
        var section = false;
        var items = new List<string>();
        foreach (var node in card.Descendants())
        {
            if (node.Name is "h1" or "h2" or "h3")
                section = Text(node).Equals(heading, StringComparison.OrdinalIgnoreCase);
            else if (section && node.Name == "li" && !node.Ancestors("li").Any() && Text(node) is { Length: > 0 } item)
                items.Add(item);
        }
        return items.ToArray();
    }

    private static string Text(HtmlNode node) => Regex.Replace(WebUtility.HtmlDecode(string.Join(' ',
        node.Descendants("#text").Select(n => n.InnerText))), @"\s+", " ").Trim();
}
