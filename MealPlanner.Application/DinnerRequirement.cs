using System.Text.RegularExpressions;

namespace MealPlanner.Application;

// A short dish name, optionally followed by "med"/"with" and required ingredients.
// Check the actual ingredient list even when the title or AI tags claim the right meat.
public sealed class DinnerRequirement
{
    private static readonly Regex Words = new(@"[\p{L}\d]+");
    private static readonly Regex NotMeat = new(@"bouillon|fond\b|\bstock\b|\bbroth\b|plantebaseret|\bvegan\w*|\bplant.based\b", RegexOptions.IgnoreCase);
    private static readonly Dictionary<string, string> Proteins = new()
    {
        ["okse"] = "Beef", ["oksekød"] = "Beef", ["oksefars"] = "Beef", ["beef"] = "Beef",
        ["kylling"] = "Chicken", ["chicken"] = "Chicken",
        ["svin"] = "Pork", ["svinekød"] = "Pork", ["gris"] = "Pork", ["grisekød"] = "Pork", ["pork"] = "Pork",
        ["fisk"] = "Fish", ["fish"] = "Fish"
    };
    private readonly string[] dish;
    private readonly string[] ingredients;
    public string? MainProtein { get; }
    public string Text { get; }

    private static string[] Tokens(string text) => Words.Matches(text.Normalize().ToLowerInvariant())
        .Select(m => m.Value == "lasagna" ? "lasagne" : m.Value).ToArray();

    public DinnerRequirement(string text)
    {
        Text = text.Trim();
        var terms = Tokens(Text);
        var groups = terms.Where(Proteins.ContainsKey).Select(t => Proteins[t]).Distinct().ToArray();
        if (groups.Length > 1) throw PlannerException.Invalid("Vælg én hovedproteintype til retten.");
        MainProtein = groups.SingleOrDefault();
        var split = Array.FindIndex(terms, t => t is "med" or "with");
        bool Keyword(string t) => t is not ("og" or "and") && !Proteins.ContainsKey(t);
        dish = terms.Take(split < 0 ? terms.Length : split).Where(Keyword).ToArray();
        ingredients = split < 0 ? [] : terms.Skip(split + 1).Where(Keyword).ToArray();
        if (dish.Length + ingredients.Length == 0 && MainProtein == null)
            throw PlannerException.Invalid("Skriv en ret eller en ingrediens.");
    }

    private static string? Meat(string word) => word switch
    {
        _ when word.StartsWith("okse", StringComparison.Ordinal) || word == "beef" => "Beef",
        _ when word.StartsWith("kylling", StringComparison.Ordinal) || word == "chicken" => "Chicken",
        _ when word.StartsWith("svine", StringComparison.Ordinal) || word.StartsWith("grise", StringComparison.Ordinal)
            || word is "pork" or "gris" or "svin" or "bacon" or "skinke" or "ham" => "Pork",
        _ when word.StartsWith("fisk", StringComparison.Ordinal) || word.StartsWith("lakse", StringComparison.Ordinal)
            || word is "fish" or "laks" or "salmon" or "torsk" or "cod" or "tun" or "tuna" => "Fish",
        _ => null
    };

    public bool Matches(string name, string[] tags, IEnumerable<string> names)
    {
        var title = Tokens(name);
        if (!dish.All(t => title.Any(word => word == t ||
            (t.Length >= 4 && word.EndsWith(t, StringComparison.Ordinal) && Meat(word) != null)))) return false;
        if (ingredients.Length == 0 && MainProtein == null) return true;
        var items = names.ToArray();
        if (ingredients.Length > 0 && !ingredients.All(items.SelectMany(Tokens).ToHashSet().Contains)) return false;
        if (MainProtein == null) return true;
        var meats = items.Where(i => !NotMeat.IsMatch(i)).SelectMany(Tokens).Select(Meat).OfType<string>().ToHashSet();
        return meats.SetEquals([MainProtein]) &&
            !title.Concat(tags.SelectMany(Tokens)).Select(Meat).OfType<string>().Any(g => g != MainProtein);
    }

    public void Check(RecipeInput recipe)
    {
        if (!Matches(recipe.Name, recipe.Tags, recipe.Ingredients.Select(i => i.Name)))
            throw new PlannerException(422, "Retten opfylder ikke dagens faste krav.", "dinner_requirement");
    }
}
