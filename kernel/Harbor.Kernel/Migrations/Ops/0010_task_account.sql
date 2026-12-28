-- 账号与应用内任务号共同确定一条记录, 原有任务号保持不变
CREATE TABLE sdk_app_tasks_by_owner (
    task_id TEXT NOT NULL,
    app_id TEXT NOT NULL,
    account_id INTEGER NOT NULL,
    title TEXT NOT NULL,
    status TEXT NOT NULL,
    progress REAL NULL,
    message TEXT NULL,
    cancellable INTEGER NOT NULL DEFAULT 0,
    cancel_requested INTEGER NOT NULL DEFAULT 0,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL,
    PRIMARY KEY (account_id, task_id)
);
INSERT INTO sdk_app_tasks_by_owner
    SELECT task_id, app_id, account_id, title, status, progress, message, cancellable,
           cancel_requested, created_at_ms, updated_at_ms FROM sdk_app_tasks;
DROP TABLE sdk_app_tasks;
ALTER TABLE sdk_app_tasks_by_owner RENAME TO sdk_app_tasks;
CREATE INDEX ix_sdk_app_tasks_account ON sdk_app_tasks(account_id, updated_at_ms DESC);
CREATE INDEX ix_sdk_app_tasks_app ON sdk_app_tasks(account_id, app_id, updated_at_ms DESC);
