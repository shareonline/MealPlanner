using System.Data;
using System.ComponentModel.DataAnnotations;
using MealPlanner.Application;
using MealPlanner.Domain;
using MealPlanner.Infrastructure.Persistence;
using MealPlanner.Infrastructure.Recipes;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.Infrastructure.Planning;

public sealed record CalendarSlot(DateOnly Date, MealType Type, Guid Id, int Revision, int Servings, DateOnly? LeftoverFrom);
public sealed record WeekEdit(string Action, [MaxLength(28)] CalendarSlot[] Expected, DateOnly? Date = null, DateOnly? Target = null,
    string Source = "library", string Language = "da", bool WithPhotos = true, CalendarSlot? FromMeal = null,
    [MaxLength(2000)] string? Instructions = null, [MaxLength(160)] string? Requirement = null);

public sealed class WeekEditing(PlannerDbContext db, PlanService plans)
{
    public async Task<RecipeDetail?> ChangeMealAsync(DateOnly start, CalendarSlot slot, RecipeService recipes,
        RecipeInput? input, Guid version, CancellationToken ct, PreparedPhoto? photo = null)
    {
        if (slot.Date.DayNumber - start.DayNumber is < 0 or > 6) throw PlannerException.Invalid("Vælg en dato i den viste uge.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var plan = await db.MealPlans.AsNoTracking().Include(p => p.Meals).SingleOrDefaultAsync(p =>
            p.Status == PlanStatus.Published && p.StartDate <= slot.Date && p.EndDate >= slot.Date, ct);
        var meal = plan?.Meals.SingleOrDefault(m => m.Date == slot.Date && m.MealType == slot.Type);
        if (meal is null || meal.RecipeId != slot.Id || meal.RecipeNumber != slot.Revision ||
            meal.Servings != slot.Servings || meal.LeftoverFrom != slot.LeftoverFrom)
            throw PlannerException.Conflict("Måltidet er ændret. Åbn dagen igen.");

        var saved = input is null ? null : await recipes.SaveAsync(slot.Id, version, input, ct, photo: photo);
        // Other days retain their pinned revision. A former leftover can still be cooked independently.
        var meals = plan!.Meals.Where(m => m != meal || saved != null).Select(m =>
            new MealInput(m.Date, m.MealType, m.RecipeId, m.Servings, m == meal ? saved!.Recipe.Revision : m.RecipeNumber,
                m == meal || (m.LeftoverFrom == slot.Date && m.MealType == slot.Type) ? null : m.LeftoverFrom)).ToArray();
        await plans.SaveAsync(plan.Id, plan.Version, new() { StartDate=plan.StartDate, EndDate=plan.EndDate, Meals=meals }, ct);
        await tx.CommitAsync(ct);
        return saved;
    }

    public async Task EditAsync(DateOnly start, WeekEdit edit,
        Func<DateOnly,int, Dictionary<DateOnly,Guid>, CancellationToken, Task<MealInput[]>> generate, CancellationToken ct)
    {
        if (start.DayNumber > DateOnly.MaxValue.DayNumber - 6) throw PlannerException.Invalid("Ugyldig uge.");
        var end = start.AddDays(6);
        bool Inside(DateOnly? date) => date >= start && date <= end;
        if (edit.Action is not ("week" or "day" or "swap" or "copy") || (edit.Action != "week" && !Inside(edit.Date)) ||
            (edit.Action == "copy" && (edit.FromMeal == null || edit.FromMeal.Date >= start)) ||
            (edit.Action == "swap" && (!Inside(edit.Target) || edit.Target == edit.Date)))
            throw PlannerException.Invalid("Vælg en dato i den viste uge.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var periods = await db.MealPlans.AsNoTracking().Include(p => p.Meals)
            .Where(p => p.Status == PlanStatus.Published && p.StartDate <= end && p.EndDate >= start)
            .OrderBy(p => p.StartDate).ToListAsync(ct);
        var original = periods.SelectMany(p => p.Meals)
            .Select(m => new MealInput(m.Date, m.MealType, m.RecipeId, m.Servings, m.RecipeNumber, m.LeftoverFrom))
            .ToDictionary(m => (m.Date, m.MealType));
        var visible = original.Values.Where(m => Inside(m.Date)).Select(m =>
            new CalendarSlot(m.Date, m.MealType, m.RecipeId, m.Revision!.Value, m.Servings, m.LeftoverFrom)).ToHashSet();
        if (edit.Expected.Length != visible.Count || !visible.SetEquals(edit.Expected))
            throw PlannerException.Conflict("Ugen er ændret. Hent ugeplanen igen.");
        var updated = new Dictionary<(DateOnly, MealType), MealInput>(original);
        if (edit.Action == "copy")
        {
            var from = edit.FromMeal!;
            var exists = await db.MealPlans.Where(p => p.Status == PlanStatus.Published).SelectMany(p => p.Meals)
                .AnyAsync(m => m.Date == from.Date && m.MealType == from.Type && m.RecipeId == from.Id &&
                    m.RecipeNumber == from.Revision && m.Servings == from.Servings && m.LeftoverFrom == from.LeftoverFrom, ct);
            if (!exists) throw PlannerException.Conflict("Den tidligere ret er ændret. Åbn ugen igen.");
            var date = edit.Date!.Value;
            updated[(date, from.Type)] = new(date, from.Type, from.Id, from.Servings, from.Revision);
        }
        else if (edit.Action == "swap")
        {
            var a = edit.Date!.Value;
            var b = edit.Target!.Value;
            if (!original.Values.Any(m => m.Date == a)) throw PlannerException.Invalid("Vælg en dag med et måltid.");
            DateOnly Move(DateOnly date) => date == a ? b : date == b ? a : date;
            updated = original.Values.Select(m => m with {Date = Move(m.Date), LeftoverFrom = m.LeftoverFrom is {} d ? Move(d) : null})
                .ToDictionary(m => (m.Date, m.MealType));
        }
        else
        {
            var excluded = visible.Where(m => m.Type == MealType.Dinner).ToDictionary(m => m.Date, m => m.Id);
            var first = edit.Action == "week" ? start : edit.Date!.Value;
            var meals = await generate(first, edit.Action == "week" ? 7 : 1, excluded, ct);
            foreach (var m in meals) updated[(m.Date, m.MealType)] = m;
        }
        // Keep valid batches; a leftover moved before its cook day becomes an independent dinner.
        MealInput[] Meals(DateOnly from, DateOnly to) => updated.Values.Where(m => m.Date >= from && m.Date <= to)
            .Select(m => m.LeftoverFrom is {} d && (d < from || d >= m.Date || !updated.TryGetValue((d,m.MealType), out var cook) ||
                cook.LeftoverFrom.HasValue || cook.RecipeId != m.RecipeId || cook.Revision != m.Revision) ? m with { LeftoverFrom = null } : m).ToArray();
        foreach (var p in periods)
        {
            var meals = Meals(p.StartDate, p.EndDate);
            var previous = original.Values.Where(m => m.Date >= p.StartDate && m.Date <= p.EndDate).ToHashSet();
            if (!previous.SetEquals(meals))
                await plans.SaveAsync(p.Id, p.Version, new() { StartDate=p.StartDate, EndDate=p.EndDate, Meals=meals }, ct);
        }
        // Fill uncovered stretches even when the displayed week spans multiple published plans.
        for (int i = 0; i < 7; i++)
        {
            var from = start.AddDays(i);
            if (periods.Any(p => p.StartDate <= from && from <= p.EndDate)) continue;
            while (i < 6 && !periods.Any(p => p.StartDate == start.AddDays(i + 1))) i++;
            var to = start.AddDays(i);
            var meals = Meals(from, to);
            if (meals.Length > 0) await plans.SaveAsync(null, default, new() { StartDate=from, EndDate=to, Meals=meals }, ct);
        }
        await tx.CommitAsync(ct);
    }
}

