-- MistyBerry 运维数据库 (os_ops.db) M2-B 对象存储桶挂载与宿主机 APT 运维历史表

CREATE TABLE storage_buckets (
    id INTEGER PRIMARY KEY,
    name TEXT NOT NULL UNIQUE,
    provider TEXT NOT NULL,
    endpoint TEXT NOT NULL,
    bucket_name TEXT NOT NULL,
    region TEXT NOT NULL DEFAULT 'auto',
    access_key_id TEXT NOT NULL,
    secret_key_ref TEXT NULL,
    prefix TEXT NOT NULL DEFAULT '',
    enabled INTEGER NOT NULL DEFAULT 1,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE TABLE apt_operation_logs (
    id INTEGER PRIMARY KEY,
    action TEXT NOT NULL,
    package_name TEXT NOT NULL DEFAULT '',
    actor_username TEXT NOT NULL,
    exit_code INTEGER NOT NULL,
    status TEXT NOT NULL,
    output_text TEXT NOT NULL,
    duration_ms INTEGER NOT NULL,
    created_at_ms INTEGER NOT NULL
);

CREATE INDEX ix_apt_operation_logs_created ON apt_operation_logs(created_at_ms DESC);
