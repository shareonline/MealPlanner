using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261206113522_RecipeAdaptationNotes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "AdaptationNotes",
            table: "RecipeRevisions",
            type: "character varying(2000)",
            maxLength: 2000,
            nullable: true);

        // The published Food Hero recipe lists 20 minutes of prep and 30 minutes of cooking.
        // https://foodhero.org/recipes/white-chicken-chili
        migrationBuilder.Sql("""
            UPDATE "RecipeRevisions" AS revision
            SET "AdaptationNotes" = 'Forberedelsestiden er ændret fra 20 til 15 minutter og tilberedningstiden fra 30 til 40 minutter.'
            FROM "Recipes" AS recipe
            WHERE recipe."Id" = revision."RecipeId"
              AND recipe."SourceSlug" = 'white-chicken-chili'
              AND revision."Name" = 'Hvid kyllingechili med hvide bønner'
              AND revision."PreparationMinutes" = 15 AND revision."CookingMinutes" = 40
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "AdaptationNotes",
            table: "RecipeRevisions");
    }
}
