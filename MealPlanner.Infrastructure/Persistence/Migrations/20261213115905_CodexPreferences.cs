using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261213115905_CodexPreferences : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "CodexEffort",
            table: "KitchenConnections",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "CodexModel",
            table: "KitchenConnections",
            type: "text",
            nullable: true);

        migrationBuilder.UpdateData(
            table: "KitchenConnections",
            keyColumn: "Id",
            keyValue: 1,
            columns: new[] { "CodexEffort", "CodexModel" },
            values: new object[] { null, null });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "CodexEffort",
            table: "KitchenConnections");

        migrationBuilder.DropColumn(
            name: "CodexModel",
            table: "KitchenConnections");
    }
}
