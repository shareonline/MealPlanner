using System.ComponentModel.DataAnnotations;
using MealPlanner.Application;
using MealPlanner.Domain;
using MealPlanner.Infrastructure.Planning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MealPlanner.WebApi.Controllers;

[ApiController, Route("api/mealplans")]
public sealed class MealPlansController(PlanService plans, GenerationService generator, SettingsService settings) : ControllerBase
{
    [HttpGet]
    public Task<Page<PlanSummary>> List(CancellationToken ct, PlanStatus? status,
        [Range(1, 1000000)] int page = 1, [Range(1, 100)] int pageSize = 25) =>
        plans.ListAsync(page, pageSize, status, ct);

    [HttpGet("{id:guid}")]
    public Task<PlanView> Get(Guid id, CancellationToken ct) => plans.ReadAsync(id, ct);

    [HttpGet("current")]
    public async Task<PlanView> Current(DateOnly? date, CancellationToken ct) =>
        await plans.CurrentAsync(date ?? await settings.TodayAsync(ct), ct);

    [HttpGet("today")]
    public async Task<PlannedMealView> Today(CancellationToken ct, MealType mealType = MealType.Dinner) =>
        await OnDay(await settings.TodayAsync(ct), mealType, ct);

    [HttpGet("tomorrow")]
    public async Task<PlannedMealView> Tomorrow(CancellationToken ct, MealType mealType = MealType.Dinner) =>
        await OnDay((await settings.TodayAsync(ct)).AddDays(1), mealType, ct);

    private async Task<PlannedMealView> OnDay(DateOnly date, MealType type, CancellationToken ct) =>
        (await plans.CalendarAsync(date, date, type, ct)).SingleOrDefault() ?? throw PlannerException.Missing("Scheduled meal");

    [HttpGet("statistics")]
    public async Task<PlanStatistics> Statistics([FromQuery, BindRequired] DateOnly from, [FromQuery, BindRequired] DateOnly to,
        MealType? mealType, CancellationToken ct) => PlanStatistics.From(await plans.CalendarAsync(from, to, mealType, ct));

    [HttpGet("upcoming")]
    public async Task<IReadOnlyList<PlannedMealView>> Upcoming(DateOnly? from, MealType? mealType, CancellationToken ct,
        [Range(1, 366)] int days = 7)
    {
        var start = from ?? await settings.TodayAsync(ct);
        if (start.DayNumber > DateOnly.MaxValue.DayNumber - days + 1) throw PlannerException.Invalid("Date range exceeds the supported calendar.");
        return await plans.CalendarAsync(start, start.AddDays(days - 1), mealType, ct);
    }

    [HttpPost, Authorize(Policy = "Manage")]
    public async Task<ActionResult<PlanView>> Create(PlanInput input, CancellationToken ct)
    {
        var result = await plans.SaveAsync(null, default, input, ct);
        return CreatedAtAction(nameof(Get), new { id = result.Id }, result);
    }

    [HttpPut("{id:guid}"), Authorize(Policy = "Manage")]
    public Task<PlanView> Update(Guid id, [FromQuery, BindRequired] Guid version, PlanInput input, CancellationToken ct) =>
        plans.SaveAsync(id, version, input, ct);

    [HttpPut("{id:guid}/meals/{date}/{mealType}"), Authorize(Policy = "Manage")]
    public Task<PlanView> ReplaceMeal(Guid id, DateOnly date, MealType mealType, [FromQuery, BindRequired] Guid version,
        MealReplacement input, CancellationToken ct) => plans.ReplaceMealAsync(id, version, date, mealType, input, ct);

    [HttpPost("{id:guid}/publish"), Authorize(Policy = "Manage")]
    public Task<PlanView> Publish(Guid id, [FromQuery, BindRequired] Guid version, CancellationToken ct) =>
        plans.PublishAsync(id, version, ct);

    [HttpPost("generate"), Authorize(Policy = "Manage")]
    public async Task<ActionResult<PlanView>> Generate(GeneratePlan input, CancellationToken ct)
    {
        var result = await generator.GenerateAsync(input, ct);
        return CreatedAtAction(nameof(Get), new { id = result.Id }, result);
    }

    [HttpDelete("{id:guid}"), Authorize(Policy = "Manage")]
    public async Task<IActionResult> Delete(Guid id, [FromQuery, BindRequired] Guid version, CancellationToken ct)
    {
        await plans.DeleteAsync(id, version, ct);
        return NoContent();
    }
}
