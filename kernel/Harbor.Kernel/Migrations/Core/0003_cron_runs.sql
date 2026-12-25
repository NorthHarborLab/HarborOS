-- 为 os_core.db 补充轻量零反射 Cron 调度执行历史表

CREATE TABLE cron_runs (
    id INTEGER PRIMARY KEY,
    job_id INTEGER NOT NULL REFERENCES cron_jobs(id) ON DELETE CASCADE,
    trigger_kind TEXT NOT NULL,
    status TEXT NOT NULL,
    output_summary TEXT NOT NULL,
    started_at_ms INTEGER NOT NULL,
    duration_ms INTEGER NOT NULL
);

CREATE INDEX ix_cron_runs_job_id ON cron_runs(job_id, started_at_ms DESC);
