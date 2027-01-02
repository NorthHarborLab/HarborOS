-- MistyBerry 系统密钥库 (os_secrets.db) 初始基线结构
-- 承载 AES-256-GCM 加密凭据记录与允许借用该密钥的已安装应用 ID 列表

CREATE TABLE secret_records (
    id INTEGER PRIMARY KEY,
    secret_key TEXT NOT NULL COLLATE NOCASE UNIQUE,
    name TEXT NOT NULL,
    category TEXT NOT NULL,
    description TEXT NOT NULL,
    ciphertext BLOB NOT NULL,
    allowed_apps_csv TEXT NOT NULL DEFAULT '',
    created_by INTEGER NOT NULL,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE INDEX ix_secret_records_category ON secret_records(category);
