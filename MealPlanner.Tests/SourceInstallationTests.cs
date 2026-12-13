using MealPlanner.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MealPlanner.Tests;

public sealed class SourceInstallationTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpgradePreservesUntouchedAndCustomizedInstallations(bool customized)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = api.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        await db.Database.MigrateAsync("20261207170450_OrderedRecipeSources", ct);
        string[] sources = customized ? ["arla.dk", "foodhero.org", "mummum.dk", "makebetterfood.com"] :
            ["mummum.dk", "foodhero.org", "makebetterfood.com"];
        string[] disabled = customized ? ["foodhero.org"] : [];
        var version = customized ? Guid.NewGuid() : Guid.Parse("38b33db3-55a4-4c3f-ad9c-074b520c1067");
        await db.Settings.ExecuteUpdateAsync(s => s.SetProperty(x => x.RecipeSources, sources)
            .SetProperty(x => x.DisabledRecipeSources, disabled).SetProperty(x => x.Version, version), ct);
        await db.Database.MigrateAsync(ct);
        var saved = await db.Settings.AsNoTracking().SingleAsync(ct);
        Assert.Equal(sources, saved.RecipeSources);
        Assert.Equal(disabled, saved.DisabledRecipeSources);
        Assert.Equal(version, saved.Version);
    }
}
