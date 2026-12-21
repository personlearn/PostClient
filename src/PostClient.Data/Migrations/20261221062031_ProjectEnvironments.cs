using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PostClient.Data.Migrations;

/// <inheritdoc />
public partial class _20261221062031_ProjectEnvironments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "environments_json",
            table: "projects",
            type: "TEXT",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "environments_json",
            table: "projects");
    }
}
