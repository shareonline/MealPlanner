using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace MealPlanner.Tests;

public sealed class CommonsPhotoTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task ConnectedAgentFindsPitaWithoutAnImageModelAndSavesItsAttribution()
    {
        var ct = TestContext.Current.CancellationToken;
        const string page = "https://commons.wikimedia.org/wiki/File:Chicken_shawarma_pita.jpg";
        const string media = "https://thumb.wikimedia.org/wikipedia/commons/thumb/a/aa/Pita.jpg/2560px-Pita.webp";
        int searches = 0, downloads = 0;
        api.Sources.Intercept = uri => {
            if (uri.Host == "commons.wikimedia.org")
            {
                searches++;
                Assert.Contains("chicken shawarma pita", Uri.UnescapeDataString(uri.Query));
                object Candidate(int id, string title, string download) => new { pageid = id, title,
                    imageinfo = new[] { new { thumburl = download, descriptionurl = id == 14 ? page.Replace(".jpg","_alternate.jpg") : page, width = 4000, height = 3000, mime = "image/jpeg",
                        extmetadata = new { Artist = new { value = "<a>Photographer &amp; Co</a>" }, LicenseShortName = new { value = "CC BY-SA 4.0" },
                            LicenseUrl = new { value = "https://creativecommons.org/licenses/by-sa/4.0/" }, ImageDescription = new { value = title } } } } };
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { query = new { pages = new[] {
                    Candidate(12, "Chicken shawarma in pita bread", media), Candidate(13,"A chicken stew","https://example.org/stew.webp"),
                    Candidate(14, "Another chicken shawarma pita", media.Replace("2560px-Pita.webp","Alternate.webp")) } } },
                    options: new JsonSerializerOptions()) };
            }
            if (uri.AbsoluteUri == media) downloads++;
            return null;
        };
        var dish = new { name = "Pitabrød med kyllingeshawarma", baseServings = 4, nutritionPerServing = new { calories = 500 },
            ingredients = new[] { new { name = "Kylling", quantity = 450, unit = "Gram" } }, steps = new[] { "Fyld pitabrødene." } };
        var saved = await api.Admin.PostAsJsonAsync("/api/recipes", dish, ct);
        var recipe = (await saved.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct))!["recipe"]!;
        var path = "/api/recipes/" + recipe["id"];
        var request = new { version = recipe["version"], draft = dish };
        api.Agent.Claim(false, true);
        var pending = api.Admin.PostAsJsonAsync(path + "/image/suggest", request, ct);
        async Task Reply(string expected, object reply)
        {
            for (var i = 0; i < 160; i++)
            {
                if (api.Agent.Claim(false, true) is { } job) {
                    Assert.Contains(expected, job.Prompt);
                    Assert.DoesNotContain("example.org", job.Prompt);
                    api.Agent.CompleteJson(job.Id, JsonSerializer.SerializeToElement(reply));
                    return;
                }
                if (pending.IsCompleted) throw new InvalidOperationException(await (await pending).Content.ReadAsStringAsync(ct));
                await Task.Delay(50, ct);
            }
            throw new TimeoutException("Agent did not receive search task.");
        }
        await Reply("same prepared dish", new {sourceSlug = (string?)null});
        await Reply("same prepared dish", new {sourceSlug = (string?)null});
        await Reply("search queries", new {queries = new[]{"chicken shawarma pita"}});
        await Reply("Chicken shawarma in pita bread", new {ids = new[]{13,12}});
        var preview = await (await pending).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct);
        Assert.Equal(1, searches);
        Assert.Equal(1, downloads);
        Assert.Equal(page, (string?)preview!["credit"]!["url"]);
        Assert.Contains("Photographer & Co", (string?)preview["credit"]!["name"]);
        pending = api.Admin.PostAsJsonAsync(path + "/image/suggest", new {request.version, draft=dish, excludedPhotoKeys=preview["photoKeys"]}, ct);
        await Reply("same prepared dish", new {sourceSlug = (string?)null});
        await Reply("same prepared dish", new {sourceSlug = (string?)null});
        await Reply("search queries", new {queries = new[]{"chicken shawarma pita"}});
        await Reply("Another chicken shawarma pita", new {ids = new[]{12,14}});
        var other = (await (await pending).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct))!;
        Assert.NotEqual((string?)preview["thumbnail"], (string?)other["thumbnail"]);
        Assert.Equal(1, downloads);
        var put = await api.Admin.PutAsJsonAsync(path + "?version=" + recipe["version"] + "&photoToken=" + preview["token"], dish, ct);
        put.EnsureSuccessStatusCode();
        var stored = (await api.Reader.GetFromJsonAsync<JsonObject>(path, ct))!["recipe"]!;
        Assert.Null(stored["sourceCredit"]);
        Assert.True(JsonNode.DeepEquals(preview["credit"], stored["imageCredit"]));
        var settings = (await api.Admin.GetFromJsonAsync<JsonObject>("/api/settings",ct))!;
        settings["sameSourcePhotosOnly"] = true;
        (await api.Admin.PutAsJsonAsync("/api/settings?version="+settings["version"],settings,ct)).EnsureSuccessStatusCode();
        var strict = await api.Admin.PostAsJsonAsync(path+"/image/suggest",new {version=stored["version"],draft=dish},ct);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,strict.StatusCode);
        Assert.Equal(2,searches);
    }
}
