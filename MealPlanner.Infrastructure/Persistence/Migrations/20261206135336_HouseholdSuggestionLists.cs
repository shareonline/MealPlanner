using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261206135336_HouseholdSuggestionLists : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string[]>(
            name: "AvoidedIngredients",
            table: "Settings",
            type: "text[]",
            nullable: false,
            defaultValue: new string[0]);

        migrationBuilder.AddColumn<string[]>(
            name: "AvoidedRecipes",
            table: "Settings",
            type: "text[]",
            nullable: false,
            defaultValue: new string[0]);

        migrationBuilder.AddColumn<string[]>(
            name: "LessOftenIngredients",
            table: "Settings",
            type: "text[]",
            nullable: false,
            defaultValue: new string[0]);

        migrationBuilder.UpdateData(
            table: "Settings",
            keyColumn: "Id",
            keyValue: 1,
            columns: new[] { "AvoidedIngredients", "AvoidedRecipes", "LessOftenIngredients" },
            values: new object[] { new string[0], new string[0], new string[0] });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "AvoidedIngredients",
            table: "Settings");

        migrationBuilder.DropColumn(
            name: "AvoidedRecipes",
            table: "Settings");

        migrationBuilder.DropColumn(
            name: "LessOftenIngredients",
            table: "Settings");
    }
}
