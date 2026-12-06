using MealPlanner.Application;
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
