using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261207170450_OrderedRecipeSources : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string[]>(
            name: "DisabledRecipeSources",
            table: "Settings",
            type: "text[]",
            nullable: false,
            defaultValue: new string[0]);

        migrationBuilder.AddColumn<string[]>(
            name: "RecipeSources",
            table: "Settings",
            type: "text[]",
            nullable: false,
            defaultValue: new string[0]);

        migrationBuilder.UpdateData(
            table: "Settings",
            keyColumn: "Id",
            keyValue: 1,
            columns: new[] { "DisabledRecipeSources", "RecipeSources" },
            values: new object[] { new string[0], new[] { "mummum.dk", "foodhero.org", "makebetterfood.com" } });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "DisabledRecipeSources",
            table: "Settings");

        migrationBuilder.DropColumn(
            name: "RecipeSources",
            table: "Settings");
    }
}
