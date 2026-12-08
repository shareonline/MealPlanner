using MealPlanner.Application;
using Microsoft.Extensions.Caching.Memory;
using System.Security.Cryptography;
using System.Text;

namespace MealPlanner.Infrastructure.Recipes;

public sealed record PreparedPhoto(byte[] Full, byte[] Thumbnail, string? SourceSlug, RecipeCredit? WebCredit = null);
public sealed record PhotoPreview(Guid Token, byte[] Thumbnail, RecipeCredit? Credit)
{
    public string[] PhotoKeys => PhotoExclusions.Keys(Thumbnail, Credit?.Url);
}

public sealed class PhotoExclusions(IEnumerable<string> keys)
{
    private readonly HashSet<string> seen = new(keys, StringComparer.OrdinalIgnoreCase);
    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    public static string[] Keys(byte[] thumbnail, string? url) => url == null
        ? [Digest(thumbnail)] : [Digest(thumbnail), Digest(Encoding.UTF8.GetBytes(url))];
    public void Add(byte[] thumbnail, string? url) => seen.UnionWith(Keys(thumbnail, url));
    public bool ContainsPhoto(byte[] thumbnail) => seen.Contains(Digest(thumbnail));
    public bool ContainsSource(string? url) => url != null && seen.Contains(Digest(Encoding.UTF8.GetBytes(url)));
}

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
