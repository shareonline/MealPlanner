using System.Linq.Expressions;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MealPlanner.Application;
using MealPlanner.Domain;
using MealPlanner.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.Infrastructure.Recipes;

public sealed class RecipeService(PlannerDbContext db, TimeProvider clock)
{
    internal static readonly Expression<Func<RecipeRevision, RecipeCard>> Card = r => new RecipeCard(
        r.RecipeId, r.Number, r.Recipe.Version, r.Name, r.Description, r.BaseServings, r.PreparationMinutes,
        r.CookingMinutes, r.Difficulty, r.NutritionPerServing, r.Tags, r.EstimatedCostDkkPerServing, r.SeasonMonths, r.Recipe.Favorite, r.Recipe.Rating,
        r.Recipe.Image == null ? null : "/api/recipes/" + r.RecipeId + "/image", r.Recipe.IsStandard, r.Recipe.SourceSlug, r.AdaptationNotes,
        r.Recipe.Image == null ? null : r.Recipe.Image.SourceSlug,
        r.Recipe.Image == null || r.Recipe.Image.CreditUrl == null ? null :
            new RecipeCredit(r.Recipe.Image.CreditName!, r.Recipe.Image.CreditUrl, r.Recipe.Image.License, r.Recipe.Image.LicenseUrl));

    internal IQueryable<RecipeRevision> Latest => db.RecipeRevisions.AsNoTracking().Where(r => r.Number == r.Recipe.LatestNumber);

    public async Task<string[]> ExistingNamesAsync(CancellationToken ct) =>
        await Latest.Select(r => r.Name).OrderBy(n => n).ToArrayAsync(ct);

    public async Task<string> ExclusionPromptAsync(CancellationToken ct) =>
        "\nCreate different dishes. Do not rename or rephrase dishes already in the library: " +
        System.Text.Json.JsonSerializer.Serialize((await ExistingNamesAsync(ct)).TakeLast(250));

    public async Task EnsureNewAsync(IEnumerable<RecipeInput> proposed, CancellationToken ct)
    {
        var existing = await Latest.Select(r => new { r.Name, r.Recipe.SourceSlug }).ToListAsync(ct);
        var titles = existing.Select(r => DishKey(r.Name)).ToHashSet();
        var sources = existing.Where(r => r.SourceSlug != null).Select(r => DishKey(RecipeCredit.DishSlug(r.SourceSlug!))).ToHashSet();
        var detailed = proposed.Where(r => r.Ingredients.Length >= 2).ToArray();
        var sizes = detailed.Select(r => r.Ingredients.Length).Distinct().ToArray();
        var fingerprints = new HashSet<string>();
        if (sizes.Length > 0)
        {
            var candidates = await Latest.Where(r => sizes.Contains(r.Ingredients.Count)).Select(r => new {
                Ingredients = r.Ingredients.Select(i => i.IngredientKey).ToArray(),
                Steps = r.Steps.OrderBy(s => s.Position).Select(s => s.Instruction).ToArray()
            }).ToListAsync(ct);
            foreach (var candidate in candidates) fingerprints.Add(ContentKey(candidate.Ingredients, candidate.Steps));
        }
        foreach (var recipe in proposed)
            if (!titles.Add(DishKey(recipe.Name)) || (recipe.SourceSlug != null && !sources.Add(DishKey(RecipeCredit.DishSlug(recipe.SourceSlug)))) ||
                (recipe.Ingredients.Length >= 2 && !fingerprints.Add(ContentKey(recipe.Ingredients.Select(i => i.Name), recipe.Steps))))
                throw PlannerException.Conflict($"Retten findes allerede i biblioteket eller i forslaget: {recipe.Name}.");
    }

    private static string ContentKey(IEnumerable<string> ingredients, IEnumerable<string> steps) =>
        string.Join('|', ingredients.Select(DishKey).Order(StringComparer.Ordinal)) + ":" + DishKey(string.Join(' ', steps));

    internal static string DishKey(string name)
    {
        var text = name.ToLowerInvariant().Replace("æ", "ae").Replace("ø", "o").Normalize(NormalizationForm.FormD);
        text = string.Concat(text.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
        return string.Join(' ', Regex.Matches(text, @"[\p{L}\p{Nd}]+").Select(m => m.Value)
            .Where(s => s is not ("med" or "og" or "and" or "with")).Order(StringComparer.Ordinal));
    }

    public async Task<Page<RecipeCard>> ListAsync(string? search, string? tag, bool? favorite, int page, int pageSize, CancellationToken ct, bool? standard = null)
    {
        await using var tx = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct) : null;
        var query = Latest;
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(r => r.Name.ToLower().Contains(search.Trim().ToLower()));
        if (!string.IsNullOrWhiteSpace(tag)) query = query.Where(r => r.Tags.Contains(tag));
        if (favorite.HasValue) query = query.Where(r => r.Recipe.Favorite == favorite);
        if (standard.HasValue) query = query.Where(r => r.Recipe.IsStandard == standard);
        var count = await query.CountAsync(ct);
        var items = await query.OrderBy(r => r.Name).ThenBy(r => r.RecipeId).Skip((page - 1) * pageSize)
            .Take(pageSize).Select(Card).ToListAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return new(items, page, pageSize, count);
    }

    public async Task<RecipeDetail> ReadAsync(Guid id, int? revision, CancellationToken ct)
    {
        await using var tx = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct) : null;
        var query = db.RecipeRevisions.AsNoTracking().Where(r => r.RecipeId == id &&
            r.Number == (revision ?? r.Recipe.LatestNumber));
        var card = await query.Select(Card).SingleOrDefaultAsync(ct) ?? throw PlannerException.Missing("Recipe revision");
        var snapshot = db.RecipeRevisions.Where(r => r.RecipeId == id && r.Number == card.Revision);
        var ingredients = await snapshot.SelectMany(r => r.Ingredients).OrderBy(i => i.Position)
            .Select(i => new IngredientInput { Name = i.Ingredient.Name, Quantity = i.Quantity, Unit = i.Unit, Note = i.Note })
            .ToListAsync(ct);
        var steps = await snapshot.SelectMany(r => r.Steps).OrderBy(s => s.Position).Select(s => s.Instruction).ToListAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return new(card, ingredients, steps);
    }

    internal async Task<Recipe> ForUpdateAsync(Guid id, Guid version, CancellationToken ct)
    {
        var recipe = await db.Recipes.FindAsync([id], ct) ?? throw PlannerException.Missing("Recipe");
        if (recipe.Version != version) throw PlannerException.Conflict("The recipe changed. Reload its version.");
        recipe.Version = Guid.NewGuid();
        return recipe;
    }

    public async Task<RecipeDetail> SaveAsync(Guid? id, Guid version, RecipeInput input, CancellationToken ct, bool generated = false, string? verifiedSource = null, PreparedPhoto? photo = null)
    {
        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        // Serialize catalogue changes with generated inserts so a concurrent import cannot pass the same check.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(60412026)", ct);
        if (generated) await EnsureNewAsync([input], ct);
        var recipe = id is Guid key ? await ForUpdateAsync(key, version, ct) :
            new Recipe { IsStandard = !generated, SourceSlug = verifiedSource };
        if (id is null) db.Add(recipe);
        var notes = recipe.SourceSlug != null || id.HasValue ? input.AdaptationNotes?.Trim() : null;
        if (id.HasValue && notes is null)
            notes = await db.RecipeRevisions.Where(r => r.RecipeId == recipe.Id && r.Number == recipe.LatestNumber)
                .Select(r => r.AdaptationNotes).SingleAsync(ct);
        var revision = new RecipeRevision
        {
            Recipe = recipe, Number = ++recipe.LatestNumber, CreatedUtc = clock.GetUtcNow().UtcDateTime,
            Name = input.Name.Trim(), Description = input.Description.Trim(), BaseServings = input.BaseServings,
            AdaptationNotes = string.IsNullOrEmpty(notes) ? null : notes,
            PreparationMinutes = input.PreparationMinutes, CookingMinutes = input.CookingMinutes, Difficulty = input.Difficulty,
            EstimatedCostDkkPerServing = input.EstimatedCostDkkPerServing, SeasonMonths = input.SeasonMonths.Distinct().Order().ToArray(),
            NutritionPerServing = input.NutritionPerServing, Tags = input.Tags.Select(t => t.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
        };
        var names = input.Ingredients.Select(i => i.Name.Trim()).DistinctBy(Key).OrderBy(Key, StringComparer.Ordinal);
        foreach (var name in names)
            await db.Database.ExecuteSqlAsync(
                $"""INSERT INTO "Ingredients" ("Key", "Name") VALUES ({Key(name)}, {name}) ON CONFLICT ("Key") DO NOTHING""", ct);
        revision.Ingredients.AddRange(input.Ingredients.Select((i, index) => new RecipeIngredient
        {
            Position = index + 1, IngredientKey = Key(i.Name), Quantity = i.Quantity, Unit = i.Unit, Note = i.Note?.Trim()
        }));
        revision.Steps.AddRange(input.Steps.Select((s, index) => new RecipeStep { Position = index + 1, Instruction = s.Trim() }));
        db.Add(revision);
        if (photo is not null) await RecipeImageService.SetPhotoAsync(db, recipe.Id, photo, ct);
        await db.SaveChangesAsync(ct);
        var result = await ReadAsync(recipe.Id, revision.Number, ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return result;
    }

    private static string Key(string name) => name.Trim().ToLowerInvariant();

    public async Task<RecipeDetail> ReviewAsync(Guid id, Guid version, Feedback input, CancellationToken ct)
    {
        var recipe = await ForUpdateAsync(id, version, ct);
        recipe.Favorite = input.Favorite;
        if (input.IsStandard is bool standard) recipe.IsStandard = standard;
        recipe.Rating = input.Rating;
        await db.SaveChangesAsync(ct);
        return await ReadAsync(id, null, ct);
    }

    public async Task DeleteAsync(Guid id, Guid version, CancellationToken ct)
    {
        var recipe = await ForUpdateAsync(id, version, ct);
        db.Remove(recipe);
        await db.SaveChangesAsync(ct);
    }
}
