using MealPlanner.Application;
using MealPlanner.WebApi.Hosting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MealPlanner.WebApi.Controllers;

[ApiController, Authorize(Policy = "Worker"), Route("api/local-agent")]
public sealed class LocalAgentController(LocalKitchenAgent agent) : ControllerBase
{
    [HttpGet("identity")]
    public IActionResult Identity() => Ok(new { worker = User.IsInRole("Worker") });

    [HttpPost("claim")]
    public ActionResult<AgentJob> Claim() => agent.Claim() is { } job ? Ok(job) : NoContent();

    [HttpPost("{id:guid}/complete")]
    public IActionResult Complete(Guid id, WeekRecipes menu)
    {
        agent.Complete(id, menu);
        return NoContent();
    }

    [HttpPost("{id:guid}/fail")]
    public IActionResult Fail(Guid id)
    {
        agent.Complete(id, null);
        return NoContent();
    }
}
