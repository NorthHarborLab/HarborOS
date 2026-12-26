-- 扩展通知渠道结构化设置与稳定代码并建立级别投递策略表

ALTER TABLE notification_channels ADD COLUMN code TEXT NULL;
ALTER TABLE notification_channels ADD COLUMN settings_json TEXT NOT NULL DEFAULT '{}';

UPDATE notification_channels
SET code = CASE kind
    WHEN 'smtp' THEN 'email'
    WHEN 'email' THEN 'email'
    WHEN 'telegram' THEN 'telegram'
    WHEN 'webhook' THEN 'webhook'
    ELSE lower(name)
END
WHERE code IS NULL;

CREATE TABLE IF NOT EXISTS notification_level_policies (
    level TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    is_enabled INTEGER NOT NULL DEFAULT 1,
    target_account_ids_json TEXT NOT NULL DEFAULT '[]',
    updated_at_ms INTEGER NOT NULL
);

INSERT OR IGNORE INTO notification_level_policies(level, name, is_enabled, target_account_ids_json, updated_at_ms) VALUES
    ('info', '普通通知', 1, '[]', 1798210247499),
    ('warning', '重要警告', 1, '[]', 1798210247499),
    ('critical', '紧急告警', 1, '[]', 1798210247499);
