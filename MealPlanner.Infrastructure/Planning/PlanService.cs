using System.Data;
using MealPlanner.Application;
using MealPlanner.Domain;
using MealPlanner.Infrastructure.Persistence;
using MealPlanner.Infrastructure.Recipes;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.Infrastructure.Planning;

public sealed class PlanService(PlannerDbContext db, TimeProvider clock)
{
    public async Task<Page<PlanSummary>> ListAsync(int page, int pageSize, PlanStatus? status, CancellationToken ct)
    {
        var query = db.MealPlans.AsNoTracking().Where(p => status == null || p.Status == status);
        var count = await query.CountAsync(ct);
        var plans = await query.OrderByDescending(p => p.StartDate).ThenBy(p => p.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(p => new PlanSummary(p.Id, p.Version, p.StartDate, p.EndDate, p.Status, p.Meals.Count)).ToListAsync(ct);
        return new(plans, page, pageSize, count);
    }

    public async Task<PlanView> ReadAsync(Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var result = await ReadCoreAsync(id, ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private async Task<PlanView> ReadCoreAsync(Guid id, CancellationToken ct)
    {
        var plan = await db.MealPlans.AsNoTracking().Include(p => p.Generation).SingleOrDefaultAsync(p => p.Id == id, ct)
            ?? throw PlannerException.Missing("Meal plan");
        var meals = await ReadMealsAsync(db.PlannedMeals.Where(m => m.MealPlanId == id), ct);
        return new(plan.Id, plan.Version, plan.StartDate, plan.EndDate, plan.Status, meals,
            plan.Generation is null ? null : new(plan.Generation.Source, plan.Generation.GeneratedUtc));
    }

    public async Task<PlanView> CurrentAsync(DateOnly date, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var id = await db.MealPlans.Where(p => p.Status == PlanStatus.Published && p.StartDate <= date && p.EndDate >= date)
            .Select(p => (Guid?)p.Id).SingleOrDefaultAsync(ct) ?? throw PlannerException.Missing("Published plan for this date");
        var result = await ReadCoreAsync(id, ct);
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<IReadOnlyList<PlannedMealView>> CalendarAsync(DateOnly from, DateOnly to, MealType? type, CancellationToken ct)
    {
        if (to < from || to.DayNumber - from.DayNumber >= 366) throw PlannerException.Invalid("Choose a range of 1–366 days.");
        var query = db.MealPlans.Where(p => p.Status == PlanStatus.Published).SelectMany(p => p.Meals)
            .Where(m => m.Date >= from && m.Date <= to && (type == null || type == m.MealType));
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var result = await ReadMealsAsync(query, ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private async Task<IReadOnlyList<PlannedMealView>> ReadMealsAsync(IQueryable<PlannedMeal> query, CancellationToken ct)
    {
        var meals = await query.AsNoTracking().OrderBy(m => m.Date).ThenBy(m => m.MealType).ToListAsync(ct);
        var batches = await db.PlannedMeals.Where(leftover => leftover.LeftoverFrom != null &&
                query.Any(m => m.MealPlanId == leftover.MealPlanId && m.Date == leftover.LeftoverFrom && m.MealType == leftover.MealType))
            .GroupBy(m => new { m.MealPlanId, Date = m.LeftoverFrom!.Value, m.MealType })
            .Select(g => new { g.Key, Portions = g.Sum(m => m.Servings) })
            .ToDictionaryAsync(x => (x.Key.MealPlanId, x.Key.Date, x.Key.MealType), x => x.Portions, ct);
        var cards = await db.RecipeRevisions.Where(r => query.Any(m => m.RecipeId == r.RecipeId && m.RecipeNumber == r.Number))
            .Select(RecipeService.Card).ToDictionaryAsync(r => (r.Id, r.Revision), ct);
        return meals.Select(m => new PlannedMealView(m.Date, m.MealType, m.Servings, cards[(m.RecipeId, m.RecipeNumber)], m.LeftoverFrom,
            m.LeftoverFrom.HasValue ? 0 : m.Servings + batches.GetValueOrDefault((m.MealPlanId, m.Date, m.MealType)))).ToList();
    }

    internal async Task<MealPlan> LockAsync(Guid id, Guid version, CancellationToken ct)
    {
        // Serialize edits to the meal schedule and its derived shopping checklist.
        var plan = await db.MealPlans.FromSql($"""SELECT * FROM "MealPlans" WHERE "Id" = {id} FOR UPDATE""")
            .SingleOrDefaultAsync(ct) ?? throw PlannerException.Missing("Meal plan");
        if (plan.Version != version) throw PlannerException.Conflict("The plan changed. Reload its version.");
        return plan;
    }

    public async Task<PlanView> SaveAsync(Guid? id, Guid version, PlanInput input, CancellationToken ct, GenerationRecord? generation = null)
    {
        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        var plan = id is Guid key ? await LockAsync(key, version, ct) : new MealPlan { CreatedUtc = clock.GetUtcNow().UtcDateTime };
        if (id.HasValue) await db.Entry(plan).Collection(p => p.Meals).LoadAsync(ct);
        else db.Add(plan);
        var checkedItems = id.HasValue && await db.ShoppingChecks.AnyAsync(s => s.MealPlanId == id, ct)
            ? (await ShoppingService.BuildAsync(db, plan.Id, ct)).Where(i => i.Checked).ToList() : [];
        var recipeIds = input.Meals.Select(m => m.RecipeId).Distinct().ToArray();
        var revisions = await db.RecipeRevisions.Where(r => recipeIds.Contains(r.RecipeId))
            .Select(r => new { r.RecipeId, r.Number, r.Recipe.LatestNumber }).ToListAsync(ct);
        var known = revisions.Select(r => (r.RecipeId, r.Number)).ToHashSet();
        var latest = revisions.DistinctBy(r => r.RecipeId).ToDictionary(r => r.RecipeId, r => r.LatestNumber);

        var existing = plan.Meals.ToDictionary(m => (m.Date, m.MealType));
        var batches = new Dictionary<(DateOnly, MealType), PlannedMeal>();
        foreach (var item in input.Meals.OrderBy(m => m.Date))
        {
            existing.Remove((item.Date, item.MealType), out var meal);
            PlannedMeal? source = null;
            if (item.LeftoverFrom is DateOnly date && (!batches.TryGetValue((date, item.MealType), out source) ||
                source.LeftoverFrom.HasValue || source.RecipeId != item.RecipeId || (item.Revision.HasValue && item.Revision != source.RecipeNumber)))
                throw PlannerException.Invalid("Leftovers require an earlier cooked meal of the same type and recipe revision in this plan.");
            var number = source?.RecipeNumber ?? item.Revision ?? (meal?.RecipeId == item.RecipeId ? meal.RecipeNumber : latest.GetValueOrDefault(item.RecipeId));
            if (!known.Contains((item.RecipeId, number))) throw PlannerException.Invalid("A referenced recipe revision does not exist.");
            if (meal is null)
            {
                meal = new PlannedMeal { Date = item.Date, MealType = item.MealType };
                plan.Meals.Add(meal);
            }
            meal.RecipeId = item.RecipeId;
            meal.RecipeNumber = number;
            meal.Servings = item.Servings;
            meal.LeftoverFrom = item.LeftoverFrom;
            batches.Add((meal.Date, meal.MealType), meal);
        }
        db.RemoveRange(existing.Values);
        plan.StartDate = input.StartDate;
        plan.EndDate = input.EndDate;
        plan.Status = input.Status;
        plan.Version = Guid.NewGuid();
        if (generation is not null) plan.Generation = generation;
        await db.SaveChangesAsync(ct);
        if (checkedItems.Count > 0)
        {
            var updated = (await ShoppingService.BuildAsync(db, plan.Id, ct)).ToDictionary(i => (i.IngredientKey, i.Unit));
            foreach (var item in checkedItems.Where(i => !updated.TryGetValue((i.IngredientKey, i.Unit), out var next) || next.Quantity != i.Quantity))
                db.Remove(new ShoppingCheck { MealPlanId = plan.Id, IngredientKey = item.IngredientKey, Unit = item.Unit });
            await db.SaveChangesAsync(ct);
        }
        var result = await ReadCoreAsync(plan.Id, ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return result;
    }

    public async Task<PlanView> ReplaceMealAsync(Guid id, Guid version, DateOnly date, MealType type, MealReplacement input, CancellationToken ct)
    {
        var current = await ReadAsync(id, ct);
        if (current.Version != version) throw PlannerException.Conflict("The plan changed. Reload its version.");
        if (!current.Meals.Any(m => m.Date == date && m.MealType == type)) throw PlannerException.Missing("Planned meal");
        var meals = current.Meals.Select(m =>
        {
            if (m.MealType == type && m.Date == date)
                return new MealInput(date, type, input.RecipeId, input.Servings, input.Revision, input.LeftoverFrom);
            if (m.MealType == type && m.LeftoverFrom == date)
                return new MealInput(m.Date, type, input.RecipeId, m.Servings, input.Revision, date);
            return new MealInput(m.Date, m.MealType, m.Recipe.Id, m.Servings, m.Recipe.Revision, m.LeftoverFrom);
        }).ToArray();
        return await SaveAsync(id, version, new PlanInput
        {
            StartDate = current.StartDate, EndDate = current.EndDate, Status = current.Status, Meals = meals
        }, ct);
    }

    public async Task<PlanView> PublishAsync(Guid id, Guid version, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var plan = await LockAsync(id, version, ct);
        plan.Status = PlanStatus.Published;
        plan.Version = Guid.NewGuid();
        await db.SaveChangesAsync(ct);
        var result = await ReadCoreAsync(id, ct);
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task DeleteAsync(Guid id, Guid version, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Remove(await LockAsync(id, version, ct));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
