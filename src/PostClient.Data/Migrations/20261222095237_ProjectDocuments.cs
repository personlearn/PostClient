using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PostClient.Data.Migrations;

/// <inheritdoc />
public partial class _20261222095237_ProjectDocuments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "can_edit_documents",
            table: "user_projects",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "can_view_documents",
            table: "user_projects",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "project_documents",
            columns: table => new
            {
                id = table.Column<string>(type: "TEXT", nullable: false),
                project_id = table.Column<string>(type: "TEXT", nullable: false),
                title = table.Column<string>(type: "TEXT", nullable: false),
                document_type = table.Column<string>(type: "TEXT", nullable: false),
                content = table.Column<string>(type: "TEXT", nullable: false),
                tags = table.Column<string>(type: "TEXT", nullable: false),
                is_pinned = table.Column<bool>(type: "INTEGER", nullable: false),
                version = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 1),
                created_at = table.Column<string>(type: "TEXT", nullable: false),
                updated_at = table.Column<string>(type: "TEXT", nullable: false),
                created_by = table.Column<string>(type: "TEXT", nullable: true),
                updated_by = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_project_documents", x => x.id);
                table.ForeignKey(
                    name: "FK_project_documents_projects_project_id",
                    column: x => x.project_id,
                    principalTable: "projects",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "project_document_revisions",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                document_id = table.Column<string>(type: "TEXT", nullable: false),
                version = table.Column<int>(type: "INTEGER", nullable: false),
                title = table.Column<string>(type: "TEXT", nullable: false),
                document_type = table.Column<string>(type: "TEXT", nullable: false),
                content = table.Column<string>(type: "TEXT", nullable: false),
                tags = table.Column<string>(type: "TEXT", nullable: false),
                is_pinned = table.Column<bool>(type: "INTEGER", nullable: false),
                change_note = table.Column<string>(type: "TEXT", nullable: true),
                changed_by = table.Column<string>(type: "TEXT", nullable: true),
                created_at = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_project_document_revisions", x => x.id);
                table.ForeignKey(
                    name: "FK_project_document_revisions_project_documents_document_id",
                    column: x => x.document_id,
                    principalTable: "project_documents",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "idx_document_revisions_document",
            table: "project_document_revisions",
            columns: new[] { "document_id", "version" });

        migrationBuilder.CreateIndex(
            name: "idx_documents_project_pinned",
            table: "project_documents",
            columns: new[] { "project_id", "is_pinned", "updated_at" });

        migrationBuilder.CreateIndex(
            name: "idx_documents_project_updated",
            table: "project_documents",
            columns: new[] { "project_id", "updated_at" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "project_document_revisions");

        migrationBuilder.DropTable(
            name: "project_documents");

        migrationBuilder.DropColumn(
            name: "can_edit_documents",
            table: "user_projects");

        migrationBuilder.DropColumn(
            name: "can_view_documents",
            table: "user_projects");
    }
}
