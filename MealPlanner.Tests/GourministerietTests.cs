using System.Net;
using MealPlanner.Application;
using MealPlanner.Infrastructure.Persistence;
using MealPlanner.Infrastructure.Recipes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MealPlanner.Tests;

public sealed class GourministerietTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DiscoverAndReadHtmlRecipeWithoutWordPressApi(bool recipeCard)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = api.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        await db.Settings.ExecuteUpdateAsync(s => s.SetProperty(x => x.RecipeSources, new[] { "gourministeriet.dk" }), ct);
        const string slug = "sproede-rispapirs-dumplings-med-hakket-kylling";
        const string url = "https://gourministeriet.dk/" + slug + "/";
        var key = "web_gourministeriet.dk~" + slug + "~";
        var html = $"""
            <meta property="og:image" content="/dumplings.webp"><main><h1>Dumplings</h1>
              <section class="{(recipeCard ? "wprm-recipe" : "")}">
                <h2 class="wprm-recipe-name">Dumplings</h2><h3>Ingredienser</h3>
                <ul><li class="{(recipeCard ? "wprm-recipe-ingredient" : "")}"><span>200 g</span><span>kylling</span></li></ul>
                <h3>Fremgangsmåde</h3><ol><li><span class="{(recipeCard ? "wprm-recipe-instruction-text" : "")}">Fyld rispapiret.</span></li></ol>
                <h3>Kommentarer</h3><ul><li>En kommentar</li></ul></section></main>
            """;
        api.Sources.Intercept = uri => {
            Assert.Equal("gourministeriet.dk", uri.Host);
            Assert.DoesNotContain("/wp-json/", uri.AbsolutePath);
            if (uri.AbsolutePath.StartsWith("/kategori/")) return new(HttpStatusCode.OK) {
                Content = new StringContent($"<main><h3><a href='/{slug}/'>Dumplings</a></h3></main>") };
            if (uri.AbsoluteUri == url) return new(HttpStatusCode.OK) { Content = new StringContent(html) };
            Assert.Equal("/dumplings.webp", uri.AbsolutePath);
            return null;
        };
        var catalog = scope.ServiceProvider.GetRequiredService<PhotoRecipeCatalog>();
        await foreach (var keys in catalog.AvailableSourcesAsync(ct)) Assert.Equal(new[] {key}, keys);
        var reference = await catalog.ReadReferenceAsync(url, ct);
        Assert.Equal(new[] {"200 g kylling"}, reference.Ingredients);
        Assert.Equal("Fyld rispapiret.", reference.Method);
        Assert.NotEmpty((await catalog.ReadAsync(key, ct))!.Full);
        api.Sources.Intercept = _ => new(HttpStatusCode.Forbidden);
        var refused = await Assert.ThrowsAsync<PlannerException>(() => catalog.ReadReferenceAsync(url, ct));
        Assert.Equal(422, refused.Status);
        Assert.Contains("403", refused.Message);
    }
}
