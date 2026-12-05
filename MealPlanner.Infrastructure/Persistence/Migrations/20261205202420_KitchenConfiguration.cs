using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261205202420_KitchenConfiguration : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "KitchenConnections",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false),
                Version = table.Column<Guid>(type: "uuid", nullable: false),
                Provider = table.Column<string>(type: "text", nullable: false),
                Model = table.Column<string>(type: "text", nullable: false),
                Endpoint = table.Column<string>(type: "text", nullable: false),
                ProtectedKey = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_KitchenConnections", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "KitchenMembers",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false),
                Role = table.Column<string>(type: "text", nullable: false),
                TokenHash = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_KitchenMembers", x => x.Id);
            });

        migrationBuilder.InsertData(
            table: "KitchenConnections",
            columns: new[] { "Id", "Endpoint", "Model", "ProtectedKey", "Provider", "Version" },
            values: new object[] { 1, "", "", null, "environment", new Guid("7d68133a-fd34-42c6-be94-471e67c34cc5") });

        migrationBuilder.CreateIndex(
            name: "IX_KitchenMembers_TokenHash",
            table: "KitchenMembers",
            column: "TokenHash",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "KitchenConnections");

        migrationBuilder.DropTable(
            name: "KitchenMembers");
    }
}
