using MealPlanner.Application;
using MealPlanner.Domain;
using MealPlanner.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace MealPlanner.Infrastructure.Recipes;

public sealed record ImageContent(byte[] Bytes, Guid Version);

public sealed class RecipeImageService(PlannerDbContext db, RecipeService recipes)
{
    public const int MaxBytes = 8 * 1024 * 1024;

    public async Task<ImageContent> ReadAsync(Guid id, bool thumbnail, CancellationToken ct) =>
        await db.RecipeImages.Where(i => i.RecipeId == id)
            .Select(i => new ImageContent(thumbnail ? i.Thumbnail : i.Full, i.Version)).SingleOrDefaultAsync(ct)
        ?? throw PlannerException.Missing("Recipe image");

    public async Task<Guid> SaveAsync(Guid id, Guid version, Stream input, CancellationToken ct) =>
        await StoreAsync(id, version, await PrepareAsync(input, 1, ct), ct);

    public static async Task<(byte[] Full, byte[] Thumbnail)> PrepareAsync(Stream input, int minimumSide, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxBytes) throw new PlannerException(413, "Images are limited to 8 MiB.");
            buffer.Write(chunk, 0, read);
        }
        buffer.Position = 0;
        using var codec = SKCodec.Create(buffer);
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp))
            throw new PlannerException(415, "Upload a JPEG, PNG or WebP image.");
        if ((long)codec.Info.Width * codec.Info.Height > 16000000)
            throw PlannerException.Invalid("Images are limited to 16 megapixels.");
        if (Math.Min(codec.Info.Width, codec.Info.Height) < minimumSide)
            throw new PlannerException(422, "Kildens billede er for lille til opskriften.");
        using var bitmap = new SKBitmap(new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            throw PlannerException.Invalid("The image could not be decoded.");
        return (Encode(bitmap, 2560), Encode(bitmap, 480));
    }

    internal async Task<Guid> StoreAsync(Guid id, Guid version, (byte[] Full, byte[] Thumbnail) data, CancellationToken ct, string? sourceSlug = null)
    {
        var recipe = await recipes.ForUpdateAsync(id, version, ct);
        await SetPhotoAsync(db, recipe, new(data.Full, data.Thumbnail, sourceSlug), ct);
        await db.SaveChangesAsync(ct);
        return recipe.Version;
    }

    internal static async Task SetPhotoAsync(PlannerDbContext db, Recipe recipe, PreparedPhoto data, CancellationToken ct)
    {
        if (data.WebCredit is {} credit && !PhotoSource.IsRecipeHost(recipe.SourceSlug, new Uri(credit.Url)) &&
            await db.Settings.AnyAsync(s => s.SameSourcePhotosOnly, ct))
            throw PlannerException.Conflict("Husstanden bruger nu kun fotos fra opskriftens kilde. Fjern netbilledet, og gem igen.");
        var image = await db.RecipeImages.FindAsync([recipe.Id], ct);
        if (image is null) db.Add(image = new RecipeImage { RecipeId = recipe.Id });
        image.Full = data.Full;
        image.Thumbnail = data.Thumbnail;
        image.SourceSlug = data.SourceSlug;
        image.CreditName = data.WebCredit?.Name;
        image.CreditUrl = data.WebCredit?.Url;
        image.License = data.WebCredit?.License;
        image.LicenseUrl = data.WebCredit?.LicenseUrl;
        image.Version = Guid.NewGuid();
    }

    private static byte[] Encode(SKBitmap bitmap, int limit)
    {
        var scale = Math.Min(1d, (double)limit / Math.Max(bitmap.Width, bitmap.Height));
        var size = new SKImageInfo(Math.Max(1, (int)Math.Round(bitmap.Width * scale)), Math.Max(1, (int)Math.Round(bitmap.Height * scale)));
        using var resized = scale < 1 ? bitmap.Resize(size, new SKSamplingOptions(SKCubicResampler.Mitchell)) : null;
        using var encoded = (resized ?? bitmap).Encode(SKEncodedImageFormat.Webp, limit > 512 ? 92 : 84);
        return encoded.ToArray();
    }

    public async Task<Guid> DeleteAsync(Guid id, Guid version, CancellationToken ct)
    {
        var recipe = await recipes.ForUpdateAsync(id, version, ct);
        var image = await db.RecipeImages.FindAsync([id], ct) ?? throw PlannerException.Missing("Recipe image");
        db.Remove(image);
        await db.SaveChangesAsync(ct);
        return recipe.Version;
    }
}
