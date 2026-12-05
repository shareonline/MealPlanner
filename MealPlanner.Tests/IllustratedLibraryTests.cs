using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using MealPlanner.WebApi.Hosting;
using Xunit;

namespace MealPlanner.Tests;

public sealed class IllustratedLibraryTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task DiscoverySavesPhotoAndStandardFlagControlsTokenFreeLibrarySelection()
    {
        var ct = TestContext.Current.CancellationToken;
        api.Agent.Claim(true, true);
        var pending = api.Admin.PostAsJsonAsync("/api/recipes/discover", new { description="Bønnegryde" }, ct);
        async Task<AgentJob> Claim()
        {
            for (int i=0; i<150; i++)
            {
                if (api.Agent.Claim(true,true) is { } job) return job;
                await Task.Delay(50,ct);
            }
            throw new TimeoutException("Missing Codex job");
        }
        var select = await Claim();
        Assert.Contains("chicken-stew-1",select.Prompt);
        api.Agent.CompleteJson(select.Id,JsonSerializer.SerializeToElement(new {sourceSlug="chicken-stew-1"}));
        var adapt = await Claim();
        Assert.Contains("Boil. Serve.",adapt.Prompt);
        var draft = new {name="Kylling og bønner", sourceSlug="chicken-stew-1", baseServings=2, cookingMinutes=20,
            nutritionPerServing=new {calories=500,proteinGrams=40}, ingredients=new[]{
                new {name="Chicken",quantity=200,unit="Gram"},new{name="Beans",quantity=200,unit="Gram"}},
            steps=new[]{"Brun kyllingen.","Kog retten med bønner."}};
        api.Agent.CompleteJson(adapt.Id,JsonSerializer.SerializeToElement(draft));
        var saved = (await (await pending).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct))!["recipe"]!;
        Assert.False((bool)saved["isStandard"]!);
        Assert.Equal("chicken-stew-1",(string?)saved["sourceSlug"]);
        Assert.Equal("image/webp",(await api.Reader.GetAsync((string)saved["imageUrl"]!,ct)).Content.Headers.ContentType?.MediaType);
        var feedback=$"/api/recipes/{saved["id"]}/feedback?version={saved["version"]}";
        var marked=await api.Admin.PutAsJsonAsync(feedback,new {favorite=true,isStandard=false},ct);
        marked.EnsureSuccessStatusCode();
        var filter=await api.Reader.GetFromJsonAsync<JsonObject>("/api/recipes?standard=true",ct);
        Assert.Equal(0,(int)filter!["totalCount"]!);
        var detail=await marked.Content.ReadFromJsonAsync<JsonObject>(ct);
        (await api.Admin.PutAsJsonAsync($"/api/recipes/{saved["id"]}/feedback?version={detail!["recipe"]!["version"]}",new {favorite=true,isStandard=true},ct)).EnsureSuccessStatusCode();
        var planned=await api.Admin.PostAsync("/api/weeks/2038-10-04/generate?source=library",null,ct);
        var plan=await planned.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct);
        Assert.All(plan!["meals"]!.AsArray(),m=>Assert.Equal((string?)saved["id"],(string?)m!["recipe"]!["id"]));
        Assert.Null(api.Agent.Claim(true,true));
        var duplicate=await api.Admin.PostAsJsonAsync("/api/weeks/2038-10-11/recipes",new {recipes=Enumerable.Repeat(draft,7)},ct);
        Assert.Equal(HttpStatusCode.Conflict,duplicate.StatusCode);
        var badWeek = Enumerable.Range(1, 7).Select(day => new {
            name = $"Ny ret {day}", sourceSlug = day == 7 ? "tiny-photo" : $"beef-stew-{day}",
            draft.baseServings, draft.cookingMinutes, draft.nutritionPerServing,
            ingredients = new[] { new {name = $"Grøntsag {day}", quantity = 100, unit = "Gram"}, draft.ingredients[0] },
            draft.steps
        });
        var rejected = await api.Admin.PostAsJsonAsync("/api/weeks/2038-10-11/recipes", new {recipes = badWeek}, ct);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.StatusCode);
        var all=await api.Reader.GetFromJsonAsync<JsonObject>("/api/recipes",ct);
        Assert.Equal(1,(int)all!["totalCount"]!);
    }
}
