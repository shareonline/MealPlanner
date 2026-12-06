using MealPlanner.Application;
using MealPlanner.Domain;
using Xunit;

namespace MealPlanner.Tests;

public sealed class StandardRotationTests
{
    [Fact]
    public void StandardDinnersRecurMoreOftenAndOrdinaryDinnersStillRotate()
    {
        var standard = new RecipeCard(Guid.NewGuid(), 1, Guid.NewGuid(), "Linsegryde", "", 2, 5, 15,
            Difficulty.Easy, new(500, 40), [], null, [], false, null, null, IsStandard: true);
        var ordinary = standard with { Id = Guid.NewGuid(), Name = "Bønnesuppe", IsStandard = false };
        var ingredients = Array.Empty<(Guid Id, string Name)>().ToLookup(i => i.Id, i => i.Name);
        var settings = new PlannerSettings();
        var start = new DateOnly(2040, 5, 1);
        var history = new Dictionary<Guid, DateOnly>();
        var counts = new Dictionary<Guid, int>();
        for (var i = 0; i < 6; i++)
        {
            var week = start.AddDays(i * 7);
            var choices = DinnerPlanner.BuildChoices(week, 7, 2, new(week, 7, 2), settings,
                [standard, ordinary], history, ingredients);
            foreach (var day in choices)
            {
                var id = day.Recipes[0].Id;
                history[id] = day.Date;
                counts[id] = counts.GetValueOrDefault(id) + 1;
            }
        }
        Assert.True(counts[ordinary.Id] > 0);
        Assert.True(counts[standard.Id] > counts[ordinary.Id]);
    }
}
