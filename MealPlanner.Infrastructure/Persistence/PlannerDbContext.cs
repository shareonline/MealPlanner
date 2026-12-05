using MealPlanner.Domain;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.Infrastructure.Persistence;

public sealed class PlannerDbContext(DbContextOptions<PlannerDbContext> options) : DbContext(options)
{
    public DbSet<Recipe> Recipes => Set<Recipe>();
    public DbSet<RecipeRevision> RecipeRevisions => Set<RecipeRevision>();
    public DbSet<Ingredient> Ingredients => Set<Ingredient>();
    public DbSet<RecipeImage> RecipeImages => Set<RecipeImage>();
    public DbSet<MealPlan> MealPlans => Set<MealPlan>();
    public DbSet<PlannedMeal> PlannedMeals => Set<PlannedMeal>();
    public DbSet<ShoppingCheck> ShoppingChecks => Set<ShoppingCheck>();
    public DbSet<PlannerSettings> Settings => Set<PlannerSettings>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.ApplyConfigurationsFromAssembly(typeof(PlannerDbContext).Assembly);
    }
}
