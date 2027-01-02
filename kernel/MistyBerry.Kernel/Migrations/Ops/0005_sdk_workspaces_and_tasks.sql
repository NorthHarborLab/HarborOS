-- MistyBerry SDK v2 共享工作区注册表与后端任务中心持久化表

CREATE TABLE sdk_workspaces (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    root_path TEXT NOT NULL,
    owner_account_id INTEGER NOT NULL,
    linux_uid INTEGER NULL,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL,
    UNIQUE(owner_account_id, root_path)
);

CREATE INDEX ix_sdk_workspaces_owner ON sdk_workspaces(owner_account_id, updated_at_ms DESC);

CREATE TABLE sdk_app_tasks (
    task_id TEXT PRIMARY KEY,
    app_id TEXT NOT NULL,
    account_id INTEGER NOT NULL,
    title TEXT NOT NULL,
    status TEXT NOT NULL,
    progress REAL NULL,
    message TEXT NULL,
    cancellable INTEGER NOT NULL DEFAULT 0,
    cancel_requested INTEGER NOT NULL DEFAULT 0,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE INDEX ix_sdk_app_tasks_account ON sdk_app_tasks(account_id, updated_at_ms DESC);
