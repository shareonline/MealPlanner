using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261205203158_KitchenGenerationOptions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ImageModel",
            table: "KitchenConnections",
            type: "text",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<bool>(
            name: "ScheduledAi",
            table: "KitchenConnections",
            type: "boolean",
            nullable: true);

        migrationBuilder.UpdateData(
            table: "KitchenConnections",
            keyColumn: "Id",
            keyValue: 1,
            columns: new[] { "ImageModel", "ScheduledAi" },
            values: new object[] { "", null });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ImageModel",
            table: "KitchenConnections");

        migrationBuilder.DropColumn(
            name: "ScheduledAi",
            table: "KitchenConnections");
    }
}
