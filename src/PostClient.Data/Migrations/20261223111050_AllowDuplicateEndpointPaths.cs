using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PostClient.Data.Migrations;

/// <inheritdoc />
public partial class _20261223111050_AllowDuplicateEndpointPaths : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "idx_endpoints_identity",
            table: "endpoints");

        migrationBuilder.CreateIndex(
            name: "idx_endpoints_identity",
            table: "endpoints",
            columns: new[] { "project_id", "method", "path" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "idx_endpoints_identity",
            table: "endpoints");

        migrationBuilder.CreateIndex(
            name: "idx_endpoints_identity",
            table: "endpoints",
            columns: new[] { "project_id", "method", "path" },
            unique: true);
    }
}
