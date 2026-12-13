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
    public ActionResult<AgentJob> Claim([FromQuery] bool containerCodex = false, [FromQuery] bool jsonResults = false,
        [FromQuery] string? release = null, [FromQuery] Guid? claimId = null)
    {
        var address = HttpContext.Connection.RemoteIpAddress;
        var inContainer = containerCodex && address is not null && System.Net.IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);
        return agent.Claim(inContainer, jsonResults, release, claimId) is { } job ? Ok(job) : NoContent();
    }

    [HttpPost("{id:guid}/heartbeat")]
    public IActionResult Heartbeat(Guid id)
    {
        agent.Heartbeat(id);
        return NoContent();
    }

    [HttpPost("{id:guid}/json")]
    public IActionResult CompleteJson(Guid id, [FromBody] System.Text.Json.JsonElement result)
    {
        agent.CompleteJson(id, result);
        return NoContent();
    }

    [HttpPost("{id:guid}/complete")]
    public IActionResult Complete(Guid id, WeekRecipes menu)
    {
        agent.Complete(id, menu);
        return NoContent();
    }

    [HttpPost("{id:guid}/fail")]
    public IActionResult Fail(Guid id, [FromQuery] bool timedOut = false, [FromQuery] string? reason = null)
    {
        agent.Fail(id, timedOut, reason);
        return NoContent();
    }
}
