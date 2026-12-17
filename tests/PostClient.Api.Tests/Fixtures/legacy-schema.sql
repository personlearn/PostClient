CREATE TABLE IF NOT EXISTS users (
          id TEXT PRIMARY KEY,
          username TEXT NOT NULL UNIQUE COLLATE NOCASE,
          password_hash TEXT NOT NULL,
          role TEXT NOT NULL CHECK(role IN ('admin', 'user')),
          enabled INTEGER NOT NULL DEFAULT 1,
          token_version TEXT NOT NULL,
          created_at TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS auth_settings (
          key TEXT PRIMARY KEY,
          value TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS projects (
          id TEXT PRIMARY KEY,
          key TEXT NOT NULL UNIQUE COLLATE NOCASE,
          name TEXT NOT NULL,
          description TEXT,
          base_url TEXT,
          created_at TEXT NOT NULL,
          updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS user_projects (
          user_id TEXT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
          project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
          PRIMARY KEY(user_id, project_id)
        );

        CREATE TABLE IF NOT EXISTS endpoints (
          id TEXT PRIMARY KEY,
          project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
          name TEXT NOT NULL,
          method TEXT NOT NULL,
          path TEXT NOT NULL,
          tag TEXT,
          summary TEXT,
          description TEXT,
          status TEXT NOT NULL DEFAULT 'active',
          request_json TEXT NOT NULL DEFAULT '{}',
          responses_json TEXT NOT NULL DEFAULT '[]',
          sort_order INTEGER NOT NULL DEFAULT 0,
          version INTEGER NOT NULL DEFAULT 1,
          created_at TEXT NOT NULL,
          updated_at TEXT NOT NULL,
          UNIQUE(project_id, method, path)
        );
        CREATE INDEX IF NOT EXISTS idx_endpoints_project_tag ON endpoints(project_id, tag);
        CREATE INDEX IF NOT EXISTS idx_endpoints_project_sort ON endpoints(project_id, sort_order);

        CREATE TABLE IF NOT EXISTS endpoint_revisions (
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          endpoint_id TEXT NOT NULL REFERENCES endpoints(id) ON DELETE CASCADE,
          version INTEGER NOT NULL,
          snapshot_json TEXT NOT NULL,
          created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS idx_revisions_endpoint ON endpoint_revisions(endpoint_id, version);
