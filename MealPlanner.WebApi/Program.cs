using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using MealPlanner.Infrastructure.Persistence;
using MealPlanner.Infrastructure.Planning;
using MealPlanner.Infrastructure.Recipes;
using MealPlanner.WebApi.Hosting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var connection = config.GetConnectionString("MealPlanner") ?? throw new InvalidOperationException("Set ConnectionStrings:MealPlanner.");
var admin = config["Authentication:AdminToken"];
var reader = config["Authentication:ReadToken"];
if (string.IsNullOrWhiteSpace(admin) || admin.Length < 32 || (reader is not null && (reader.Length < 32 || reader == admin)))
    throw new InvalidOperationException("Configure a unique admin token of at least 32 characters and optionally a distinct read token.");

builder.Services.AddDbContext<PlannerDbContext>(o => o.UseNpgsql(connection));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<LocalKitchenAgent>();
builder.Services.AddSingleton<WeekDiagnostics>();
builder.Services.AddScoped<WeekActivity>();
builder.Services.AddScoped<WeekKitchen>();
builder.Services.AddScoped<WeekPlanning>();
builder.Services.AddSingleton<WeekJobRunner>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<WeekJobRunner>());
builder.Services.AddSingleton<DiagnosticWeekRunner>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DiagnosticWeekRunner>());
builder.Services.AddScoped<RecipeService>();
builder.Services.AddScoped<ExampleWeekImporter>();
builder.Services.AddScoped<RecipeImageService>();
builder.Services.AddHttpClient<CommonsPhotoSearch>(client => {
    client.Timeout = TimeSpan.FromSeconds(20);
    client.MaxResponseContentBufferSize = RecipeImageService.MaxBytes;
    client.DefaultRequestHeaders.UserAgent.ParseAdd("MealPlanner (+https://github.com/shareonline/MealPlanner)");
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, AutomaticDecompression = System.Net.DecompressionMethods.All });
builder.Services.AddSingleton<RecipePhotoDrafts>();
builder.Services.AddScoped<IllustratedRecipeService>();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton(sp => new PhotoRecipeCache(
    Environment.GetEnvironmentVariable("STATE_DIRECTORY") is {Length: > 0} state ? Path.Combine(state, "foodhero-cache") : null,
    sp.GetRequiredService<ILogger<PhotoRecipeCache>>()));
builder.Services.AddHttpClient<PhotoRecipeCatalog>(client => {
    client.Timeout = TimeSpan.FromSeconds(12);
    client.MaxResponseContentBufferSize = RecipeImageService.MaxBytes;
    client.DefaultRequestHeaders.UserAgent.ParseAdd("MealPlanner (+https://github.com/shareonline/MealPlanner)");
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, AutomaticDecompression = System.Net.DecompressionMethods.All });
builder.Services.AddScoped<PlanService>();
builder.Services.AddScoped<SettingsService>();
builder.Services.AddDataProtection().SetApplicationName("MealPlanner");
builder.Services.AddScoped<KitchenConfiguration>();
builder.Services.AddHttpClient("ConfiguredKitchen", client => client.Timeout = TimeSpan.FromMinutes(3))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<GenerationService>();
builder.Services.AddScoped<ShoppingService>();
var ai = new AiOptions(config["OpenAI:ApiKey"], config["OpenAI:TextModel"], config["OpenAI:ImageModel"],
    config["Anthropic:ApiKey"], config["Anthropic:TextModel"]);
builder.Services.AddHttpClient("Anthropic", client =>
{
    client.BaseAddress = new Uri("https://api.anthropic.com/v1/");
    client.Timeout = TimeSpan.FromMinutes(3);
    client.DefaultRequestHeaders.Add("anthropic-version", "2023-06-01");
    if (!string.IsNullOrWhiteSpace(ai.ClaudeKey)) client.DefaultRequestHeaders.Add("x-api-key", ai.ClaudeKey);
});
builder.Services.AddSingleton(ai);
builder.Services.AddHttpClient("OpenAI", client =>
{
    client.BaseAddress = new Uri("https://api.openai.com/v1/");
    client.Timeout = TimeSpan.FromMinutes(3);
    if (!string.IsNullOrWhiteSpace(ai.Key)) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ai.Key);
});
builder.Services.AddScoped(sp =>
{
    var clients = sp.GetRequiredService<IHttpClientFactory>();
    return new AiKitchen(clients.CreateClient("OpenAI"), ai, clients.CreateClient("Anthropic"),
        sp.GetRequiredService<KitchenConfiguration>().TextClientAsync);
});
builder.Services.AddHostedService<WeeklyPlanner>();
builder.Services.AddAuthentication("Bearer").AddScheme<TokenOptions, HouseholdAuthentication>("Bearer", o =>
{
    o.Admin = admin;
    o.Reader = reader;
});
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireRole("Reader", "Planner", "Editor", "Admin").Build())
    .AddPolicy("Manage", p => p.RequireRole("Admin"))
    .AddPolicy("Plan", p => p.RequireRole("Admin", "Planner", "Editor"))
    .AddPolicy("Worker", p => p.RequireRole("Admin", "Worker"))
    .AddPolicy("Edit", p => p.RequireRole("Admin", "Editor"));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddControllers().AddJsonOptions(o =>
{
    o.JsonSerializerOptions.RespectNullableAnnotations = true;
    o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
});
builder.Services.AddOpenApi("v1", o => o.AddDocumentTransformer((doc, _, _) =>
{
    doc.Info.Title = "MealPlanner household API";
    doc.Info.Version = "v1";
    doc.Components ??= new();
    doc.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
    doc.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer" };
    doc.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", doc)] = [] }];
    return Task.CompletedTask;
}));

var app = builder.Build();
if (config.GetValue("Database:ApplyMigrationsOnStartup", true))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<PlannerDbContext>().Database.MigrateAsync();
}
if (args.Contains("--import-example", StringComparer.Ordinal))
{
    await using var scope = app.Services.CreateAsyncScope();
    var id = await scope.ServiceProvider.GetRequiredService<ExampleWeekImporter>().ImportAsync(CancellationToken.None);
    Console.WriteLine($"December 2026 meal plan: {id}");
    return;
}
app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment())
    app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "MealPlanner v1"));
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
var specification = app.MapOpenApi();
if (app.Environment.IsDevelopment()) specification.AllowAnonymous();
else specification.RequireAuthorization();
await app.RunAsync();

public partial class Program { }
