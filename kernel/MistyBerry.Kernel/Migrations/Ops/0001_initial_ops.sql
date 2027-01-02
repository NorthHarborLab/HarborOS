-- MistyBerry 运维与通知数据库 (os_ops.db) 初始基线结构
-- 承载外部通知渠道配置与桌面统一站内信收件箱

CREATE TABLE notification_channels (
    id INTEGER PRIMARY KEY,
    name TEXT NOT NULL,
    kind TEXT NOT NULL,
    endpoint_or_target TEXT NOT NULL,
    secret_key_ref TEXT NULL,
    min_severity TEXT NOT NULL DEFAULT 'info',
    enabled INTEGER NOT NULL DEFAULT 1,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE TABLE inbox_messages (
    id INTEGER PRIMARY KEY,
    account_id INTEGER NULL,
    severity TEXT NOT NULL,
    source TEXT NOT NULL,
    title TEXT NOT NULL,
    body TEXT NOT NULL,
    is_read INTEGER NOT NULL DEFAULT 0,
    created_at_ms INTEGER NOT NULL
);

CREATE INDEX ix_inbox_messages_account_created ON inbox_messages(account_id, is_read, created_at_ms DESC);
