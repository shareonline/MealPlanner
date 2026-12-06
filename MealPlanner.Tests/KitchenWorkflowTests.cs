using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace MealPlanner.Tests;

public sealed class KitchenWorkflowTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task EditAndSwapPreserveOtherMealsAndRejectConcurrentChanges()
    {
        var ct = TestContext.Current.CancellationToken;
        const string week = "/api/weeks/2037-01-03";
        var plan = await (await api.Admin.PostAsync(week+"/generate", null, ct)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct);
        var original = plan!["meals"]!.AsArray();
        async Task<JsonArray> Calendar() => (await api.Reader.GetFromJsonAsync<JsonArray>("/api/mealplans/upcoming?from=2037-01-03&days=7", ct))!;
        static object[] Expected(JsonArray rows) => rows.Select(m => (object)new { date=(string)m!["date"]!,type=(string)m["mealType"]!,
            id=(string)m["recipe"]!["id"]!,revision=(int)m["recipe"]!["revision"]!,servings=(int)m["servings"]!,leftoverFrom=(string?)m["leftoverFrom"] }).ToArray();
        var swap = new {action="swap",date="2037-01-03",target="2037-01-04",expected=Expected(original)};
        (await api.Admin.PostAsJsonAsync(week+"/edit", swap,ct)).EnsureSuccessStatusCode();
        var swapped = await Calendar();
        Assert.Equal((string?)original[1]!["recipe"]!["id"], (string?)swapped[0]!["recipe"]!["id"]);
        Assert.Equal((string?)original[0]!["recipe"]!["id"], (string?)swapped[1]!["recipe"]!["id"]);
        Assert.Equal(HttpStatusCode.Conflict,(await api.Admin.PostAsJsonAsync(week+"/edit",swap,ct)).StatusCode);
        (await api.Admin.PostAsJsonAsync(week+"/edit",new {action="day",date="2037-01-03",expected=Expected(swapped)},ct)).EnsureSuccessStatusCode();
        var single=await Calendar();
        Assert.NotEqual((string?)swapped[0]!["recipe"]!["id"],(string?)single[0]!["recipe"]!["id"]);
        Assert.True(swapped.Skip(1).Zip(single.Skip(1)).All(pair=>JsonNode.DeepEquals(pair.First,pair.Second)));
        (await api.Admin.PostAsJsonAsync(week+"/edit",new {action="week",expected=Expected(single)},ct)).EnsureSuccessStatusCode();
        Assert.All((await Calendar()).Zip(single), pair=>Assert.NotEqual((string?)pair.First!["recipe"]!["id"],(string?)pair.Second!["recipe"]!["id"]));
    }

    [Fact]
    public async Task SingleDayAndCrossPlanSwapsPreserveMealsOutsideTheWeek()
    {
        var ct=TestContext.Current.CancellationToken;
        const string week="/api/weeks/2041-03-03";
        const string first="2041-03-03", second="2041-03-04";
        var generated=await (await api.Admin.PostAsync("/api/weeks/2041-04-01/generate",null,ct)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct);
        var recipes=generated!["meals"]!.AsArray().Select(m=>(string)m!["recipe"]!["id"]!).ToArray();
        object Slot(string date,string mealType,int recipe) => new {date,mealType,recipeId=recipes[recipe],servings=2,revision=1};
        (await api.Admin.PostAsJsonAsync("/api/mealplans",new {startDate="2041-03-02",endDate=first,
            meals=new[]{Slot("2041-03-02","Dinner",0),Slot(first,"Dinner",0),Slot(first,"Lunch",1)}},ct)).EnsureSuccessStatusCode();
        (await api.Admin.PostAsJsonAsync("/api/mealplans",new {startDate=second,endDate="2041-03-06",
            meals=new[]{Slot(second,"Dinner",1)}},ct)).EnsureSuccessStatusCode();
        object Expected(string date,string type,int recipe) => new {date,type,id=recipes[recipe],revision=1,servings=2};
        var swap=new {action="swap",date=first,target=second,expected=new[]{Expected(first,"Lunch",1),Expected(first,"Dinner",0),Expected(second,"Dinner",1)}};
        (await api.Admin.PostAsJsonAsync(week+"/edit",swap,ct)).EnsureSuccessStatusCode();
        var updated=await api.Reader.GetFromJsonAsync<JsonArray>("/api/mealplans/upcoming?from=2041-03-02&days=8",ct);
        Assert.Equal(4,updated!.Count);
        Assert.Equal(recipes[0],(string?)updated[0]!["recipe"]!["id"]);
        Assert.Equal(recipes[1],(string?)updated[1]!["recipe"]!["id"]);
        Assert.Equal(second,(string?)updated.Single(m=>(string?)m!["mealType"]=="Lunch")!["date"]);
        var change=new {action="week",expected=new[]{Expected(second,"Lunch",1),Expected(second,"Dinner",0),Expected(first,"Dinner",1)}};
        var writes=await Task.WhenAll(api.Admin.PostAsJsonAsync(week+"/edit",change,ct),api.Admin.PostAsJsonAsync(week+"/edit",change,ct));
        Assert.Single(writes,r=>r.StatusCode==HttpStatusCode.OK);
        Assert.Single(writes,r=>r.StatusCode==HttpStatusCode.Conflict);
        updated=await api.Reader.GetFromJsonAsync<JsonArray>("/api/mealplans/upcoming?from=2041-03-02&days=8",ct);
        Assert.Equal(9,updated!.Count);
        Assert.Equal(recipes[0],(string?)updated[0]!["recipe"]!["id"]);
        Assert.Equal(second,(string?)updated.Single(m=>(string?)m!["mealType"]=="Lunch")!["date"]);
    }

    [Fact]
    public async Task ProviderSecretsAreWriteOnlyAndMemberTokensFollowRoleChanges()
    {
        var ct=TestContext.Current.CancellationToken;
        const string config="/api/kitchen/connection";
        const string planningAi="/api/kitchen/planning-ai";
        Assert.Equal(HttpStatusCode.Forbidden,(await api.Reader.GetAsync(planningAi,ct)).StatusCode);
        Assert.Null((await api.Admin.GetFromJsonAsync<JsonObject>(planningAi,ct))!["source"]);
        api.Agent.Claim(false);
        var worker=await api.Admin.GetFromJsonAsync<JsonObject>(planningAi,ct);
        Assert.Equal("local",(string?)worker!["source"]);
        Assert.Equal("worker",(string?)worker["target"]);
        api.Agent.Claim(true,false);
        var container=await api.Admin.GetFromJsonAsync<JsonObject>(planningAi,ct);
        Assert.Equal("codex",(string?)container!["target"]);
        Assert.False((bool)container["canSelectRecipes"]!);
        api.Agent.Claim(true,true);
        Assert.True((bool)(await api.Admin.GetFromJsonAsync<JsonObject>(planningAi,ct))!["canSelectRecipes"]!);
        var initial=await api.Admin.GetFromJsonAsync<JsonObject>(config,ct);
        var input=new {provider="openai",model="test-model",endpoint="",apiKey="fake-ephemeral-provider-secret",version=(string)initial!["version"]!};
        var response=(await api.Admin.PutAsJsonAsync(config,input,ct)).EnsureSuccessStatusCode();
        var saved=await response.Content.ReadFromJsonAsync<JsonObject>(ct);
        Assert.True((bool)saved!["hasKey"]!);
        Assert.Equal("openai",(string?)saved["planningAi"]!["target"]);
        Assert.DoesNotContain(input.apiKey,saved.ToJsonString());
        Assert.Equal(HttpStatusCode.Conflict,(await api.Admin.PutAsJsonAsync(config,input,ct)).StatusCode);
        var local=await api.Admin.PutAsJsonAsync(config,new {provider="local",model="local-model",endpoint="http://localhost:11434/v1", version=(string)saved["version"]!},ct);
        var changed=await local.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct);
        Assert.False((bool)changed!["hasKey"]!);
        var id=Guid.NewGuid();
        var member="/api/kitchen/members/"+id;
        (await api.Admin.PutAsJsonAsync(member,new {name="Test",role="Planner"},ct)).EnsureSuccessStatusCode();
        var issued=await (await api.Admin.PostAsync(member+"/token",null,ct)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonObject>(ct);
        async Task<HttpResponseMessage> AsMember(string path)
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,path);
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",(string)issued!["token"]!);
            return await api.Anonymous.SendAsync(request,ct);
        }
        var permissions=await (await AsMember("/api/kitchen/permissions")).Content.ReadFromJsonAsync<JsonObject>(ct);
        Assert.True((bool)permissions!["plan"]!);Assert.False((bool)permissions["edit"]!);
        Assert.Equal(HttpStatusCode.Forbidden,(await AsMember(config)).StatusCode);
        var choice=await (await AsMember(planningAi)).Content.ReadFromJsonAsync<JsonObject>(ct);
        Assert.Equal("provider",(string?)choice!["source"]);
        Assert.Equal("local",(string?)choice["target"]);
        Assert.Equal(3,choice.Count);
        (await api.Admin.PutAsJsonAsync(member,new {name="Test",role="Reader"},ct)).EnsureSuccessStatusCode();
        permissions=await (await AsMember("/api/kitchen/permissions")).Content.ReadFromJsonAsync<JsonObject>(ct);
        Assert.False((bool)permissions!["plan"]!);
        (await api.Admin.DeleteAsync(member,ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized,(await AsMember("/api/kitchen/permissions")).StatusCode);
    }
}

