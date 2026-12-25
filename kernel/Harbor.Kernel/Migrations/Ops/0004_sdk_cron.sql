CREATE TABLE cron_jobs (
    app_id TEXT NOT NULL,
    job_key TEXT NOT NULL,
    name TEXT,
    cron_expression TEXT NOT NULL,
    target_url TEXT NOT NULL,
    payload_json TEXT,
    enabled INTEGER NOT NULL,
    next_run_ms INTEGER,
    last_status TEXT,
    PRIMARY KEY (app_id,job_key)
);
CREATE INDEX ix_sdk_cron_due ON cron_jobs(enabled,next_run_ms);
