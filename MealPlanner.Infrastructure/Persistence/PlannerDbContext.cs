using MealPlanner.Domain;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.Infrastructure.Persistence;

public sealed class DinnerHistory
{
    public DateOnly Date { get; set; }
    public Guid[] RecipeIds { get; set; } = [];
}

public sealed class PlannerDbContext(DbContextOptions<PlannerDbContext> options) : DbContext(options)
{
    public DbSet<DinnerHistory> DinnerHistories => Set<DinnerHistory>();
    public DbSet<Recipe> Recipes => Set<Recipe>();
    public DbSet<RecipeRevision> RecipeRevisions => Set<RecipeRevision>();
    public DbSet<Ingredient> Ingredients => Set<Ingredient>();
    public DbSet<RecipeImage> RecipeImages => Set<RecipeImage>();
    public DbSet<MealPlan> MealPlans => Set<MealPlan>();
    public DbSet<PlannedMeal> PlannedMeals => Set<PlannedMeal>();
    public DbSet<ShoppingCheck> ShoppingChecks => Set<ShoppingCheck>();
    public DbSet<PlannerSettings> Settings => Set<PlannerSettings>();
    public DbSet<KitchenConnection> KitchenConnections => Set<KitchenConnection>();
    public DbSet<KitchenMember> KitchenMembers => Set<KitchenMember>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.ApplyConfigurationsFromAssembly(typeof(PlannerDbContext).Assembly);
        model.Entity<DinnerHistory>().HasKey(h => h.Date);
        var connection = model.Entity<KitchenConnection>();
        connection.Property(c => c.Id).ValueGeneratedNever();
        connection.Property(c => c.Version).IsConcurrencyToken();
        connection.HasData(new KitchenConnection { Version = Guid.Parse("7d68133a-fd34-42c6-be94-471e67c34cc5") });
        model.Entity<KitchenMember>().HasIndex(m => m.TokenHash).IsUnique();
    }
}
