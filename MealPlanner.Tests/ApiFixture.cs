using System.Net.Http.Headers;
using System.Collections.Concurrent;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;
using MealPlanner.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace MealPlanner.Tests;

public sealed class ApiFixture : IAsyncLifetime
{
    private readonly string database = "mealplanner_test_" + Guid.NewGuid().ToString("N");
    private readonly string adminToken = Guid.NewGuid().ToString("N");
    private readonly string readToken = Guid.NewGuid().ToString("N");
    private string? server;
    private PostgreSqlContainer? container;
    private WebApplicationFactory<Program>? factory;
    public HttpClient Admin { get; private set; } = null!;
    public HttpClient Reader { get; private set; } = null!;
    public HttpClient Anonymous { get; private set; } = null!;
    internal PhotoCatalogueFixture Sources { get; } = new();
    internal AsyncServiceScope CreateScope() => factory!.Services.CreateAsyncScope();
    public MealPlanner.WebApi.Hosting.LocalKitchenAgent Agent => factory!.Services.GetRequiredService<MealPlanner.WebApi.Hosting.LocalKitchenAgent>();

    public async ValueTask InitializeAsync()
    {
        server = Environment.GetEnvironmentVariable("MEALPLANNER_TEST_POSTGRES");
        if (string.IsNullOrEmpty(server))
        {
            container = new PostgreSqlBuilder("postgres:18").Build();
            await container.StartAsync();
            server = container.GetConnectionString();
        }
        await AdminSqlAsync($"CREATE DATABASE {database}");
        var connection = new NpgsqlConnectionStringBuilder(server) { Database = database }.ToString();
        factory = new TestFactory(connection, adminToken, readToken, Sources);
        Admin = factory.CreateClient();
        Admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        Reader = factory.CreateClient();
        Reader.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", readToken);
        Anonymous = factory.CreateClient();
    }

    public async ValueTask DisposeAsync()
    {
        if (factory is not null) await factory.DisposeAsync();
        if (server is not null) await AdminSqlAsync($"DROP DATABASE IF EXISTS {database} WITH (FORCE)");
        if (container is not null) await container.DisposeAsync();
    }

    public async Task AssertMigrationAsync()
    {
        await using var scope = factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    public async Task RunScheduleAsync(CancellationToken ct)
    {
        await using var scope = factory!.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<MealPlanner.Infrastructure.Planning.GenerationService>().GenerateIfDueAsync(false, ct);
    }

    // The test host must never load the Windows user's persisted key ring.
    private sealed class TestKeys : IXmlRepository
    {
        private readonly ConcurrentBag<XElement> keys = [];
        public IReadOnlyCollection<XElement> GetAllElements() => keys.ToArray();
        public void StoreElement(XElement element, string friendlyName) => keys.Add(new XElement(element));
    }

    private sealed class FridayInCopenhagen : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 3, 23, 30, 0, TimeSpan.Zero);
    }

    private async Task AdminSqlAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(server);
        await conn.OpenAsync();
        await using var command = new NpgsqlCommand(sql, conn);
        await command.ExecuteNonQueryAsync();
    }

    private sealed class TestFactory(string connection, string admin, string reader, PhotoCatalogueFixture sources) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:MealPlanner", connection);
            builder.UseSetting("Authentication:AdminToken", admin);
            builder.UseSetting("Authentication:ReadToken", reader);
            builder.UseSetting("OpenAI:ApiKey", "");
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<TimeProvider>(new FridayInCopenhagen());
                services.AddHttpClient<MealPlanner.Infrastructure.Recipes.PhotoRecipeCatalog>().ConfigurePrimaryHttpMessageHandler(() => sources);
                services.AddHttpClient<MealPlanner.Infrastructure.Recipes.CommonsPhotoSearch>().ConfigurePrimaryHttpMessageHandler(() => sources);
                services.AddDataProtection().AddKeyManagementOptions(o => o.XmlRepository = new TestKeys());
            });
            builder.ConfigureLogging(logging => logging.ClearProviders().AddConsole().AddFilter("Microsoft", LogLevel.Critical));
            builder.UseSetting("Logging:LogLevel:Default", "Critical");
        }
    }
}
