using MealPlanner.Application;
using MealPlanner.Infrastructure.Persistence;

namespace MealPlanner.Infrastructure.Recipes;

public sealed class IllustratedRecipeService(PlannerDbContext db, FoodHeroCatalog catalog, RecipeService recipes, RecipeImageService images)
{
    public async Task<RecipeDetail> SaveAsync(RecipeInput input, IReadOnlyList<PhotoRecipe> options, CancellationToken ct)
    {
        var source = options.FirstOrDefault(s => s.Slug == input.SourceSlug);
        if (source is null || input.Ingredients.Select(i => i.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2 ||
            input.Steps.Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2 ||
            input.PreparationMinutes + input.CookingMinutes == 0 || input.NutritionPerServing.Calories <= 0)
            throw new PlannerException(422, "Forslaget mangler en gyldig billedkilde, ingredienser, trin, tidsforbrug eller næring.");
        using var photo = new MemoryStream(await catalog.PhotoAsync(source, ct));
        var prepared = await RecipeImageService.PrepareAsync(photo, 160, ct);
        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        var detail = await recipes.SaveAsync(null, default, input, ct, generated: true, verifiedSource: source.Slug);
        await images.StoreAsync(detail.Recipe.Id, detail.Recipe.Version, prepared, ct);
        var saved = await recipes.ReadAsync(detail.Recipe.Id, null, ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return saved;
    }
}
