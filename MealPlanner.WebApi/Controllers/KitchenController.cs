using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using MealPlanner.Application;
using MealPlanner.Domain;
using MealPlanner.Infrastructure.Persistence;
using MealPlanner.Infrastructure.Planning;
using MealPlanner.WebApi.Hosting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.WebApi.Controllers;

[ApiController, Route("api/kitchen"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class KitchenController(KitchenConfiguration configuration, PlannerDbContext db, WeekDiagnostics journal, WeekActivity trace) : ControllerBase
{
    private static readonly string ApiVersion = ReadRelease();
    private static string ReadRelease()
    {
        using var stream = typeof(KitchenController).Assembly.GetManifestResourceStream("MealPlanner.Release.json")!;
        using var manifest = System.Text.Json.JsonDocument.Parse(stream);
        return manifest.RootElement.GetProperty("version").GetString()!;
    }

    [HttpGet("diagnostics"), Authorize(Policy = "Manage")]
    public object Diagnostics([FromServices] WeekDiagnostics reports, [FromServices] LocalKitchenAgent agent,
        [FromServices] TimeProvider clock) => new { apiVersion = ApiVersion, now = clock.GetUtcNow(),
        started = reports.Started, agent = agent.DiagnosticStatus(), runs = reports.Snapshot() };

    [HttpPost("diagnostics/week"), Authorize(Policy = "Manage")]
    public IActionResult DiagnosticWeek([FromQuery, Microsoft.AspNetCore.Mvc.ModelBinding.BindRequired] DateOnly start,
        [FromServices] DiagnosticWeekRunner runner, bool withPhotos = true, string? language = null) =>
        Accepted(new { id = runner.Start(start, withPhotos, language) });

    [HttpGet("permissions")]
    public object Permissions() => new { plan = User.IsInRole("Admin") || User.IsInRole("Planner") || User.IsInRole("Editor"),
        edit = User.IsInRole("Admin") || User.IsInRole("Editor"), admin = User.IsInRole("Admin") };

    [HttpGet("connection"), Authorize(Policy = "Manage")]
    public Task<object> Connection(CancellationToken ct) => configuration.StatusAsync(ct);

    [HttpGet("planning-ai"), Authorize(Policy = "Plan")]
    public Task<PlanningAi> PlanningAi(CancellationToken ct) => configuration.PlanningAiAsync(ct);

    [HttpPut("connection"), Authorize(Policy = "Manage")]
    public Task<object> Configure(ConnectionInput input, CancellationToken ct) => configuration.SaveAsync(input, ct);

    [HttpPost("connection/test"), Authorize(Policy = "Manage")]
    public async Task<IActionResult> Test([FromServices] AiKitchen ai, [FromServices] LocalKitchenAgent agent,
        [FromServices] SettingsService settings, [FromQuery] string? language, CancellationToken ct)
    {
        var target = (await configuration.PlanningAiAsync(ct)).Target;
        if (target is "codex" or "worker")
        {
            try { return Ok(new { ok = true, target, recipe = await TestWorker(agent, settings, language, target == "codex", ct) }); }
            catch (PlannerException ex)
            {
                var failure = ex.Target is "worker_update" || ex.Target?.StartsWith("cli_", StringComparison.Ordinal) == true ? ex.Target : target;
                return Problem(statusCode: ex.Status, title: ex.Message, extensions: new Dictionary<string, object?> { ["target"] = failure });
            }
        }
        if (target is null)
            throw new PlannerException(503, "Kør mealplanner codex setup i containeren, eller gem en AI-udbyder her.");
        await ai.VerifyAsync(ct);
        return Ok(new { ok = true, target });
    }

    [HttpPost("connection/test-codex"), Authorize(Policy = "Manage")]
    public Task<RecipeInput> TestContainerCodex([FromServices] LocalKitchenAgent agent,
        [FromServices] SettingsService settings, [FromQuery] string? language, CancellationToken ct) =>
        TestWorker(agent, settings, language, true, ct);

    private async Task<RecipeInput> TestWorker(LocalKitchenAgent agent, SettingsService settings, string? language, bool containerOnly, CancellationToken ct)
    {
        var household = await settings.ReadAsync(ct);
        trace.Id = journal.Begin(settings.Today(household), "probe", containerOnly ? "container" : "local", false);
        try
        {
            var prompt = DinnerPrompt.Build(settings.Today(household), household, language, days: 1);
            var result = await agent.TryGenerateAsync(prompt, ct, days: 1, containerCodexOnly: containerOnly, waitForWorker: true, activity: trace,
                codex: await configuration.CodexAsync(ct))
                ?? throw new PlannerException(503, "Agenten er offline. Kontrollér forbindelsen.", "local_agent");
            trace.Step("validate");
            if (result.Recipes is not [RecipeInput recipe] || !TryValidateModel(recipe))
                throw new PlannerException(502, "Agenten returnerede en ufuldstændig opskrift.");
            trace.End();
            return recipe;
        }
        catch (Exception ex) { trace.End(ex); throw; }
    }

    [HttpGet("members"), Authorize(Policy = "Manage")]
    public async Task<IActionResult> Members(CancellationToken ct) =>
        Ok(await db.KitchenMembers.OrderBy(m => m.Name).Select(m => new { m.Id, m.Name, m.Role, hasToken = m.TokenHash != null }).ToListAsync(ct));

    [HttpPut("members/{id:guid}"), Authorize(Policy = "Manage")]
    public async Task<IActionResult> Grant(Guid id, MemberInput input, CancellationToken ct)
    {
        if (input.Role is not ("Reader" or "Planner" or "Editor" or "Worker")) throw PlannerException.Invalid("Vælg en gyldig rolle.");
        var member = await db.KitchenMembers.FindAsync([id], ct);
        if (member is null) { member = new KitchenMember { Id = id }; db.Add(member); }
        member.Name = input.Name.Trim();
        member.Role = input.Role;
        await db.SaveChangesAsync(ct);
        return Ok(new { member.Id, member.Role });
    }

    [HttpPost("members/{id:guid}/token"), Authorize(Policy = "Manage")]
    public async Task<object> Issue(Guid id, CancellationToken ct)
    {
        var member = await db.KitchenMembers.FindAsync([id], ct) ?? throw PlannerException.Missing("Bruger");
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        member.TokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        await db.SaveChangesAsync(ct);
        return new { token };
    }

    [HttpPost("workers"), Authorize(Policy = "Manage")]
    public async Task<object> PairWorker([FromBody] WorkerInput input, CancellationToken ct)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var member = new KitchenMember { Id = Guid.NewGuid(), Name = input.Name.Trim(), Role = "Worker",
            TokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))) };
        db.Add(member);
        await db.SaveChangesAsync(ct);
        return new { member.Id, token };
    }

    [HttpDelete("members/{id:guid}"), Authorize(Policy = "Manage")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken ct)
    {
        await db.KitchenMembers.Where(m => m.Id == id).ExecuteDeleteAsync(ct);
        return Ok(new { id });
    }
}
public sealed record MemberInput([Required, MaxLength(120)] string Name, string Role);
public sealed record WorkerInput([Required, MaxLength(120)] string Name);

