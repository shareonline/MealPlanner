using MealPlanner.Application;
using MealPlanner.Domain;
using MealPlanner.Infrastructure.Planning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MealPlanner.WebApi.Controllers;

[ApiController, Route("api/settings")]
public sealed class SettingsController(SettingsService settings) : ControllerBase
{
    [HttpGet]
    public Task<PlannerSettings> Get(CancellationToken ct) => settings.ReadAsync(ct);

    [HttpPut("protein-weights"), Authorize(Policy = "Manage")]
    public Task<PlannerSettings> SetWeights([FromQuery, BindRequired] Guid version, [FromBody] int[] weights, CancellationToken ct) =>
        settings.SetProteinWeightsAsync(version, weights, ct);

    [HttpPut, Authorize(Policy = "Manage")]
    public Task<PlannerSettings> Update([FromQuery, BindRequired] Guid version, SettingsInput input, CancellationToken ct) =>
        settings.UpdateAsync(version, input, ct);
}
