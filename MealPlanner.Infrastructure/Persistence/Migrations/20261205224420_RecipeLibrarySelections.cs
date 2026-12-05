using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261205224420_RecipeLibrarySelections : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsStandard",
            table: "Recipes",
            type: "boolean",
            nullable: false,
            defaultValue: true);

        migrationBuilder.AddColumn<string>(
            name: "SourceSlug",
            table: "Recipes",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Recipes_SourceSlug",
            table: "Recipes",
            column: "SourceSlug",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Recipes_SourceSlug",
            table: "Recipes");

        migrationBuilder.DropColumn(
            name: "IsStandard",
            table: "Recipes");

        migrationBuilder.DropColumn(
            name: "SourceSlug",
            table: "Recipes");
    }
}
