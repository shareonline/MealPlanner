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
        Assert.Contains("adaptationNotes",adapt.Prompt);
        var draft = new {name="Kylling og bønner", sourceSlug="chicken-stew-1", baseServings=2, cookingMinutes=20,
            adaptationNotes="Kyllingen brunes, før den koges med bønnerne.",
            nutritionPerServing=new {calories=500,proteinGrams=40}, ingredients=new[]{
                new {name="Chicken",quantity=200,unit="Gram"},new{name="Beans",quantity=200,unit="Gram"}},
            steps=new[]{"Brun kyllingen.","Kog retten med bønner."}};
        api.Agent.CompleteJson(adapt.Id,JsonSerializer.SerializeToElement(draft));
        var saved = (await (await pending).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct))!["recipe"]!;
        Assert.False((bool)saved["isStandard"]!);
        Assert.Equal("chicken-stew-1",(string?)saved["sourceSlug"]);
        Assert.Equal((string?)saved["sourceCredit"]!["url"], (string?)saved["imageCredit"]!["url"]);
        Assert.Equal(draft.adaptationNotes,(string?)saved["adaptationNotes"]);
        Assert.Equal("image/webp",(await api.Reader.GetAsync((string)saved["imageUrl"]!,ct)).Content.Headers.ContentType?.MediaType);
        var feedback=$"/api/recipes/{saved["id"]}/feedback?version={saved["version"]}";
        var marked=await api.Admin.PutAsJsonAsync(feedback,new {favorite=true,isStandard=false},ct);
        marked.EnsureSuccessStatusCode();
        var filter=await api.Reader.GetFromJsonAsync<JsonObject>("/api/recipes?standard=true",ct);
        Assert.Equal(0,(int)filter!["totalCount"]!);
        var unmarkedPlan=await api.Admin.PostAsJsonAsync("/api/mealplans/generate",new {startDate="2038-09-27",days=1},ct);
        var unmarked=await unmarkedPlan.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct);
        Assert.Equal((string?)saved["id"],(string?)unmarked!["meals"]![0]!["recipe"]!["id"]);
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

        var current = all["items"]![0]!;
        var resource = $"/api/recipes/{current["id"]}";
        var edit = JsonSerializer.SerializeToNode(draft)!.AsObject();
        edit.Remove("adaptationNotes");
        var response = await api.Admin.PutAsJsonAsync($"{resource}?version={current["version"]}", edit, ct);
        var updated = (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct))!["recipe"]!;
        Assert.Equal(draft.adaptationNotes, (string?)updated["adaptationNotes"]);
        edit["adaptationNotes"] = "";
        response = await api.Admin.PutAsJsonAsync($"{resource}?version={updated["version"]}", edit, ct);
        updated = (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct))!["recipe"]!;
        Assert.Null(updated["adaptationNotes"]);
        var refresh = $"{resource}/image/from-source?version={updated["version"]}";
        (await api.Admin.PostAsync(refresh, null, ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await api.Admin.PostAsync(refresh, null, ct)).StatusCode);
        var first = await api.Reader.GetFromJsonAsync<JsonObject>($"{resource}?revision=1", ct);
        Assert.Equal(draft.adaptationNotes, (string?)first!["recipe"]!["adaptationNotes"]);

        var reference = await api.Admin.PostAsJsonAsync(resource + "/reference", new {}, ct);
        var source = await reference.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct);
        Assert.Equal("Boil. Serve.", (string?)source!["method"]);
        var latest = (await api.Reader.GetFromJsonAsync<JsonObject>(resource, ct))!["recipe"]!;
        var proposal = api.Admin.PostAsJsonAsync(resource + "/suggest-update", new {
            version=latest["version"], draft, description="Præcisér kogetiden.", language="da", url=source["url"]
        }, ct);
        var job = await Claim();
        Assert.Contains("Boil. Serve.", job.Prompt);
        Assert.Contains("Kog retten", job.Prompt);
        edit["steps"] = new JsonArray("Brun kyllingen.", "Kog retten i 20 minutter.");
        api.Agent.CompleteJson(job.Id, JsonSerializer.SerializeToElement(edit));
        var suggestion = await (await proposal).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct);
        Assert.Equal("Kog retten i 20 minutter.", (string?)suggestion!["steps"]![1]);
        const string week = "/api/weeks/2038-10-04/meal/";
        var meal = plan["meals"]![0]!;
        var slot = new {date=meal["date"], type=meal["mealType"], id=latest["id"], revision=meal["recipe"]!["revision"],
            servings=meal["servings"], leftoverFrom=meal["leftoverFrom"]};
        var imageProposal = api.Admin.PostAsJsonAsync(resource+"/image/suggest",new {version=latest["version"], draft=suggestion},ct);
        var alternate = await Claim();
        Assert.DoesNotContain("\"chicken-stew-1\"", alternate.Prompt);
        // A different recipe page can contain exactly the same photo as the saved one.
        api.Agent.CompleteJson(alternate.Id,JsonSerializer.SerializeToElement(new {sourceSlug="chicken-stew-3"}));
        alternate = await Claim();
        Assert.DoesNotContain("\"chicken-stew-3\"", alternate.Prompt);
        api.Agent.CompleteJson(alternate.Id,JsonSerializer.SerializeToElement(new {sourceSlug="chicken-stew-2"}));
        var preview = await (await imageProposal).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct);
        Assert.NotEmpty(Convert.FromBase64String((string)preview!["thumbnail"]!));
        Assert.Equal("Food Hero",(string?)preview["credit"]!["name"]);
        var change = new {slot, version=latest["version"], recipe=suggestion,photoToken=preview["token"]};
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Reader.PostAsJsonAsync(week+"update", change, ct)).StatusCode);
        var write = await api.Admin.PostAsJsonAsync(week+"update", change, ct);
        var revision = (await write.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct))!["recipe"]!["revision"];
        Assert.Equal(HttpStatusCode.Conflict, (await api.Admin.PostAsJsonAsync(week+"update", change, ct)).StatusCode);
        const string calendar = "/api/mealplans/upcoming?from=2038-10-04&days=7";
        var after = (await api.Reader.GetFromJsonAsync<JsonArray>(calendar, ct))!;
        Assert.True(JsonNode.DeepEquals(revision,after[0]!["recipe"]!["revision"]));
        Assert.All(after.Skip(1), m=>Assert.Equal(1,(int)m!["recipe"]!["revision"]!));
        var updatedSlot=JsonSerializer.SerializeToNode(slot)!.AsObject();
        updatedSlot["revision"]=revision!.DeepClone();
        (await api.Admin.PostAsJsonAsync(week+"remove",updatedSlot,ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict,(await api.Admin.PostAsJsonAsync(week+"remove",updatedSlot,ct)).StatusCode);
        Assert.Equal(6,(await api.Reader.GetFromJsonAsync<JsonArray>(calendar,ct))!.Count);
        Assert.Equal(revision.GetValue<int>(),(int)(await api.Reader.GetFromJsonAsync<JsonObject>(resource,ct))!["recipe"]!["revision"]!);

        // A manually entered dish has no recipe source. Its photo can still come from a verified match.
        var local = (await (await api.Admin.PostAsJsonAsync("/api/recipes", draft, ct)).EnsureSuccessStatusCode()
            .Content.ReadFromJsonAsync<JsonObject>(ct))!["recipe"]!;
        var localPath = $"/api/recipes/{local["id"]}";
        var pendingPhoto = api.Admin.PostAsJsonAsync(localPath+"/image/suggest",new {version=local["version"],draft},ct);
        var match = await Claim();
        Assert.Contains("same prepared dish",match.Prompt);
        api.Agent.CompleteJson(match.Id,JsonSerializer.SerializeToElement(new { sourceSlug="chicken-stew-1" }));
        var localPreview = (await (await pendingPhoto).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct))!;
        Assert.Null((await api.Reader.GetFromJsonAsync<JsonObject>(localPath,ct))!["recipe"]!["imageUrl"]);
        var updatePath = $"{localPath}?version={local["version"]}";
        Assert.Equal(HttpStatusCode.Conflict,(await api.Admin.PutAsJsonAsync(updatePath+"&photoToken="+preview["token"],edit,ct)).StatusCode);
        var withPhoto = await api.Admin.PutAsJsonAsync(updatePath+"&photoToken="+localPreview["token"],edit,ct);
        var original = (await withPhoto.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct))!["recipe"]!;
        Assert.Equal((string?)local["id"], (string?)original["id"]);
        Assert.Equal(2,(int)original["revision"]!);
        Assert.Null(original["sourceCredit"]);
        Assert.Equal("Food Hero",(string?)original["imageCredit"]!["name"]);
        Assert.Equal("image/webp",(await api.Reader.GetAsync((string)original["imageUrl"]!,ct)).Content.Headers.ContentType?.MediaType);
    }
}
