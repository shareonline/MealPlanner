using System.Data;
using MealPlanner.Application;
using MealPlanner.Domain;
using MealPlanner.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.Infrastructure.Planning;

public sealed class ShoppingService(PlannerDbContext db, PlanService plans)
{
    public async Task<IReadOnlyList<ShoppingItem>> ReadAsync(Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        if (!await db.MealPlans.AnyAsync(p => p.Id == id, ct)) throw PlannerException.Missing("Meal plan");
        var items = await BuildAsync(db, id, ct);
        await tx.CommitAsync(ct);
        return items;
    }

    internal static async Task<List<ShoppingItem>> BuildAsync(PlannerDbContext db, Guid id, CancellationToken ct)
    {
        var checks = (await db.ShoppingChecks.Where(s => s.MealPlanId == id).AsNoTracking().ToListAsync(ct))
            .Select(s => (s.IngredientKey, s.Unit)).ToHashSet();
        return await AggregateAsync(db.PlannedMeals.Where(m => m.MealPlanId == id), checks, ct);
    }

    public Task<List<ShoppingItem>> WeekAsync(DateOnly start, CancellationToken ct)
    {
        var end = start.AddDays(6);
        var meals = db.MealPlans.Where(p => p.Status == PlanStatus.Published).SelectMany(p => p.Meals)
            .Where(m => m.Date >= start && m.Date <= end);
        return AggregateAsync(meals, [], ct);
    }

    private static async Task<List<ShoppingItem>> AggregateAsync(IQueryable<PlannedMeal> meals,
        HashSet<(string, Unit)> checks, CancellationToken ct)
    {
        var lines = await meals
            .SelectMany(m => m.Revision.Ingredients.Select(i => new
            {
                i.IngredientKey, i.Ingredient.Name, i.Unit, Quantity = i.Quantity * m.Servings / m.Revision.BaseServings
            })).ToListAsync(ct);
        return lines.GroupBy(i => (i.IngredientKey, i.Name, Unit: BaseUnit(i.Unit)))
            .Select(g => new ShoppingItem(g.Key.IngredientKey, g.Key.Name, g.Key.Unit,
                g.Key.Unit == Unit.ToTaste ? null : decimal.Round(g.Sum(i => i.Quantity!.Value * Factor(i.Unit)), 4),
                checks.Contains((g.Key.IngredientKey, g.Key.Unit))))
            .OrderBy(i => i.Name).ThenBy(i => i.Unit).ToList();
    }

    private static Unit BaseUnit(Unit unit) => unit switch
    {
        Unit.Kilogram => Unit.Gram, Unit.Litre => Unit.Millilitre, _ => unit
    };
    private static int Factor(Unit unit) => unit is Unit.Kilogram or Unit.Litre ? 1000 : 1;

    public async Task SetCheckedAsync(Guid id, Guid version, ShoppingUpdate input, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await plans.LockAsync(id, version, ct);
        var item = (await BuildAsync(db, id, ct)).SingleOrDefault(i => i.IngredientKey == input.IngredientKey && i.Unit == input.Unit)
            ?? throw PlannerException.Missing("Shopping item");
        if (input.Checked && !item.Checked)
            db.Add(new ShoppingCheck { MealPlanId = id, IngredientKey = item.IngredientKey, Unit = item.Unit });
        if (!input.Checked && item.Checked)
            await db.ShoppingChecks.Where(s => s.MealPlanId == id && s.IngredientKey == item.IngredientKey && s.Unit == item.Unit)
                .ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
