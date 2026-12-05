using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261205154750_HouseholdProteinMix : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int[]>(
            name: "ProteinWeights",
            table: "Settings",
            type: "integer[]",
            nullable: false,
            defaultValue: new[] { 30, 20, 20, 15, 15 });

        migrationBuilder.UpdateData(
            table: "Settings",
            keyColumn: "Id",
            keyValue: 1,
            column: "ProteinWeights",
            value: new[] { 30, 20, 20, 15, 15 });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ProteinWeights",
            table: "Settings");
    }
}
