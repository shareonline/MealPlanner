using MealPlanner.Application;
using System.ComponentModel.DataAnnotations;
using MealPlanner.Infrastructure.Planning;
using MealPlanner.Infrastructure.Persistence;
using MealPlanner.Infrastructure.Recipes;
using MealPlanner.WebApi.Hosting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MealPlanner.WebApi.Controllers;

[ApiController, Route("api/weeks/{start}")]
public sealed class WeeksController(WeekPlanning planning, WeekJobRunner jobs) : ControllerBase
{
    [HttpGet("ingredients")]
    public Task<List<ShoppingItem>> Ingredients(DateOnly start, CancellationToken ct)
        => planning.Ingredients(start, ct);

    [HttpGet("prompt"), Authorize(Policy = "Plan")]
    public Task<object> Prompt(DateOnly start, string? language, CancellationToken ct, bool withPhotos = true, [MaxLength(2000)] string? instructions = null)
        => planning.Prompt(start, language, ct, withPhotos, instructions);

    [TraceWeek, HttpPost("generate"), Authorize(Policy = "Plan")]
    public Task<PlanView> Generate(DateOnly start, CancellationToken ct, string source = "library", string? language = null, bool withPhotos = true,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] WeekRequestOptions? options = null)
        => planning.Generate(start, ct, source, language, withPhotos, options?.Instructions);

    [TraceWeek, HttpPost("edit"), Authorize(Policy = "Plan")]
    public Task<object> Edit(DateOnly start, WeekEdit input, CancellationToken ct)
        => planning.Edit(start, input, ct);

    [HttpPost("recipes"), Authorize(Policy = "Plan")]
    public Task<PlanView> FromAgent(DateOnly start, WeekRecipes menu, CancellationToken ct)
        => planning.FromAgent(start, menu, ct);

    [HttpPost("jobs/{id:guid}"), Authorize(Policy = "Plan")]
    public IActionResult StartJob(DateOnly start, Guid id, WeekEdit input)
        => Accepted(jobs.Start(id, start, input));

    [HttpGet("jobs/{id:guid}"), Authorize(Policy = "Plan")]
    public WeekReport Job(DateOnly start, Guid id) => jobs.Status(start, id);

    [HttpPost("meal/update"), Authorize(Policy = "Edit")]
    public async Task<RecipeDetail> UpdateMeal(DateOnly start, ScheduledRecipeUpdate change,
        [FromServices] PlannerDbContext db, [FromServices] PlanService plans, [FromServices] RecipeService recipes,
        [FromServices] RecipePhotoDrafts drafts, CancellationToken ct) =>
        (await new WeekEditing(db, plans).ChangeMealAsync(start, change.Slot, recipes, change.Recipe, change.Version, ct, drafts.Get(change.Slot.Id, change.PhotoToken)))!;

    [HttpPost("meal/remove"), Authorize(Policy = "Plan")]
    public async Task<IActionResult> RemoveMeal(DateOnly start, CalendarSlot slot, [FromServices] PlannerDbContext db,
        [FromServices] PlanService plans, [FromServices] RecipeService recipes, CancellationToken ct)
    {
        await new WeekEditing(db, plans).ChangeMealAsync(start, slot, recipes, null, default, ct);
        return NoContent();
    }
}

public sealed record ScheduledRecipeUpdate(CalendarSlot Slot, Guid Version, RecipeInput Recipe, Guid? PhotoToken = null);
public sealed record WeekRequestOptions([MaxLength(2000)] string? Instructions);
