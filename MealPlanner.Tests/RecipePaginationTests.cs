using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace MealPlanner.Tests;

public sealed class RecipePaginationTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task FilteredPagesHaveStableBoundariesAndAccurateTotals()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (var name in new[] { "Soup A", "Soup A", "Soup B", "Pasta" })
        {
            var input = new { name, baseServings = 2, nutritionPerServing = new { calories = 500 },
                ingredients = new[] { new { name = "Salt", unit = "ToTaste" } }, steps = new[] { "Serve." } };
            (await api.Admin.PostAsJsonAsync("/api/recipes", input, ct)).EnsureSuccessStatusCode();
        }
        async Task<PageData> Read(string query) =>
            (await api.Reader.GetFromJsonAsync<PageData>("/api/recipes?" + query, ct))!;
        const string query = "search=soup&standard=true&pageSize=2&page=";
        var first = await Read(query + "1");
        var last = await Read(query + "2");
        Assert.Equal((1, 2, 3, 2, false, true), (first.PageNumber, first.PageSize, first.TotalCount, first.TotalPages, first.HasPreviousPage, first.HasNextPage));
        Assert.Equal((2, 2, 3, 2, true, false), (last.PageNumber, last.PageSize, last.TotalCount, last.TotalPages, last.HasPreviousPage, last.HasNextPage));
        var all = await Read("search=soup&standard=true&pageSize=3");
        Assert.Equal(all.Items.Select(i=>i.Id), first.Items.Concat(last.Items).Select(i=>i.Id));
        Assert.Equal(3, all.Items.DistinctBy(i=>i.Id).Count());
        Assert.Empty((await Read(query + "3")).Items);
        var empty = await Read("favorite=true&pageSize=15");
        Assert.Empty(empty.Items);
        Assert.Equal((0, false, false), (empty.TotalPages,empty.HasPreviousPage,empty.HasNextPage));
        Assert.Equal(HttpStatusCode.BadRequest, (await api.Reader.GetAsync("/api/recipes?pageSize=101", ct)).StatusCode);
    }

    // Deserialize the wire metadata independently of the server's computed properties.
    private sealed record PageData(Entry[] Items, int PageNumber, int PageSize, int TotalCount, int TotalPages, bool HasPreviousPage, bool HasNextPage);
    private sealed record Entry(Guid Id);
}
