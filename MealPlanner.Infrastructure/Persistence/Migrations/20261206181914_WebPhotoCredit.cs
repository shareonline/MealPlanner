using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261206181914_WebPhotoCredit : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "CreditName",
            table: "RecipeImages",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "CreditUrl",
            table: "RecipeImages",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "License",
            table: "RecipeImages",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LicenseUrl",
            table: "RecipeImages",
            type: "text",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "CreditName",
            table: "RecipeImages");

        migrationBuilder.DropColumn(
            name: "CreditUrl",
            table: "RecipeImages");

        migrationBuilder.DropColumn(
            name: "License",
            table: "RecipeImages");

        migrationBuilder.DropColumn(
            name: "LicenseUrl",
            table: "RecipeImages");
    }
}
