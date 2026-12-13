using System.ComponentModel.DataAnnotations;
using System.Net.Http.Headers;
using MealPlanner.Application;
using MealPlanner.Domain;
using MealPlanner.Infrastructure.Persistence;
using MealPlanner.Infrastructure.Planning;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.WebApi.Hosting;

public sealed record ConnectionInput(Guid Version, string Provider, [MaxLength(200)] string Model,
    [MaxLength(2000)] string Endpoint, [MaxLength(8192)] string? ApiKey = null, bool ClearKey = false,
    [MaxLength(200)] string ImageModel = "", bool? ScheduledAi = null, CodexOptions? Codex = null);

public sealed record CodexOptions(string? Model = null, string? Effort = null)
{
    public static CodexOptions? From(KitchenConnection row) =>
        row.CodexModel == null && row.CodexEffort == null ? null : new(row.CodexModel, row.CodexEffort);
}

public sealed record PlanningAi(string? Source, string? Target, bool CanSelectRecipes);

public sealed class KitchenConfiguration(PlannerDbContext db, IDataProtectionProvider protection,
    IHttpClientFactory clients, LocalKitchenAgent worker, AiOptions defaults, IConfiguration config)
{
    private readonly IDataProtector keys = protection.CreateProtector("MealPlanner.KitchenConnection.v1");
    // Explicit container settings must not silently switch to a metered API if the worker disconnects.
    private string ServerTarget(KitchenConnection row) => worker.ContainerOnline || CodexOptions.From(row) != null ? "codex" :
        !string.IsNullOrWhiteSpace(defaults.ClaudeKey) && !string.IsNullOrWhiteSpace(defaults.ClaudeModel) ? "anthropic" :
        !string.IsNullOrWhiteSpace(defaults.Key) && !string.IsNullOrWhiteSpace(defaults.TextModel) ? "openai" :
        worker.ContainerConfigured ? "codex" : "none";

    private PlanningAi ForPlanning(KitchenConnection row)
    {
        var target = row.Provider == "environment" ? ServerTarget(row) : row.Provider;
        if (target == "codex" && worker.ContainerOnline)
            return new("provider", target, worker.ContainerSupportsJson);
        if (target == "codex" && CodexOptions.From(row) != null) return new(null, null, false);
        if (target is "openai" or "anthropic" or "local") return new("provider", target, true);
        return worker.Online ? new("local", "worker", worker.ExternalSupportsJson) : new(null, null, false);
    }

    private Task<KitchenConnection>? snapshot;
    private Task<KitchenConnection> ReadAsync(CancellationToken ct) =>
        snapshot ??= db.KitchenConnections.AsNoTracking().SingleAsync(ct);

    public async Task<CodexOptions?> CodexAsync(CancellationToken ct) => CodexOptions.From(await ReadAsync(ct));

    public async Task<PlanningAi> PlanningAiAsync(CancellationToken ct) => ForPlanning(await ReadAsync(ct));

    public async Task<string> SavedTargetAsync(CancellationToken ct)
    {
        var row = await ReadAsync(ct);
        return row.Provider == "environment" ? ServerTarget(row) : row.Provider;
    }

    public async Task<object> StatusAsync(CancellationToken ct)
    {
        var row = await ReadAsync(ct);
        var target = ServerTarget(row);
        return new { row.Provider, row.Model, row.ImageModel, row.Endpoint, row.Version, hasKey = row.ProtectedKey is not null,
            codex = new CodexOptions(row.CodexModel, row.CodexEffort),
            scheduledAi = row.ScheduledAi ?? config.GetValue<bool>("OpenAI:UseForScheduledPlans"),
            workerOnline = worker.Online, containerOnline = worker.ContainerOnline, containerBusy = worker.ContainerBusy, serverTarget = target,
            environmentConfigured = target != "none", planningAi = ForPlanning(row) };
    }

    public async Task<object> SaveAsync(ConnectionInput input, CancellationToken ct)
    {
        var row = await db.KitchenConnections.SingleAsync(ct);
        if (row.Version != input.Version) throw PlannerException.Conflict("Indstillingerne er ændret. Åbn dem igen.");
        if (input.Provider is not ("environment" or "openai" or "anthropic" or "local"))
            throw PlannerException.Invalid("Vælg en AI-udbyder.");
        if (input.Codex is {} codex)
        {
            if (codex.Model is not (null or "gpt-6-luna" or "gpt-6.2-sol" or "gpt-6.3-astra") ||
                codex.Effort is not (null or "low" or "medium" or "high"))
                throw PlannerException.Invalid("Vælg en gyldig Codex-model og et gyldigt niveau.");
            row.CodexModel = codex.Model;
            row.CodexEffort = codex.Effort;
        }
        var endpoint = "";
        if (input.Provider == "local")
        {
            if (!Uri.TryCreate(input.Endpoint.Trim(), UriKind.Absolute, out var address) ||
                address.Scheme is not ("http" or "https") || address.UserInfo.Length + address.Query.Length + address.Fragment.Length != 0)
                throw PlannerException.Invalid("Angiv en HTTP- eller HTTPS-baseadresse, f.eks. http://ollama:11434/v1.");
            endpoint = address.AbsoluteUri.TrimEnd('/') + "/";
        }
        var keepKey = input.Provider == row.Provider && endpoint == row.Endpoint && !input.ClearKey;
        var secret = keepKey ? row.ProtectedKey : null;
        if (!string.IsNullOrWhiteSpace(input.ApiKey)) secret = keys.Protect(input.ApiKey.Trim());
        if (input.Provider is "openai" or "anthropic" && secret is null)
            throw PlannerException.Invalid("Indtast udbyderens API-nøgle.");
        if (input.Provider != "environment" && string.IsNullOrWhiteSpace(input.Model))
            throw PlannerException.Invalid("Indtast modellens navn.");
        row.Provider = input.Provider;
        row.Endpoint = endpoint;
        row.ImageModel = input.Provider is "openai" or "local" ? input.ImageModel.Trim() : "";
        row.ScheduledAi = input.ScheduledAi;
        row.Model = input.Provider == "environment" ? "" : input.Model.Trim();
        row.ProtectedKey = input.Provider == "environment" ? null : secret;
        row.Version = Guid.NewGuid();
        await db.SaveChangesAsync(ct);
        snapshot = null;
        return await StatusAsync(ct);
    }

    public async Task<AiKitchen?> TextClientAsync(CancellationToken ct)
    {
        var row = await ReadAsync(ct);
        if (row.Provider == "environment")
        {
            var target = ServerTarget(row);
            var codex = CodexOptions.From(row);
            if (codex == null && (target == "none" || (target == "codex" && !worker.ContainerSupportsJson)) && worker.ExternalSupportsJson)
                return new(clients.CreateClient("ConfiguredKitchen"), new(null, null, null), containerText: worker.GenerateWorkerJsonAsync, agentName: "Local agent");
            return target == "codex" ? new(clients.CreateClient("ConfiguredKitchen"), new(null, null, null),
                containerText: (prompt, token) => worker.GenerateJsonAsync(prompt, token, codex)) : null;
        }
        var client = clients.CreateClient("ConfiguredKitchen");
        var key = row.ProtectedKey is null ? null : keys.Unprotect(row.ProtectedKey);
        if (row.Provider == "anthropic")
        {
            client.BaseAddress = new Uri("https://api.anthropic.com/v1/");
            client.DefaultRequestHeaders.Add("anthropic-version", "2023-06-01");
            client.DefaultRequestHeaders.Add("x-api-key", key);
            return new(client, new(null, null, null, key, row.Model), client);
        }
        client.BaseAddress = new Uri(row.Provider == "local" ? row.Endpoint : "https://api.openai.com/v1/");
        if (key is not null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return new(client, new(key, row.Model, row.ImageModel, Local: row.Provider == "local"));
    }
}

