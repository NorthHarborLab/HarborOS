-- MistyBerry 本机 CLI 引擎配置表 (os_ai.db)

CREATE TABLE IF NOT EXISTS ai_cli_engines (
    code TEXT PRIMARY KEY,
    display_name TEXT NOT NULL,
    enabled INTEGER NOT NULL DEFAULT 1,
    executable_path TEXT NULL,
    updated_at_ms INTEGER NOT NULL
);

INSERT OR IGNORE INTO ai_cli_engines(code, display_name, enabled, executable_path, updated_at_ms)
VALUES
    ('agy', 'Antigravity CLI', 1, NULL, 0),
    ('codex', 'Codex App Server', 1, NULL, 0);
