using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace MealPlanner.Infrastructure.Recipes;

// Keep complete candidates so an image host outage cannot invalidate an AI proposal.
public sealed class PhotoRecipeCache(string? directory, ILogger<PhotoRecipeCache> log) : IDisposable
{
    private const long Limit = 32 * 1024 * 1024;
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
    private readonly MemoryCache memory = new(new MemoryCacheOptions { SizeLimit = Limit });
    private readonly object disk = new();

    private FileInfo[] Files() => directory is null || !Directory.Exists(directory) ? [] :
        new DirectoryInfo(directory).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).ToArray();

    public string[] Slugs()
    {
        var slugs = memory.Keys.OfType<string>().ToHashSet();
        lock (disk)
        {
            try { foreach (var file in Files().Where(f => DateTime.UtcNow - f.LastWriteTimeUtc < Lifetime))
                slugs.Add(Path.GetFileNameWithoutExtension(file.Name)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.LogDebug(ex, "Cannot list cached recipes"); }
        }
        return slugs.ToArray();
    }

    private void Remember(PhotoRecipe recipe, TimeSpan ttl) =>
        memory.Set(recipe.Slug, recipe, new MemoryCacheEntryOptions().SetAbsoluteExpiration(ttl)
            .SetSize(recipe.Full.Length + recipe.Thumbnail.Length + 2L * (recipe.Method.Length + recipe.Ingredients.Sum(i => i.Length)) + 512));

    public PhotoRecipe? Get(string slug)
    {
        if (memory.TryGetValue(slug, out PhotoRecipe? cached)) return cached;
        if (directory is null) return null;
        lock (disk)
        {
            try
            {
                var file = new FileInfo(Path.Combine(directory, slug + ".json"));
                if (!file.Exists || file.Length > Limit) return null;
                var ttl = Lifetime - (DateTime.UtcNow - file.LastWriteTimeUtc);
                if (ttl <= TimeSpan.Zero) return null;
                using var stream = file.OpenRead();
                var recipe = JsonSerializer.Deserialize<PhotoRecipe>(stream);
                if (recipe?.Slug != slug || recipe.Full is not {Length: > 0} || recipe.Thumbnail is not {Length: > 0} ||
                    string.IsNullOrEmpty(recipe.Method) || string.IsNullOrEmpty(recipe.Name) || recipe.Ingredients is not {Length: > 0} ||
                    recipe.Ingredients.Any(string.IsNullOrEmpty)) return null;
                Remember(recipe, ttl);
                return recipe;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            { log.LogDebug(ex, "Ignoring an unreadable cached recipe"); return null; }
        }
    }

    public void Put(PhotoRecipe recipe)
    {
        Remember(recipe, Lifetime);
        if (directory is null) return;
        lock (disk)
        {
            var temp = Path.Combine(directory, "writing.tmp");
            try
            {
                Directory.CreateDirectory(directory);
                using (var stream = File.Create(temp)) JsonSerializer.Serialize(stream, recipe);
                File.Move(temp, Path.Combine(directory, recipe.Slug + ".json"), true);
                long total = 0;
                foreach (var file in Files())
                    if ((total += file.Length) > Limit || DateTime.UtcNow - file.LastWriteTimeUtc >= Lifetime) file.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.LogDebug(ex, "Cannot persist recipe cache"); }
        }
    }

    public void Dispose() => memory.Dispose();
}
