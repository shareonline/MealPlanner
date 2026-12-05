using MealPlanner.Application;
using MealPlanner.Infrastructure.Planning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MealPlanner.WebApi.Controllers;

[ApiController, Route("api/mealplans/{id:guid}/shopping-list")]
public sealed class ShoppingListsController(ShoppingService shopping) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<ShoppingItem>> Get(Guid id, CancellationToken ct) => shopping.ReadAsync(id, ct);

    [HttpPut, Authorize(Policy = "Manage")]
    public async Task<IActionResult> Check(Guid id, [FromQuery, BindRequired] Guid version, ShoppingUpdate input, CancellationToken ct)
    {
        await shopping.SetCheckedAsync(id, version, input, ct);
        return NoContent();
    }
}
