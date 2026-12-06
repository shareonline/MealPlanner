using MealPlanner.Application;
using Microsoft.Extensions.Caching.Memory;

namespace MealPlanner.Infrastructure.Recipes;

public sealed record PreparedPhoto(byte[] Full, byte[] Thumbnail, string? SourceSlug, RecipeCredit? WebCredit = null);
public sealed record PhotoPreview(Guid Token, byte[] Thumbnail, RecipeCredit? Credit);

public sealed class RecipePhotoDrafts : IDisposable
{
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 64 * 1024 * 1024 });

    public PhotoPreview Add(Guid recipeId, PreparedPhoto photo)
    {
        var token = Guid.NewGuid();
        cache.Set((recipeId, token), photo, new MemoryCacheEntryOptions().SetAbsoluteExpiration(TimeSpan.FromMinutes(45))
            .SetSize(photo.Full.Length + photo.Thumbnail.Length + 256));
        if (!cache.TryGetValue((recipeId, token), out _))
            throw new PlannerException(503, "Der er ikke plads til flere billedforslag lige nu. Prøv igen senere.");
        return new(token, photo.Thumbnail, photo.WebCredit ?? RecipeCredit.FromSlug(photo.SourceSlug));
    }

    public PreparedPhoto? Get(Guid recipeId, Guid? token) => token is null ? null :
        cache.Get<PreparedPhoto>((recipeId, token.Value)) ?? throw PlannerException.Conflict("Billedforslaget er udløbet. Hent et nyt, eller fjern forslaget og gem opskriften.");

    public void Dispose() => cache.Dispose();
}
