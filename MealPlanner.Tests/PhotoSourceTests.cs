using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using MealPlanner.Infrastructure.Recipes;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MealPlanner.Tests;

public sealed class PhotoCacheTests
{
    [Fact]
    public async Task RedirectRetryAndDiskCacheSurviveAnOfflineRestart()
    {
        var ct = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("mealplanner-photo-");
        try
        {
            var requests = 0;
            using var handler = new PhotoCatalogueFixture { Intercept = uri => {
                if (requests++ == 0) return new(HttpStatusCode.ServiceUnavailable);
                if (uri.Host == "foodhero.org" && uri.AbsolutePath.StartsWith("/recipes/"))
                    return new(HttpStatusCode.MovedPermanently) { Headers = { Location = new Uri("https://www.foodhero.org" + uri.AbsolutePath) } };
                return null;
            }};
            using var http = new HttpClient(handler) { BaseAddress = new Uri("https://foodhero.org") };
            using var memory = new MemoryCache(new MemoryCacheOptions());
            using (var shelf = new PhotoRecipeCache(folder.FullName, NullLogger<PhotoRecipeCache>.Instance))
            {
                var source = await new FoodHeroCatalog(http, memory, null!, shelf, NullLogger<FoodHeroCatalog>.Instance).ReadAsync("chicken-stew-3", ct);
                Assert.NotNull(source);
                Assert.Equal(4, requests);
            }
            handler.Intercept = _ => throw new InvalidOperationException("Offline");
            using var restarted = new PhotoRecipeCache(folder.FullName, NullLogger<PhotoRecipeCache>.Instance);
            Assert.Contains("chicken-stew-3", restarted.Slugs());
            var cached = await new FoodHeroCatalog(http, memory, null!, restarted, NullLogger<FoodHeroCatalog>.Instance).ReadAsync("chicken-stew-3", ct);
            Assert.Equal("WEBP", System.Text.Encoding.ASCII.GetString(cached!.Full, 8, 4));
        }
        finally { folder.Delete(true); }
    }
}

public sealed class PhotoOutageTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task SourceOutageKeepsPublishedWeekAndDoesNotDispatchAnAiJob()
    {
        var ct = TestContext.Current.CancellationToken;
        const string week = "/api/weeks/2036-03-01";
        var initial = await api.Admin.PostAsync(week + "/generate", null, ct);
        var meals = (await initial.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct))!["meals"]!.AsArray();
        var expected = meals.Select(m => new { date=m!["date"], type=m["mealType"], id=m["recipe"]!["id"],
            revision=m["recipe"]!["revision"], servings=m["servings"], leftoverFrom=m["leftoverFrom"] });
        api.Agent.Claim(true, true);
        api.Sources.Intercept = _ => new(HttpStatusCode.ServiceUnavailable);
        var refused = await api.Admin.PostAsJsonAsync(week + "/edit", new {action="week", source="local", expected}, ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Equal("photo_source", (string?)(await refused.Content.ReadFromJsonAsync<JsonObject>(ct))!["target"]);
        Assert.Null(api.Agent.Claim(true, true));
        var actual = await api.Reader.GetFromJsonAsync<JsonArray>("/api/mealplans/upcoming?from=2036-03-01&days=7", ct);
        Assert.True(JsonNode.DeepEquals(meals, actual));
    }
}
