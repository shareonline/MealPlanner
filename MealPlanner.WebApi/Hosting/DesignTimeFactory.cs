using MealPlanner.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MealPlanner.WebApi.Hosting;

public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<PlannerDbContext>
{
    public PlannerDbContext CreateDbContext(string[] args)
    {
        var config = new ConfigurationBuilder().AddEnvironmentVariables().AddCommandLine(args).Build();
        var connection = config.GetConnectionString("MealPlanner") ?? "Host=localhost;Database=mealplanner";
        return new PlannerDbContext(new DbContextOptionsBuilder<PlannerDbContext>().UseNpgsql(connection).Options);
    }
}
