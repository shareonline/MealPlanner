using MealPlanner.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MealPlanner.Infrastructure.Persistence;

internal sealed class MealPlanConfiguration : IEntityTypeConfiguration<MealPlan>
{
    public void Configure(EntityTypeBuilder<MealPlan> b)
    {
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Version).IsConcurrencyToken();
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
        b.HasIndex(x => new { x.Status, x.StartDate });
        b.HasMany(x => x.Meals).WithOne().HasForeignKey(x => x.MealPlanId);
        b.HasOne(x => x.Generation).WithOne().HasForeignKey<GenerationRecord>(x => x.MealPlanId);
        b.ToTable(t => t.HasCheckConstraint("ck_plan_dates", """ "EndDate" >= "StartDate" AND "EndDate" - "StartDate" < 366 """));
    }
}

internal sealed class PlannedMealConfiguration : IEntityTypeConfiguration<PlannedMeal>
{
    public void Configure(EntityTypeBuilder<PlannedMeal> b)
    {
        b.HasKey(x => new { x.MealPlanId, x.Date, x.MealType });
        b.HasIndex(x => new { x.Date, x.MealType });
        b.HasOne<PlannedMeal>().WithMany().HasForeignKey(x => new { x.MealPlanId, x.LeftoverFrom, x.MealType })
            .OnDelete(DeleteBehavior.ClientNoAction);
        b.ToTable(t => t.HasCheckConstraint("ck_leftover_source", """ "LeftoverFrom" < "Date" """));
        b.Property(x => x.MealType).HasConversion<string>().HasMaxLength(32);
        b.HasOne(x => x.Revision).WithMany().HasForeignKey(x => new { x.RecipeId, x.RecipeNumber })
            .OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_meal_servings", """ "Servings" > 0 """));
    }
}

internal sealed class GenerationConfiguration : IEntityTypeConfiguration<GenerationRecord>
{
    public void Configure(EntityTypeBuilder<GenerationRecord> b)
    {
        b.HasKey(x => x.MealPlanId);
        b.Property(x => x.Source).HasMaxLength(100);
        b.HasIndex(x => x.ScheduledFor).IsUnique();
    }
}

internal sealed class ShoppingConfiguration : IEntityTypeConfiguration<ShoppingCheck>
{
    public void Configure(EntityTypeBuilder<ShoppingCheck> b)
    {
        b.HasKey(x => new { x.MealPlanId, x.IngredientKey, x.Unit });
        b.HasOne<MealPlan>().WithMany().HasForeignKey(x => x.MealPlanId);
        b.HasOne<Ingredient>().WithMany().HasForeignKey(x => x.IngredientKey).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.Unit).HasConversion<string>().HasMaxLength(32);
    }
}

internal sealed class SettingsConfiguration : IEntityTypeConfiguration<PlannerSettings>
{
    public void Configure(EntityTypeBuilder<PlannerSettings> b)
    {
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Version).IsConcurrencyToken();
        b.Property(x => x.TimeZoneId).HasMaxLength(120);
        b.Property(x => x.WeekStartsOn).HasConversion<string>().HasMaxLength(16);
        b.Property(x => x.Preferences).HasMaxLength(2000);
        b.Property(x => x.ProteinWeights).HasDefaultValue(new[] { 30, 20, 20, 15, 15 });
        b.ToTable(t => t.HasCheckConstraint("ck_household_settings", """ "Id" = 1 AND "Days" BETWEEN 1 AND 31 AND "Servings" > 0 AND "MinCalories" <= "MaxCalories" AND "MinProtein" <= "MaxProtein" """));
        b.HasData(new PlannerSettings { Version = Guid.Parse("38b33db3-55a4-4c3f-ad9c-074b520c1067") });
    }
}
