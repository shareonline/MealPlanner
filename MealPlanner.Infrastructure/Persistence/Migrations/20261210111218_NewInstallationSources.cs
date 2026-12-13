using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261210111218_NewInstallationSources : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Previously installed households never received the new bootstrap token,
        // even if they still use the original source order and have never saved settings.
        migrationBuilder.Sql("""
            UPDATE "Settings"
            SET "RecipeSources" = ARRAY['mummum.dk', 'arla.dk', 'foodhero.org', 'makebetterfood.com'],
                "Version" = '38b33db3-55a4-4c3f-ad9c-074b520c1067'
            WHERE "Id" = 1 AND "Version" = '8b88b109-0d68-4821-9654-0dd48225563a';
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Source preferences belong to the household after installation.
    }
}
