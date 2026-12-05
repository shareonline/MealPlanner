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
    public Task<Page<RecipeCard>> List(CancellationToken ct, string? search, string? tag, bool? favorite,
        [Range(1, 1000000)] int page = 1, [Range(1, 100)] int pageSize = 25) =>
        recipes.ListAsync(search, tag, favorite, page, pageSize, ct);

    [HttpGet("{id:guid}")]
    public Task<RecipeDetail> Get(Guid id, [Range(1, int.MaxValue)] int? revision, CancellationToken ct) =>
        recipes.ReadAsync(id, revision, ct);

    [HttpPost, Authorize(Policy = "Manage")]
    public async Task<ActionResult<RecipeDetail>> Create(RecipeInput input, CancellationToken ct)
    {
        var result = await recipes.SaveAsync(null, default, input, ct);
        return CreatedAtAction(nameof(Get), new { id = result.Recipe.Id }, result);
    }

    [HttpPut("{id:guid}"), Authorize(Policy = "Manage")]
    public Task<RecipeDetail> Update(Guid id, [FromQuery, BindRequired] Guid version, RecipeInput input, CancellationToken ct) =>
        recipes.SaveAsync(id, version, input, ct);

    [HttpPut("{id:guid}/feedback"), Authorize(Policy = "Manage")]
    public Task<RecipeDetail> Review(Guid id, [FromQuery, BindRequired] Guid version, Feedback input, CancellationToken ct) =>
        recipes.ReviewAsync(id, version, input, ct);

    [HttpDelete("{id:guid}"), Authorize(Policy = "Manage")]
    public async Task<IActionResult> Delete(Guid id, [FromQuery, BindRequired] Guid version, CancellationToken ct)
    {
        await recipes.DeleteAsync(id, version, ct);
        return NoContent();
    }

    [HttpPost("suggest"), Authorize(Policy = "Manage")]
    public async Task<RecipeInput> Suggest(RecipePrompt prompt, CancellationToken ct)
    {
        var result = await ai.SuggestRecipeAsync(prompt.Description, await settings.ReadAsync(ct), ct);
        if (!TryValidateModel(result)) throw new PlannerException(502, "The generated recipe failed validation.");
        return result;
    }
}

public sealed record RecipePrompt([Required, MaxLength(2000)] string Description);
