using System.ComponentModel.DataAnnotations;
using MealPlanner.Application;
using MealPlanner.Infrastructure.Planning;
using MealPlanner.Infrastructure.Recipes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MealPlanner.WebApi.Controllers;

[ApiController, Route("api/recipes")]
public sealed class RecipesController(RecipeService recipes, AiKitchen ai, SettingsService settings) : ControllerBase
{
    [HttpGet]
    public Task<Page<RecipeCard>> List(CancellationToken ct, string? search, string? tag, bool? favorite, bool? standard,
        [Range(1, 1000000)] int page = 1, [Range(1, 100)] int pageSize = 25) =>
        recipes.ListAsync(search, tag, favorite, page, pageSize, ct, standard);

    [HttpGet("{id:guid}")]
    public Task<RecipeDetail> Get(Guid id, [Range(1, int.MaxValue)] int? revision, CancellationToken ct) =>
        recipes.ReadAsync(id, revision, ct);

    [HttpPost, Authorize(Policy = "Edit")]
    public async Task<ActionResult<RecipeDetail>> Create(RecipeInput input, CancellationToken ct)
    {
        var result = await recipes.SaveAsync(null, default, input, ct);
        return CreatedAtAction(nameof(Get), new { id = result.Recipe.Id }, result);
    }

    [HttpPut("{id:guid}"), Authorize(Policy = "Edit")]
    public Task<RecipeDetail> Update(Guid id, [FromQuery, BindRequired] Guid version, RecipeInput input, CancellationToken ct) =>
        recipes.SaveAsync(id, version, input, ct);

    [HttpPut("{id:guid}/feedback"), Authorize(Policy = "Edit")]
    public Task<RecipeDetail> Review(Guid id, [FromQuery, BindRequired] Guid version, Feedback input, CancellationToken ct) =>
        recipes.ReviewAsync(id, version, input, ct);

    [HttpDelete("{id:guid}"), Authorize(Policy = "Edit")]
    public async Task<IActionResult> Delete(Guid id, [FromQuery, BindRequired] Guid version, CancellationToken ct)
    {
        await recipes.DeleteAsync(id, version, ct);
        return NoContent();
    }

    [HttpPost("suggest"), Authorize(Policy = "Edit")]
    public async Task<RecipeInput> Suggest(RecipePrompt prompt, CancellationToken ct)
    {
        var household = await settings.ReadAsync(ct);
        var result = await ai.SuggestRecipeAsync(prompt.Description + await recipes.ExclusionPromptAsync(ct), household, ct);
        if (!TryValidateModel(result)) throw new PlannerException(502, "The generated recipe failed validation.");
        new SuggestionFilter(household).Check(result);
        await recipes.EnsureNewAsync([result], ct);
        return result;
    }

    [HttpPost("discover"), Authorize(Policy = "Edit")]
    public async Task<RecipeDetail> Discover(RecipePrompt prompt, [FromServices] PhotoRecipeCatalog catalog,
        [FromServices] IllustratedRecipeService library, CancellationToken ct)
    {
        var household = await settings.ReadAsync(ct);
        var exclusions = await recipes.ExclusionPromptAsync(ct);
        var filter = new SuggestionFilter(household);
        await foreach (var keys in catalog.AvailableSourcesAsync(ct))
        {
            var available = keys.Where(key => filter.Allows(RecipeCredit.DishSlug(key), key, [])).ToList();
            for (var attempt = 0; attempt < 2 && available.Count > 0; attempt++)
            {
                string slug;
                try { slug = await ai.FindRecipeSourceAsync(prompt.Description + SuggestionFilter.Instructions(household), available.ToArray(), ct); }
                catch (PlannerException ex) when (ex.Status == 422) { break; }
                available.Remove(slug);
                PhotoRecipe? source;
                try { source = await catalog.ReadAsync(slug, ct); }
                catch (PlannerException ex) when (ex.Target == "photo_source") { continue; }
                if (source is null || !filter.Allows(source.Name, source.Slug, source.Ingredients)) continue;
                var result = await ai.SuggestRecipeAsync(prompt.Description + exclusions + PhotoRecipeCatalog.Instructions([source]), household, ct);
                if (!TryValidateModel(result)) throw new PlannerException(502, "AI returnerede en ufuldstændig opskrift.");
                if (result.AdaptationNotes is null)
                    throw new PlannerException(502, "AI-svaret mangler oplysninger om tilpasninger fra originalopskriften.");
                try
                {
                    filter.Check(result);
                    List<PhotoRecipe> selected = [source];
                    await catalog.SelectPhotosAsync(selected, household.SameSourcePhotosOnly, ct);
                    return await library.SaveAsync(result, selected, ct);
                }
                catch (PlannerException ex) when (ex.Status is 409 or 422) { }
            }
        }
        throw new PlannerException(422, "Der blev ikke fundet en ny opskrift med et brugbart billede.");
    }
}

public sealed record RecipePrompt([Required, MaxLength(2000)] string Description);
