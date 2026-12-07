using MealPlanner.Application;
using MealPlanner.Domain;
using MealPlanner.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.Infrastructure.Planning;

public sealed class SettingsService(PlannerDbContext db, TimeProvider clock)
{
    public Task<PlannerSettings> ReadAsync(CancellationToken ct) => db.Settings.AsNoTracking().SingleAsync(ct);

    public DateOnly Today(PlannerSettings settings) => DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZoneId)).DateTime);

    public async Task<DateOnly> TodayAsync(CancellationToken ct) => Today(await ReadAsync(ct));

    public async Task<PlannerSettings> SetProteinWeightsAsync(Guid version, int[] weights, CancellationToken ct)
    {
        if (weights.Length != ProteinMix.Groups.Length || weights.Any(w => w is < 0 or > 100) || weights.Sum() != 100)
            throw PlannerException.Invalid("Protein percentages must total 100.");
        var settings = await db.Settings.SingleAsync(ct);
        if (settings.Version != version) throw PlannerException.Conflict("Preferences changed. Reopen settings and try again.");
        settings.ProteinWeights = weights;
        settings.Version = Guid.NewGuid();
        await db.SaveChangesAsync(ct);
        return settings;
    }

    public async Task<PlannerSettings> UpdateAsync(Guid version, SettingsInput input, CancellationToken ct)
    {
        var settings = await db.Settings.SingleAsync(ct);
        if (settings.Version != version) throw PlannerException.Conflict("The preferences changed. Reload their version.");
        settings.Version = Guid.NewGuid();
        settings.TimeZoneId = input.TimeZoneId;
        settings.WeekStartsOn = input.WeekStartsOn;
        settings.Days = input.Days;
        settings.Servings = input.Servings;
        settings.MinCalories = input.MinCalories;
        settings.MaxCalories = input.MaxCalories;
        settings.MinProtein = input.MinProtein;
        settings.MaxProtein = input.MaxProtein;
        settings.WeekdayMinutes = input.WeekdayMinutes;
        settings.WeekendMinutes = input.WeekendMinutes;
        settings.Preferences = input.Preferences.Trim();
        if (input.RecipeSources != null || input.DisabledRecipeSources != null)
        {
            var sources = input.RecipeSources ?? settings.RecipeSources;
            var disabled = input.DisabledRecipeSources ?? settings.DisabledRecipeSources;
            if (sources.Any(host => !RecipeCredit.ValidHost(host)) || sources.Distinct().Count() != sources.Length ||
                PlannerSettings.BuiltInSources.Except(sources).Any() || disabled.Except(sources).Any())
                throw PlannerException.Invalid("Brug unikke offentlige domæner. Indbyggede kilder kan deaktiveres.");
            settings.RecipeSources = sources;
            settings.DisabledRecipeSources = disabled.Distinct().ToArray();
        }
        settings.RyeBreadDays = input.RyeBreadDays;
        settings.PreferredIngredients = input.PreferredIngredients.Select(i => i.Trim().ToLowerInvariant()).Distinct().ToArray();
        static string[] Names(string[] entries) => entries.Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (input.AvoidedIngredients != null) settings.AvoidedIngredients = Names(input.AvoidedIngredients);
        if (input.LessOftenIngredients != null) settings.LessOftenIngredients = Names(input.LessOftenIngredients);
        if (input.AvoidedRecipes != null) settings.AvoidedRecipes = Names(input.AvoidedRecipes);
        if (input.SameSourcePhotosOnly is bool sameSource) settings.SameSourcePhotosOnly = sameSource;
        settings.ScheduleEnabled = input.ScheduleEnabled;
        await db.SaveChangesAsync(ct);
        return settings;
    }
}
