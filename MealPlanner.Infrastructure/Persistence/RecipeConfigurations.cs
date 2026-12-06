using MealPlanner.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MealPlanner.Infrastructure.Persistence;

internal sealed class RecipeConfiguration : IEntityTypeConfiguration<Recipe>
{
    public void Configure(EntityTypeBuilder<Recipe> b)
    {
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Version).IsConcurrencyToken();
        b.Property(x => x.IsStandard).HasDefaultValue(true);
        b.Property(x => x.SourceSlug).HasMaxLength(200);
        b.HasIndex(x => x.SourceSlug).IsUnique();
        b.HasMany(x => x.Revisions).WithOne(x => x.Recipe).HasForeignKey(x => x.RecipeId);
        b.HasOne(x => x.Image).WithOne().HasForeignKey<RecipeImage>(x => x.RecipeId);
        b.ToTable(t => t.HasCheckConstraint("ck_recipe_rating", """ "Rating" BETWEEN 1 AND 5 """));
    }
}

internal sealed class RecipeRevisionConfiguration : IEntityTypeConfiguration<RecipeRevision>
{
    public void Configure(EntityTypeBuilder<RecipeRevision> b)
    {
        b.HasKey(x => new { x.RecipeId, x.Number });
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.Description).HasMaxLength(2000);
        b.Property(x => x.AdaptationNotes).HasMaxLength(2000);
        b.Property(x => x.Difficulty).HasConversion<string>().HasMaxLength(32);
        b.HasIndex(x => x.Name);
        b.ComplexProperty(x => x.NutritionPerServing);
        b.HasMany(x => x.Ingredients).WithOne().HasForeignKey(x => new { x.RecipeId, x.Number });
        b.HasMany(x => x.Steps).WithOne().HasForeignKey(x => new { x.RecipeId, x.Number });
        b.ToTable(t => t.HasCheckConstraint("ck_recipe_servings_time",
            """ "BaseServings" > 0 AND "PreparationMinutes" >= 0 AND "CookingMinutes" >= 0 """));
    }
}

internal sealed class IngredientConfiguration : IEntityTypeConfiguration<Ingredient>
{
    public void Configure(EntityTypeBuilder<Ingredient> b)
    {
        b.HasKey(x => x.Key);
        b.Property(x => x.Key).HasMaxLength(160);
        b.Property(x => x.Name).HasMaxLength(160);
    }
}

internal sealed class RecipeIngredientConfiguration : IEntityTypeConfiguration<RecipeIngredient>
{
    public void Configure(EntityTypeBuilder<RecipeIngredient> b)
    {
        b.HasKey(x => new { x.RecipeId, x.Number, x.Position });
        b.HasOne(x => x.Ingredient).WithMany().HasForeignKey(x => x.IngredientKey).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.Unit).HasConversion<string>().HasMaxLength(32);
        b.Property(x => x.Note).HasMaxLength(500);
        b.ToTable(t => t.HasCheckConstraint("ck_ingredient_quantity",
            """ ("Unit" = 'ToTaste' AND "Quantity" IS NULL) OR ("Unit" <> 'ToTaste' AND "Quantity" IS NOT NULL AND "Quantity" > 0) """));
    }
}

internal sealed class RecipeStepConfiguration : IEntityTypeConfiguration<RecipeStep>
{
    public void Configure(EntityTypeBuilder<RecipeStep> b)
    {
        b.HasKey(x => new { x.RecipeId, x.Number, x.Position });
        b.Property(x => x.Instruction).HasMaxLength(4000);
    }
}

internal sealed class RecipeImageConfiguration : IEntityTypeConfiguration<RecipeImage>
{
    public void Configure(EntityTypeBuilder<RecipeImage> b) => b.HasKey(x => x.RecipeId);
}
