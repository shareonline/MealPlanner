using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261205093922_InitialPlanner : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Ingredients",
            columns: table => new
            {
                Key = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Ingredients", x => x.Key);
            });

        migrationBuilder.CreateTable(
            name: "MealPlans",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<Guid>(type: "uuid", nullable: false),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MealPlans", x => x.Id);
                table.CheckConstraint("ck_plan_dates", " \"EndDate\" >= \"StartDate\" AND \"EndDate\" - \"StartDate\" < 366 ");
            });

        migrationBuilder.CreateTable(
            name: "Recipes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                LatestNumber = table.Column<int>(type: "integer", nullable: false),
                Version = table.Column<Guid>(type: "uuid", nullable: false),
                Favorite = table.Column<bool>(type: "boolean", nullable: false),
                Rating = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Recipes", x => x.Id);
                table.CheckConstraint("ck_recipe_rating", " \"Rating\" BETWEEN 1 AND 5 ");
            });

        migrationBuilder.CreateTable(
            name: "Settings",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false),
                Version = table.Column<Guid>(type: "uuid", nullable: false),
                TimeZoneId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                WeekStartsOn = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Days = table.Column<int>(type: "integer", nullable: false),
                Servings = table.Column<int>(type: "integer", nullable: false),
                MinCalories = table.Column<int>(type: "integer", nullable: false),
                MaxCalories = table.Column<int>(type: "integer", nullable: false),
                MinProtein = table.Column<int>(type: "integer", nullable: false),
                MaxProtein = table.Column<int>(type: "integer", nullable: false),
                WeekdayMinutes = table.Column<int>(type: "integer", nullable: false),
                WeekendMinutes = table.Column<int>(type: "integer", nullable: false),
                Preferences = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                ScheduleEnabled = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Settings", x => x.Id);
                table.CheckConstraint("ck_household_settings", " \"Id\" = 1 AND \"Days\" BETWEEN 1 AND 31 AND \"Servings\" > 0 AND \"MinCalories\" <= \"MaxCalories\" AND \"MinProtein\" <= \"MaxProtein\" ");
            });

        migrationBuilder.CreateTable(
            name: "GenerationRecord",
            columns: table => new
            {
                MealPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                ScheduledFor = table.Column<DateOnly>(type: "date", nullable: true),
                Source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                GeneratedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GenerationRecord", x => x.MealPlanId);
                table.ForeignKey(
                    name: "FK_GenerationRecord_MealPlans_MealPlanId",
                    column: x => x.MealPlanId,
                    principalTable: "MealPlans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "ShoppingChecks",
            columns: table => new
            {
                MealPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                IngredientKey = table.Column<string>(type: "character varying(160)", nullable: false),
                Unit = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ShoppingChecks", x => new { x.MealPlanId, x.IngredientKey, x.Unit });
                table.ForeignKey(
                    name: "FK_ShoppingChecks_Ingredients_IngredientKey",
                    column: x => x.IngredientKey,
                    principalTable: "Ingredients",
                    principalColumn: "Key",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ShoppingChecks_MealPlans_MealPlanId",
                    column: x => x.MealPlanId,
                    principalTable: "MealPlans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "RecipeImages",
            columns: table => new
            {
                RecipeId = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<Guid>(type: "uuid", nullable: false),
                Full = table.Column<byte[]>(type: "bytea", nullable: false),
                Thumbnail = table.Column<byte[]>(type: "bytea", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecipeImages", x => x.RecipeId);
                table.ForeignKey(
                    name: "FK_RecipeImages_Recipes_RecipeId",
                    column: x => x.RecipeId,
                    principalTable: "Recipes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "RecipeRevisions",
            columns: table => new
            {
                RecipeId = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<int>(type: "integer", nullable: false),
                CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                BaseServings = table.Column<int>(type: "integer", nullable: false),
                PreparationMinutes = table.Column<int>(type: "integer", nullable: false),
                CookingMinutes = table.Column<int>(type: "integer", nullable: false),
                Difficulty = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Tags = table.Column<string[]>(type: "text[]", nullable: false),
                NutritionPerServing_Calories = table.Column<decimal>(type: "numeric", nullable: false),
                NutritionPerServing_CarbohydrateGrams = table.Column<decimal>(type: "numeric", nullable: false),
                NutritionPerServing_FatGrams = table.Column<decimal>(type: "numeric", nullable: false),
                NutritionPerServing_ProteinGrams = table.Column<decimal>(type: "numeric", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecipeRevisions", x => new { x.RecipeId, x.Number });
                table.CheckConstraint("ck_recipe_servings_time", " \"BaseServings\" > 0 AND \"PreparationMinutes\" >= 0 AND \"CookingMinutes\" >= 0 ");
                table.ForeignKey(
                    name: "FK_RecipeRevisions_Recipes_RecipeId",
                    column: x => x.RecipeId,
                    principalTable: "Recipes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "PlannedMeals",
            columns: table => new
            {
                MealPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                Date = table.Column<DateOnly>(type: "date", nullable: false),
                MealType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Servings = table.Column<int>(type: "integer", nullable: false),
                RecipeId = table.Column<Guid>(type: "uuid", nullable: false),
                RecipeNumber = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PlannedMeals", x => new { x.MealPlanId, x.Date, x.MealType });
                table.CheckConstraint("ck_meal_servings", " \"Servings\" > 0 ");
                table.ForeignKey(
                    name: "FK_PlannedMeals_MealPlans_MealPlanId",
                    column: x => x.MealPlanId,
                    principalTable: "MealPlans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_PlannedMeals_RecipeRevisions_RecipeId_RecipeNumber",
                    columns: x => new { x.RecipeId, x.RecipeNumber },
                    principalTable: "RecipeRevisions",
                    principalColumns: new[] { "RecipeId", "Number" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "RecipeIngredient",
            columns: table => new
            {
                RecipeId = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<int>(type: "integer", nullable: false),
                Position = table.Column<int>(type: "integer", nullable: false),
                IngredientKey = table.Column<string>(type: "character varying(160)", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric", nullable: true),
                Unit = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecipeIngredient", x => new { x.RecipeId, x.Number, x.Position });
                table.CheckConstraint("ck_ingredient_quantity", " (\"Unit\" = 'ToTaste' AND \"Quantity\" IS NULL) OR (\"Unit\" <> 'ToTaste' AND \"Quantity\" IS NOT NULL AND \"Quantity\" > 0) ");
                table.ForeignKey(
                    name: "FK_RecipeIngredient_Ingredients_IngredientKey",
                    column: x => x.IngredientKey,
                    principalTable: "Ingredients",
                    principalColumn: "Key",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecipeIngredient_RecipeRevisions_RecipeId_Number",
                    columns: x => new { x.RecipeId, x.Number },
                    principalTable: "RecipeRevisions",
                    principalColumns: new[] { "RecipeId", "Number" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "RecipeStep",
            columns: table => new
            {
                RecipeId = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<int>(type: "integer", nullable: false),
                Position = table.Column<int>(type: "integer", nullable: false),
                Instruction = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecipeStep", x => new { x.RecipeId, x.Number, x.Position });
                table.ForeignKey(
                    name: "FK_RecipeStep_RecipeRevisions_RecipeId_Number",
                    columns: x => new { x.RecipeId, x.Number },
                    principalTable: "RecipeRevisions",
                    principalColumns: new[] { "RecipeId", "Number" },
                    onDelete: ReferentialAction.Cascade);
            });

        // Only a database created by this release gets this bootstrap token.
        // NewInstallationSources consumes it after the historical seed updates have run.
        migrationBuilder.InsertData(
            table: "Settings",
            columns: new[] { "Id", "Days", "MaxCalories", "MaxProtein", "MinCalories", "MinProtein", "Preferences", "ScheduleEnabled", "Servings", "TimeZoneId", "Version", "WeekStartsOn", "WeekdayMinutes", "WeekendMinutes" },
            values: new object[] { 1, 6, 600, 50, 450, 35, "", false, 2, "Europe/Copenhagen", new Guid("8b88b109-0d68-4821-9654-0dd48225563a"), "Saturday", 35, 90 });

        // PostgreSQL arbitrates competing publications, including concurrent requests.
        migrationBuilder.Sql("""
            ALTER TABLE "MealPlans"
              ADD CONSTRAINT ex_published_plan_dates
              EXCLUDE USING gist (daterange("StartDate", "EndDate", '[]') WITH &&)
              WHERE ("Status" = 'Published');
            """);

        migrationBuilder.CreateIndex(
            name: "IX_GenerationRecord_ScheduledFor",
            table: "GenerationRecord",
            column: "ScheduledFor",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MealPlans_Status_StartDate",
            table: "MealPlans",
            columns: new[] { "Status", "StartDate" });

        migrationBuilder.CreateIndex(
            name: "IX_PlannedMeals_Date_MealType",
            table: "PlannedMeals",
            columns: new[] { "Date", "MealType" });

        migrationBuilder.CreateIndex(
            name: "IX_PlannedMeals_RecipeId_RecipeNumber",
            table: "PlannedMeals",
            columns: new[] { "RecipeId", "RecipeNumber" });

        migrationBuilder.CreateIndex(
            name: "IX_RecipeIngredient_IngredientKey",
            table: "RecipeIngredient",
            column: "IngredientKey");

        migrationBuilder.CreateIndex(
            name: "IX_RecipeRevisions_Name",
            table: "RecipeRevisions",
            column: "Name");

        migrationBuilder.CreateIndex(
            name: "IX_ShoppingChecks_IngredientKey",
            table: "ShoppingChecks",
            column: "IngredientKey");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "GenerationRecord");

        migrationBuilder.DropTable(
            name: "PlannedMeals");

        migrationBuilder.DropTable(
            name: "RecipeImages");

        migrationBuilder.DropTable(
            name: "RecipeIngredient");

        migrationBuilder.DropTable(
            name: "RecipeStep");

        migrationBuilder.DropTable(
            name: "Settings");

        migrationBuilder.DropTable(
            name: "ShoppingChecks");

        migrationBuilder.DropTable(
            name: "RecipeRevisions");

        migrationBuilder.DropTable(
            name: "Ingredients");

        migrationBuilder.DropTable(
            name: "MealPlans");

        migrationBuilder.DropTable(
            name: "Recipes");
    }
}
