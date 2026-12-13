using MealPlanner.Application;
using System.ComponentModel.DataAnnotations;
using MealPlanner.Infrastructure.Planning;
using MealPlanner.Infrastructure.Recipes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Net.Http.Headers;

namespace MealPlanner.WebApi.Controllers;

[ApiController, Route("api/recipes/{id:guid}/image")]
public sealed class RecipeImagesController(RecipeImageService images, RecipeService recipes, AiKitchen ai) : ControllerBase
{
    [HttpGet, Produces("image/webp")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct, bool thumbnail = false)
    {
        var image = await images.ReadAsync(id, thumbnail, ct);
        Response.Headers.CacheControl = "private, no-cache";
        var tag = new EntityTagHeaderValue($"\"{image.Version:N}-{(thumbnail ? "thumb" : "full")}\"");
        return File(image.Bytes, "image/webp", lastModified: null, entityTag: tag);
    }

    [HttpPut, Consumes("multipart/form-data"), Authorize(Policy = "Edit"), RequestSizeLimit(RecipeImageService.MaxBytes + 65536)]
    public async Task<VersionResponse> Upload(Guid id, [FromQuery, BindRequired] Guid version, IFormFile file, CancellationToken ct)
    {
        await using var stream = file.OpenReadStream();
        return new(await images.SaveAsync(id, version, stream, ct));
    }

    [HttpPost("generate"), Authorize(Policy = "Edit")]
    public async Task<VersionResponse> Generate(Guid id, [FromQuery, BindRequired] Guid version, CancellationToken ct)
    {
        var recipe = (await recipes.ReadAsync(id, null, ct)).Recipe;
        if (recipe.Version != version) throw PlannerException.Conflict("The recipe changed. Reload its version.");
        var bytes = await ai.ImageAsync(recipe.Name, recipe.Description, ct);
        using var stream = new MemoryStream(bytes);
        return new(await images.SaveAsync(id, version, stream, ct));
    }

    [HttpPost("suggest"), Authorize(Policy = "Edit")]
    public async Task<PhotoPreview> Suggest(Guid id, RecipePhotoRequest input, [FromServices] PhotoRecipeCatalog catalog,
        [FromServices] SettingsService settings, [FromServices] RecipePhotoDrafts drafts, [FromServices] CommonsPhotoSearch commons, CancellationToken ct)
    {
        var current = (await recipes.ReadAsync(id, null, ct)).Recipe;
        if (input.Version != current.Version) throw PlannerException.Conflict("Opskriften er ændret. Åbn den igen.");
        var excluded = new PhotoExclusions(input.ExcludedPhotoKeys ?? []);
        if (current.ImageUrl != null)
            excluded.Add((await images.ReadAsync(id, true, ct)).Bytes, current.ImageCredit?.Url);
        if (!input.Generate)
        {
            var strict = (await settings.ReadAsync(ct)).SameSourcePhotosOnly;
            var photo = await catalog.FindDishPhotoAsync(current.SourceSlug, strict, input.Draft, ai, excluded, ct);
            if (photo is not null) return drafts.Add(id, new(photo.Full, photo.Thumbnail, photo.ImageSourceSlug ?? photo.Slug));
            if (strict) throw new PlannerException(422, "Der blev ikke fundet et nyt foto af retten hos opskriftens egen kilde.");
            var webPhoto = await commons.FindAsync(input.Draft, ai, excluded, ct);
            if (webPhoto is not null) return drafts.Add(id, webPhoto);
            throw new PlannerException(422, "Der blev ikke fundet et nyt foto, der matcher retten, i opskriftskilderne eller på Wikimedia Commons.");
        }
        var description = input.Draft.Description + " Ingredients: " + string.Join(", ", input.Draft.Ingredients.Select(i => i.Name));
        byte[] bytes;
        try { bytes = await ai.ImageAsync(input.Draft.Name, description, ct); }
        catch (PlannerException ex) when (ex.Target == "provider_config")
        { throw new PlannerException(503, "For at generere billeder skal du vælge en billedmodel under AI-forbindelse. Du kan også finde et kildefoto eller uploade et billede."); }
        using var stream = new MemoryStream(bytes);
        var data = await RecipeImageService.PrepareAsync(stream, 1, ct);
        if (excluded.ContainsPhoto(data.Thumbnail)) throw new PlannerException(422, "Billedmodellen returnerede samme billede. Prøv igen for at få en ny variant.");
        return drafts.Add(id, new(data.Full, data.Thumbnail, null));
    }

    [HttpPost("preview-link"), Authorize(Policy = "Edit")]
    public async Task<PhotoPreview> PreviewLink(Guid id, RecipePhotoLinkRequest input, [FromServices] PhotoRecipeCatalog catalog,
        [FromServices] SettingsService settings, [FromServices] RecipePhotoDrafts drafts, CancellationToken ct)
    {
        var recipe = (await recipes.ReadAsync(id, null, ct)).Recipe;
        if (input.Version != recipe.Version) throw PlannerException.Conflict("Opskriften er ændret. Åbn den igen.");
        var strict = (await settings.ReadAsync(ct)).SameSourcePhotosOnly;
        return drafts.Add(id, await catalog.ReadPhotoLinkAsync(input.Url, recipe.SourceSlug, strict, ct));
    }

    [HttpPost("preview-upload"), Consumes("multipart/form-data"), Authorize(Policy = "Edit"), RequestSizeLimit(RecipeImageService.MaxBytes + 65536)]
    public async Task<PhotoPreview> PreviewUpload(Guid id, [FromQuery, BindRequired] Guid version, IFormFile file,
        [FromServices] RecipePhotoDrafts drafts, CancellationToken ct)
    {
        if ((await recipes.ReadAsync(id, null, ct)).Recipe.Version != version)
            throw PlannerException.Conflict("Opskriften er ændret. Åbn den igen.");
        await using var stream = file.OpenReadStream();
        var data = await RecipeImageService.PrepareAsync(stream, 1, ct);
        return drafts.Add(id, new(data.Full, data.Thumbnail, null));
    }

    [HttpPost("from-source"), Authorize(Policy = "Edit")]
    public async Task<VersionResponse> FromSource(Guid id, [FromQuery, BindRequired] Guid version,
        [FromServices] PhotoRecipeCatalog catalog, [FromServices] SettingsService settings,
        [FromServices] IllustratedRecipeService illustrated, CancellationToken ct)
    {
        var recipe = (await recipes.ReadAsync(id, null, ct)).Recipe;
        if (recipe.Version != version) throw PlannerException.Conflict("The recipe changed. Reload its version.");
        if (recipe.SourceSlug is null) throw PlannerException.Invalid("Opskriften har ingen billedkilde.");
        var source = await catalog.ReadAsync(recipe.SourceSlug, ct)
            ?? throw new PlannerException(422, "Der er intet tilgængeligt foto hos opskriftens kilde.");
        List<PhotoRecipe> options = [source];
        await catalog.SelectPhotosAsync(options, (await settings.ReadAsync(ct)).SameSourcePhotosOnly, ct);
        return new(await illustrated.SavePhotoAsync(id, version, options[0], ct));
    }

    [HttpDelete, Authorize(Policy = "Edit")]
    public async Task<VersionResponse> Delete(Guid id, [FromQuery, BindRequired] Guid version, CancellationToken ct) =>
        new(await images.DeleteAsync(id, version, ct));
}

public sealed record VersionResponse(Guid Version);
public sealed record RecipePhotoLinkRequest(Guid Version, [Required, MaxLength(4096)] string Url);
public sealed record RecipePhotoRequest(Guid Version, RecipeInput Draft, bool Generate = false,
    [MaxLength(1024)] string[]? ExcludedPhotoKeys = null);
