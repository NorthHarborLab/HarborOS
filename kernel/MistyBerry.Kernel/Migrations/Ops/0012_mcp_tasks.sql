-- 同一授权主体的操作号只能绑定一次输入, 原任务一个版本不能被重复重试
CREATE TABLE mcp_task_operations (
    account_id INTEGER NOT NULL CHECK(account_id > 0),
    app_id TEXT NOT NULL,
    operation_id TEXT NOT NULL,
    action TEXT NOT NULL CHECK(action IN ('tasks.cancel','tasks.retry')),
    task_id TEXT NOT NULL,
    target_version INTEGER NOT NULL,
    digest TEXT NOT NULL,
    result_id TEXT NOT NULL,
    created_at_ms INTEGER NOT NULL,
    PRIMARY KEY(account_id,app_id,operation_id),
    UNIQUE(account_id,app_id,task_id,target_version,action)
);
