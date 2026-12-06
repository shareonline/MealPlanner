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
    [MaxLength(200)] string ImageModel = "", bool? ScheduledAi = null);

public sealed record PlanningAi(string? Source, string? Target, bool CanSelectRecipes);

public sealed class KitchenConfiguration(PlannerDbContext db, IDataProtectionProvider protection,
    IHttpClientFactory clients, LocalKitchenAgent worker, AiOptions defaults, IConfiguration config)
{
    private readonly IDataProtector keys = protection.CreateProtector("MealPlanner.KitchenConnection.v1");
    private string ServerTarget => worker.ContainerOnline ? "codex" :
        !string.IsNullOrWhiteSpace(defaults.ClaudeKey) && !string.IsNullOrWhiteSpace(defaults.ClaudeModel) ? "anthropic" :
        !string.IsNullOrWhiteSpace(defaults.Key) && !string.IsNullOrWhiteSpace(defaults.TextModel) ? "openai" :
        worker.ContainerConfigured ? "codex" : "none";

    private PlanningAi ForPlanning(string provider)
    {
        var target = provider == "environment" ? ServerTarget : provider;
        if (target == "codex" && worker.ContainerOnline)
            return new("provider", target, worker.ContainerSupportsJson);
        if (target is "openai" or "anthropic" or "local") return new("provider", target, true);
        return worker.Online ? new("local", "worker", worker.ExternalSupportsJson) : new(null, null, false);
    }

    public async Task<PlanningAi> PlanningAiAsync(CancellationToken ct) =>
        ForPlanning(await db.KitchenConnections.Select(c => c.Provider).SingleAsync(ct));

    public async Task<string> SavedTargetAsync(CancellationToken ct)
    {
        var provider = await db.KitchenConnections.Select(c => c.Provider).SingleAsync(ct);
        return provider == "environment" ? ServerTarget : provider;
    }

    public async Task<object> StatusAsync(CancellationToken ct)
    {
        var row = await db.KitchenConnections.AsNoTracking().SingleAsync(ct);
        return new { row.Provider, row.Model, row.ImageModel, row.Endpoint, row.Version, hasKey = row.ProtectedKey is not null,
            scheduledAi = row.ScheduledAi ?? config.GetValue<bool>("OpenAI:UseForScheduledPlans"),
            workerOnline = worker.Online, containerOnline = worker.ContainerOnline, containerBusy = worker.ContainerBusy, serverTarget = ServerTarget,
            environmentConfigured = ServerTarget != "none", planningAi = ForPlanning(row.Provider) };
    }

    public async Task<object> SaveAsync(ConnectionInput input, CancellationToken ct)
    {
        var row = await db.KitchenConnections.SingleAsync(ct);
        if (row.Version != input.Version) throw PlannerException.Conflict("Indstillingerne er ændret. Åbn dem igen.");
        if (input.Provider is not ("environment" or "openai" or "anthropic" or "local"))
            throw PlannerException.Invalid("Vælg en AI-udbyder.");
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
        return await StatusAsync(ct);
    }

    public async Task<AiKitchen?> TextClientAsync(CancellationToken ct)
    {
        var row = await db.KitchenConnections.AsNoTracking().SingleAsync(ct);
        if (row.Provider == "environment")
        {
            var target = ServerTarget;
            if ((target == "none" || (target == "codex" && !worker.ContainerSupportsJson)) && worker.ExternalSupportsJson)
                return new(clients.CreateClient("ConfiguredKitchen"), new(null, null, null), containerText: worker.GenerateWorkerJsonAsync, agentName: "Local agent");
            return target == "codex" ? new(clients.CreateClient("ConfiguredKitchen"), new(null, null, null),
                containerText: worker.GenerateJsonAsync) : null;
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

