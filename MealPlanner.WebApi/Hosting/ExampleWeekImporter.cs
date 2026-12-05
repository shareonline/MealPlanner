using System.Text.Json;
using System.Text.Json.Serialization;
using MealPlanner.Application;
using MealPlanner.Domain;
using MealPlanner.Infrastructure.Persistence;
using MealPlanner.Infrastructure.Planning;
using MealPlanner.Infrastructure.Recipes;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.WebApi.Hosting;

internal sealed class ExampleWeekImporter(PlannerDbContext db, RecipeService recipes, PlanService plans, TimeProvider clock)
{
    public async Task<Guid> ImportAsync(CancellationToken ct)
    {
        var start = new DateOnly(2026, 12, 5);
        var end = start.AddDays(5);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(60412026)", ct);
        var previous = await db.MealPlans.Where(p => p.Generation != null && p.Generation.Source == "December 2026 example")
            .Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct);
        if (previous.HasValue) return previous.Value;
        if (await db.MealPlans.AnyAsync(p => p.Status == PlanStatus.Published && p.StartDate <= end && p.EndDate >= start, ct))
            throw PlannerException.Conflict("An existing published plan overlaps the example week.");

        using var stream = typeof(ExampleWeekImporter).Assembly.GetManifestResourceStream("MealPlanner.WebApi.Examples.DecemberWeek.json")!;
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
        var inputs = (await JsonSerializer.DeserializeAsync<RecipeInput[]>(stream, options, ct))!;
        var meals = new List<MealInput>();
        foreach (var input in inputs)
        {
            var saved = await recipes.SaveAsync(null, default, input, ct);
            meals.Add(new(start.AddDays(meals.Count), MealType.Dinner, saved.Recipe.Id, input.BaseServings, saved.Recipe.Revision));
        }
        var plan = await plans.SaveAsync(null, default, new() { StartDate = start, EndDate = end, Meals = meals.ToArray() }, ct,
            new GenerationRecord { Source = "December 2026 example", GeneratedUtc = clock.GetUtcNow().UtcDateTime });
        await tx.CommitAsync(ct);
        return plan.Id;
    }
}
