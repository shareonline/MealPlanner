using MealPlanner.Application;
using MealPlanner.Infrastructure.Persistence;

namespace MealPlanner.Infrastructure.Recipes;

public sealed class IllustratedRecipeService(PlannerDbContext db, RecipeService recipes, RecipeImageService images)
{
    public Task<Guid> SavePhotoAsync(Guid recipeId, Guid version, PhotoRecipe source, CancellationToken ct) =>
        images.StoreAsync(recipeId, version, (source.Full, source.Thumbnail), ct, source.ImageSourceSlug ?? source.Slug);

    public async Task<RecipeDetail> SaveAsync(RecipeInput input, IReadOnlyList<PhotoRecipe> options, CancellationToken ct)
    {
        var source = options.FirstOrDefault(s => s.Slug == input.SourceSlug);
        if (source is null || input.Ingredients.Select(i => i.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2 ||
            input.Steps.Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2 ||
            input.PreparationMinutes + input.CookingMinutes == 0 || input.NutritionPerServing.Calories <= 0)
            throw new PlannerException(422, "Forslaget mangler en gyldig billedkilde, ingredienser, trin, tidsforbrug eller næring.");
        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        var detail = await recipes.SaveAsync(null, default, input, ct, generated: true, verifiedSource: source.Slug);
        await SavePhotoAsync(detail.Recipe.Id, detail.Recipe.Version, source, ct);
        var saved = await recipes.ReadAsync(detail.Recipe.Id, null, ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return saved;
    }
}
