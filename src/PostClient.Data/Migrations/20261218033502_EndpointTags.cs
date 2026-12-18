using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PostClient.Data.Migrations;

/// <inheritdoc />
public partial class _20261218033502_EndpointTags : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "tags",
            table: "endpoints",
            type: "TEXT",
            nullable: false,
            defaultValueSql: "'[]'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "tags",
            table: "endpoints");
    }
}
