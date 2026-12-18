using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PostClient.Data.Migrations;

/// <inheritdoc />
public partial class _20261218031713_EndpointEditPermission : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "can_edit",
            table: "user_projects",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "can_edit",
            table: "user_projects");
    }
}
