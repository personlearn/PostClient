using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PostClient.Data.Migrations;

/// <inheritdoc />
public partial class _20261218064717_EndpointRevisionNotes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "change_note",
            table: "endpoint_revisions",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "changed_by",
            table: "endpoint_revisions",
            type: "TEXT",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "change_note",
            table: "endpoint_revisions");

        migrationBuilder.DropColumn(
            name: "changed_by",
            table: "endpoint_revisions");
    }
}
