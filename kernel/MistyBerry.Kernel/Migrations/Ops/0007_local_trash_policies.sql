-- 持久化各账号的 MistyBerry File 回收站定时清理策略与调度状态

CREATE TABLE IF NOT EXISTS local_trash_policies (
    account_id TEXT PRIMARY KEY,
    home_directory TEXT NOT NULL,
    enabled INTEGER NOT NULL DEFAULT 1,
    retention_days INTEGER NOT NULL DEFAULT 30,
    schedule_kind TEXT NOT NULL DEFAULT 'cron',
    interval_seconds INTEGER NOT NULL DEFAULT 86400,
    cron_expression TEXT NULL,
    time_zone_id TEXT NOT NULL DEFAULT 'Asia/Shanghai',
    revision TEXT NOT NULL,
    updated_at_ms INTEGER NOT NULL,
    next_run_ms INTEGER NULL,
    last_status TEXT NULL,
    last_succeeded_ms INTEGER NULL
);
