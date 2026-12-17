using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PostClient.Data.Migrations;

/// <inheritdoc />
public partial class _20261217063201_InitialSchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The first EF migration also adopts databases created by the previous SQL implementation.
        // Only this baseline is idempotent; later migrations use normal EF schema operations.
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS "auth_settings" (
                "key" TEXT NOT NULL CONSTRAINT "PK_auth_settings" PRIMARY KEY,
                "value" TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS "projects" (
                "id" TEXT NOT NULL CONSTRAINT "PK_projects" PRIMARY KEY,
                "key" TEXT COLLATE "NOCASE" NOT NULL,
                "name" TEXT NOT NULL,
                "description" TEXT NULL,
                "base_url" TEXT NULL,
                "created_at" TEXT NOT NULL,
                "updated_at" TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS "users" (
                "id" TEXT NOT NULL CONSTRAINT "PK_users" PRIMARY KEY,
                "username" TEXT COLLATE "NOCASE" NOT NULL,
                "role" TEXT NOT NULL,
                "enabled" INTEGER NOT NULL DEFAULT 1,
                "created_at" TEXT NOT NULL,
                "password_hash" TEXT NOT NULL,
                "token_version" TEXT NOT NULL,
                CONSTRAINT "ck_users_role" CHECK (role IN ('admin', 'user'))
            );

            CREATE TABLE IF NOT EXISTS "endpoints" (
                "id" TEXT NOT NULL CONSTRAINT "PK_endpoints" PRIMARY KEY,
                "description" TEXT NULL,
                "request_json" TEXT NOT NULL,
                "responses_json" TEXT NOT NULL,
                "project_id" TEXT NOT NULL,
                "name" TEXT NOT NULL,
                "method" TEXT NOT NULL,
                "path" TEXT NOT NULL,
                "tag" TEXT NULL,
                "summary" TEXT NULL,
                "status" TEXT NOT NULL DEFAULT 'active',
                "sort_order" INTEGER NOT NULL DEFAULT 0,
                "version" INTEGER NOT NULL DEFAULT 1,
                "created_at" TEXT NOT NULL,
                "updated_at" TEXT NOT NULL,
                CONSTRAINT "FK_endpoints_projects_project_id" FOREIGN KEY ("project_id") REFERENCES "projects" ("id") ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS "user_projects" (
                "user_id" TEXT NOT NULL,
                "project_id" TEXT NOT NULL,
                CONSTRAINT "PK_user_projects" PRIMARY KEY ("user_id", "project_id"),
                CONSTRAINT "FK_user_projects_projects_project_id" FOREIGN KEY ("project_id") REFERENCES "projects" ("id") ON DELETE CASCADE,
                CONSTRAINT "FK_user_projects_users_user_id" FOREIGN KEY ("user_id") REFERENCES "users" ("id") ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS "endpoint_revisions" (
                "id" INTEGER NOT NULL CONSTRAINT "PK_endpoint_revisions" PRIMARY KEY AUTOINCREMENT,
                "endpoint_id" TEXT NOT NULL,
                "version" INTEGER NOT NULL,
                "snapshot_json" TEXT NOT NULL,
                "created_at" TEXT NOT NULL,
                CONSTRAINT "FK_endpoint_revisions_endpoints_endpoint_id" FOREIGN KEY ("endpoint_id") REFERENCES "endpoints" ("id") ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS "idx_revisions_endpoint" ON "endpoint_revisions" ("endpoint_id", "version");

            CREATE UNIQUE INDEX IF NOT EXISTS "idx_endpoints_identity" ON "endpoints" ("project_id", "method", "path");

            CREATE INDEX IF NOT EXISTS "idx_endpoints_project_sort" ON "endpoints" ("project_id", "sort_order");

            CREATE INDEX IF NOT EXISTS "idx_endpoints_project_tag" ON "endpoints" ("project_id", "tag");

            CREATE UNIQUE INDEX IF NOT EXISTS "idx_projects_key" ON "projects" ("key");

            CREATE INDEX IF NOT EXISTS "IX_user_projects_project_id" ON "user_projects" ("project_id");

            CREATE UNIQUE INDEX IF NOT EXISTS "idx_users_username" ON "users" ("username");
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "auth_settings");

        migrationBuilder.DropTable(
            name: "endpoint_revisions");

        migrationBuilder.DropTable(
            name: "user_projects");

        migrationBuilder.DropTable(
            name: "endpoints");

        migrationBuilder.DropTable(
            name: "users");

        migrationBuilder.DropTable(
            name: "projects");
    }
}
