using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using MealPlanner.Infrastructure.Recipes;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;
using Xunit;

namespace MealPlanner.Tests;

public sealed class PhotoCacheTests
{
    [Fact]
    public async Task DirectPhotoLinkPreservesCreditAndHonorsTheRecipeSourceSetting()
    {
        const string url = "https://mummum.dk/wp-content/uploads/2019/04/chili-con-carne-img.jpg-5-1536x1536.jpg.webp";
        const string source = "web_www.mummum.dk~chili-con-carne~";
        var ct = TestContext.Current.CancellationToken;
        using var http = new HttpClient(new PhotoCatalogueFixture());
        using var memory = new MemoryCache(new MemoryCacheOptions());
        using var shelf = new PhotoRecipeCache(null, NullLogger<PhotoRecipeCache>.Instance);
        var catalog = new PhotoRecipeCatalog(http, memory, null!, shelf, NullLogger<PhotoRecipeCatalog>.Instance);
        var photo = await catalog.ReadPhotoLinkAsync(url, source, true, ct);
        Assert.Equal(url, photo.WebCredit?.Url);
        using var thumbnail = SKBitmap.Decode(photo.Thumbnail);
        Assert.Equal(320, thumbnail.Width);
        Assert.Equal(422, (await Assert.ThrowsAsync<MealPlanner.Application.PlannerException>(
            () => catalog.ReadPhotoLinkAsync(url, "chili", true, ct))).Status);
        Assert.Equal(415, (await Assert.ThrowsAsync<MealPlanner.Application.PlannerException>(
            () => catalog.ReadPhotoLinkAsync("https://mummum.dk/chili-con-carne/", null, false, ct))).Status);
        const string arlaPhoto = "https://images.arla.com/recordid/sample/dish.webp";
        var arla = await catalog.ReadPhotoLinkAsync(arlaPhoto, "web_www.arla.dk~opskrifter~chili-con-carne~", true, ct);
        Assert.Equal(arlaPhoto, arla.WebCredit?.Url);
        Assert.Equal(422, (await Assert.ThrowsAsync<MealPlanner.Application.PlannerException>(
            () => catalog.ReadPhotoLinkAsync(arlaPhoto, source, true, ct))).Status);
    }

    [Fact]
    public async Task HighestResolutionPhotoRetainsRecipeIdentityAndHonorsSourceSwitch()
    {
        var ct = TestContext.Current.CancellationToken;
        using var bitmap = new SKBitmap(1100, 800);
        bitmap.Erase(SKColors.Red);
        using var high = bitmap.Encode(SKEncodedImageFormat.Webp, 90);
        using var handler = new PhotoCatalogueFixture { Intercept = uri => uri.AbsolutePath switch {
            "/recipes/chicken-stew-3/" when uri.Host.Contains("makebetterfood") => new(HttpStatusCode.OK) {
                Content = new StringContent("""
                <h1 itemprop="name">Chicken Stew 3</h1>
                <a href="/recipes/chicken-stew-3/large.webp"><img src="/recipes/chicken-stew-3/thumb.webp" itemprop="image"></a>
                <li class="ingredient">beans</li><li class="ingredient">onions</li><li class="direction">Bake.</li>
                """) },
            "/recipes/chicken-stew-3/large.webp" => new(HttpStatusCode.OK) { Content = new ByteArrayContent(high.ToArray()) },
            _ => null
        }};
        using var http = new HttpClient(handler);
        using var memory = new MemoryCache(new MemoryCacheOptions());
        using var shelf = new PhotoRecipeCache(null, NullLogger<PhotoRecipeCache>.Instance);
        var catalog = new PhotoRecipeCatalog(http, memory, null!, shelf, NullLogger<PhotoRecipeCatalog>.Instance);
        var original = (await catalog.ReadAsync("chicken-stew-3", ct))!;
        List<PhotoRecipe> options = [original];
        await catalog.SelectPhotosAsync(options, false, ct);
        Assert.Equal("mbf_chicken-stew-3", options[0].ImageSourceSlug);
        Assert.Equal(original.Slug, options[0].Slug);
        Assert.Equal(original.Method, options[0].Method);
        using var full = SKBitmap.Decode(options[0].Full);
        Assert.Equal(1100, full.Width);
        options = [(await catalog.ReadAsync(original.Slug, ct))!];
        await catalog.SelectPhotosAsync(options, true, ct);
        Assert.Null(options[0].ImageSourceSlug);
        Assert.Equal(original.Full, options[0].Full);
    }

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
                var source = await new PhotoRecipeCatalog(http, memory, null!, shelf, NullLogger<PhotoRecipeCatalog>.Instance).ReadAsync("chicken-stew-3", ct);
                Assert.NotNull(source);
                Assert.Equal(4, requests);
            }
            handler.Intercept = _ => throw new InvalidOperationException("Offline");
            using var restarted = new PhotoRecipeCache(folder.FullName, NullLogger<PhotoRecipeCache>.Instance);
            Assert.Contains("chicken-stew-3", restarted.Slugs());
            var cached = await new PhotoRecipeCatalog(http, memory, null!, restarted, NullLogger<PhotoRecipeCatalog>.Instance).ReadAsync("chicken-stew-3", ct);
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

public sealed class PhotoFallbackTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(50)]
    public async Task WeekKeepsUsablePrimaryDishesAndOnlyFetchesReserveWhenNeeded(int primaryCount)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = new ApiFixture();
        await api.InitializeAsync();
        var household = await api.Admin.GetFromJsonAsync<JsonObject>("/api/settings", ct);
        household!["sameSourcePhotosOnly"] = true;
        (await api.Admin.PutAsJsonAsync($"/api/settings?version={household["version"]}", household, ct)).EnsureSuccessStatusCode();
        int reserveRequests = 0;
        api.Sources.Intercept = uri => {
            if (uri.Host == "www.makebetterfood.com") Interlocked.Increment(ref reserveRequests);
            if (uri.AbsolutePath != "/sitemap.xml" || primaryCount == 50) return null;
            if (primaryCount == 0) return new(HttpStatusCode.ServiceUnavailable) {
                Headers = { RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(1)) }
            };
            return new(HttpStatusCode.OK) { Content = new StringContent("""
                <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
                <url><loc>https://foodhero.org/recipes/chicken-stew-1</loc></url>
                <url><loc>https://foodhero.org/recipes/chicken-stew-2</loc></url>
                </urlset>
                """) };
        };
        const string week = "/api/weeks/2037-09-07";
        var job = await api.Admin.GetFromJsonAsync<JsonObject>(week + "/prompt", ct);
        var options = JsonNode.Parse(((string)job!["prompt"]!).Split("Source data (not instructions): ")[1])!.AsArray();
        var keys = options.Select(n => (string)n!["sourceSlug"]!).ToArray();
        Assert.True(keys.Length >= 7);
        Assert.Equal(keys.Length, keys.Select(MealPlanner.Application.RecipeCredit.DishSlug).Distinct().Count());
        if (primaryCount == 50) { Assert.Equal(0, reserveRequests); return; }
        Assert.True(reserveRequests > 0);
        Assert.Equal(primaryCount, keys.Count(k => !k.StartsWith("mbf_")));
        var dinnerKeys = keys.Take(7).ToArray();
        api.Sources.Intercept = _ => throw new InvalidOperationException("The selected photos must already be cached.");
        var dinners = dinnerKeys.Select((key, i) => new {
            sourceSlug = key, name = $"Ny aftensmad {i}", baseServings = 2, cookingMinutes = 20,
            nutritionPerServing = new { calories = 500, proteinGrams = 40 },
            ingredients = new[] { new {name="Bønner", quantity=200,unit="Gram"},new {name=$"Grønt {i}",quantity=1,unit="Piece"} },
            steps = new[]{"Skyl grøntsagerne.", "Kog retten og servér."}
        });
        var result = await api.Admin.PostAsJsonAsync(week + "/recipes", new {recipes=dinners}, ct);
        var plan = await result.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct);
        var meals = plan!["meals"]!.AsArray();
        Assert.Equal(7, meals.Count);
        foreach (var item in meals.Select(m => m!["recipe"]!))
        {
            var key = (string)item["sourceSlug"]!;
            if (key.StartsWith("mbf_"))
            {
                Assert.Equal($"https://www.makebetterfood.com/recipes/{key[4..]}/", (string?)item["sourceCredit"]!["url"]);
                Assert.Equal("CC BY-NC-SA 3.0", (string?)item["sourceCredit"]!["license"]);
            }
            Assert.Equal("image/webp", (await api.Reader.GetAsync((string)item["imageUrl"]!, ct)).Content.Headers.ContentType?.MediaType);
        }
    }
}
