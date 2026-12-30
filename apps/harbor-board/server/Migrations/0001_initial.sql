CREATE TABLE IF NOT EXISTS board_workspaces (
    id TEXT NOT NULL PRIMARY KEY,
    account_id INTEGER NOT NULL,
    name TEXT NOT NULL,
    description TEXT NOT NULL DEFAULT '',
    status TEXT NOT NULL DEFAULT 'active',
    is_default INTEGER NOT NULL DEFAULT 0,
    tags_json TEXT NOT NULL DEFAULT '[]',
    linked_path TEXT,
    linked_url TEXT,
    created_by TEXT NOT NULL,
    updated_by TEXT NOT NULL,
    revision INTEGER NOT NULL DEFAULT 1,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_board_workspaces_account
    ON board_workspaces(account_id, is_default DESC, updated_at_ms DESC);

CREATE TABLE IF NOT EXISTS board_sections (
    id TEXT NOT NULL PRIMARY KEY,
    account_id INTEGER NOT NULL,
    workspace_id TEXT NOT NULL REFERENCES board_workspaces(id) ON DELETE CASCADE,
    name TEXT NOT NULL,
    bound_status TEXT,
    color TEXT NOT NULL DEFAULT 'neutral',
    x REAL NOT NULL,
    y REAL NOT NULL,
    width REAL NOT NULL,
    height REAL NOT NULL,
    sort_order INTEGER NOT NULL DEFAULT 0,
    revision INTEGER NOT NULL DEFAULT 1,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_board_sections_workspace
    ON board_sections(account_id, workspace_id, sort_order ASC, created_at_ms ASC);

CREATE TABLE IF NOT EXISTS board_tasks (
    id TEXT NOT NULL PRIMARY KEY,
    account_id INTEGER NOT NULL,
    workspace_id TEXT NOT NULL REFERENCES board_workspaces(id) ON DELETE CASCADE,
    section_id TEXT REFERENCES board_sections(id) ON DELETE SET NULL,
    title TEXT NOT NULL,
    description TEXT NOT NULL DEFAULT '',
    status TEXT NOT NULL DEFAULT 'todo',
    priority TEXT NOT NULL DEFAULT 'medium',
    tags_json TEXT NOT NULL DEFAULT '[]',
    checklist_json TEXT NOT NULL DEFAULT '[]',
    x REAL NOT NULL,
    y REAL NOT NULL,
    width REAL NOT NULL DEFAULT 280,
    height REAL NOT NULL DEFAULT 168,
    color TEXT NOT NULL DEFAULT 'neutral',
    start_at_ms INTEGER,
    due_at_ms INTEGER,
    remind_at_ms INTEGER,
    reminder_fired_at_ms INTEGER,
    estimated_minutes INTEGER,
    completed_at_ms INTEGER,
    linked_path TEXT,
    linked_url TEXT,
    created_by TEXT NOT NULL,
    updated_by TEXT NOT NULL,
    revision INTEGER NOT NULL DEFAULT 1,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_board_tasks_workspace
    ON board_tasks(account_id, workspace_id, updated_at_ms DESC);

CREATE INDEX IF NOT EXISTS idx_board_tasks_remind
    ON board_tasks(remind_at_ms)
    WHERE remind_at_ms IS NOT NULL AND reminder_fired_at_ms IS NULL;

CREATE TABLE IF NOT EXISTS board_task_images (
    id TEXT NOT NULL PRIMARY KEY,
    account_id INTEGER NOT NULL,
    workspace_id TEXT NOT NULL REFERENCES board_workspaces(id) ON DELETE CASCADE,
    task_id TEXT NOT NULL REFERENCES board_tasks(id) ON DELETE CASCADE,
    file_name TEXT NOT NULL,
    mime_type TEXT NOT NULL,
    size_bytes INTEGER NOT NULL,
    width INTEGER,
    height INTEGER,
    caption TEXT NOT NULL DEFAULT '',
    created_at_ms INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_board_task_images_task
    ON board_task_images(account_id, task_id, created_at_ms ASC);

CREATE TABLE IF NOT EXISTS board_notes (
    id TEXT NOT NULL PRIMARY KEY,
    account_id INTEGER NOT NULL,
    workspace_id TEXT NOT NULL REFERENCES board_workspaces(id) ON DELETE CASCADE,
    text TEXT NOT NULL,
    color TEXT NOT NULL DEFAULT 'warning',
    x REAL NOT NULL,
    y REAL NOT NULL,
    width REAL NOT NULL DEFAULT 240,
    height REAL NOT NULL DEFAULT 180,
    created_by TEXT NOT NULL,
    updated_by TEXT NOT NULL,
    revision INTEGER NOT NULL DEFAULT 1,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_board_notes_workspace
    ON board_notes(account_id, workspace_id, updated_at_ms DESC);

CREATE TABLE IF NOT EXISTS board_edges (
    id TEXT NOT NULL PRIMARY KEY,
    account_id INTEGER NOT NULL,
    workspace_id TEXT NOT NULL REFERENCES board_workspaces(id) ON DELETE CASCADE,
    from_task_id TEXT NOT NULL REFERENCES board_tasks(id) ON DELETE CASCADE,
    to_task_id TEXT NOT NULL REFERENCES board_tasks(id) ON DELETE CASCADE,
    kind TEXT NOT NULL,
    label TEXT,
    created_by TEXT NOT NULL,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL,
    UNIQUE(account_id, workspace_id, from_task_id, to_task_id, kind)
);

CREATE INDEX IF NOT EXISTS idx_board_edges_workspace
    ON board_edges(account_id, workspace_id, created_at_ms ASC);

CREATE TABLE IF NOT EXISTS mcp_operation_receipts (
    account_id INTEGER NOT NULL,
    operation_id TEXT NOT NULL,
    caller_app_id TEXT NOT NULL,
    tool_action TEXT NOT NULL,
    request_digest TEXT NOT NULL,
    response_json TEXT NOT NULL,
    created_at_ms INTEGER NOT NULL,
    PRIMARY KEY (account_id, operation_id)
);
