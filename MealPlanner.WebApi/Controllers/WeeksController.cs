using MealPlanner.Application;
using MealPlanner.Infrastructure.Planning;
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
    public Task<object> Prompt(DateOnly start, string? language, CancellationToken ct, bool withPhotos = true)
        => planning.Prompt(start, language, ct, withPhotos);

    [TraceWeek, HttpPost("generate"), Authorize(Policy = "Plan")]
    public Task<PlanView> Generate(DateOnly start, CancellationToken ct, string source = "library", string? language = null, bool withPhotos = true)
        => planning.Generate(start, ct, source, language, withPhotos);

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
}
