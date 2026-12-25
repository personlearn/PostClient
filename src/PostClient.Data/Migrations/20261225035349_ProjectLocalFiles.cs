using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PostClient.Data.Migrations;

/// <inheritdoc />
public partial class _20261225035349_ProjectLocalFiles : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "project_local_files",
            columns: table => new
            {
                id = table.Column<string>(type: "TEXT", nullable: false),
                project_id = table.Column<string>(type: "TEXT", nullable: false),
                name = table.Column<string>(type: "TEXT", nullable: false),
                file_name = table.Column<string>(type: "TEXT", nullable: false),
                mime_type = table.Column<string>(type: "TEXT", nullable: true),
                extension = table.Column<string>(type: "TEXT", nullable: true),
                size = table.Column<long>(type: "INTEGER", nullable: false),
                modified_at = table.Column<string>(type: "TEXT", nullable: true),
                tags = table.Column<string>(type: "TEXT", nullable: false),
                is_pinned = table.Column<bool>(type: "INTEGER", nullable: false),
                version = table.Column<int>(type: "INTEGER", nullable: false),
                created_at = table.Column<string>(type: "TEXT", nullable: false),
                updated_at = table.Column<string>(type: "TEXT", nullable: false),
                created_by = table.Column<string>(type: "TEXT", nullable: true),
                updated_by = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_project_local_files", x => x.id);
                table.ForeignKey(
                    name: "FK_project_local_files_projects_project_id",
                    column: x => x.project_id,
                    principalTable: "projects",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "idx_project_local_files_project_updated",
            table: "project_local_files",
            columns: new[] { "project_id", "updated_at" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "project_local_files");
    }
}
