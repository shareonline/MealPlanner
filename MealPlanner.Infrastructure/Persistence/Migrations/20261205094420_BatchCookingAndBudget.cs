using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261205094420_BatchCookingAndBudget : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string[]>(
            name: "PreferredIngredients",
            table: "Settings",
            type: "text[]",
            nullable: false,
            defaultValue: new string[0]);

        migrationBuilder.AddColumn<int>(
            name: "RyeBreadDays",
            table: "Settings",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<decimal>(
            name: "EstimatedCostDkkPerServing",
            table: "RecipeRevisions",
            type: "numeric",
            nullable: true);

        migrationBuilder.AddColumn<int[]>(
            name: "SeasonMonths",
            table: "RecipeRevisions",
            type: "integer[]",
            nullable: false,
            defaultValue: new int[0]);

        migrationBuilder.AddColumn<DateOnly>(
            name: "LeftoverFrom",
            table: "PlannedMeals",
            type: "date",
            nullable: true);

        migrationBuilder.UpdateData(
            table: "Settings",
            keyColumn: "Id",
            keyValue: 1,
            columns: new[] { "PreferredIngredients", "RyeBreadDays" },
            values: new object[] { new string[0], 1 });

        migrationBuilder.CreateIndex(
            name: "IX_PlannedMeals_MealPlanId_LeftoverFrom_MealType",
            table: "PlannedMeals",
            columns: new[] { "MealPlanId", "LeftoverFrom", "MealType" });

        migrationBuilder.AddCheckConstraint(
            name: "ck_leftover_source",
            table: "PlannedMeals",
            sql: " \"LeftoverFrom\" < \"Date\" ");

        migrationBuilder.AddForeignKey(
            name: "FK_PlannedMeals_PlannedMeals_MealPlanId_LeftoverFrom_MealType",
            table: "PlannedMeals",
            columns: new[] { "MealPlanId", "LeftoverFrom", "MealType" },
            principalTable: "PlannedMeals",
            principalColumns: new[] { "MealPlanId", "Date", "MealType" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_PlannedMeals_PlannedMeals_MealPlanId_LeftoverFrom_MealType",
            table: "PlannedMeals");

        migrationBuilder.DropIndex(
            name: "IX_PlannedMeals_MealPlanId_LeftoverFrom_MealType",
            table: "PlannedMeals");

        migrationBuilder.DropCheckConstraint(
            name: "ck_leftover_source",
            table: "PlannedMeals");

        migrationBuilder.DropColumn(
            name: "PreferredIngredients",
            table: "Settings");

        migrationBuilder.DropColumn(
            name: "RyeBreadDays",
            table: "Settings");

        migrationBuilder.DropColumn(
            name: "EstimatedCostDkkPerServing",
            table: "RecipeRevisions");

        migrationBuilder.DropColumn(
            name: "SeasonMonths",
            table: "RecipeRevisions");

        migrationBuilder.DropColumn(
            name: "LeftoverFrom",
            table: "PlannedMeals");
    }
}
