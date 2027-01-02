-- MistyBerry 系统密钥库分区隔离与目录表扩展
-- 分离服务密钥 (service) 与账号个人密钥 (account:<id>) 并持久化文件夹层级

CREATE TABLE secret_records_v2 (
    id INTEGER PRIMARY KEY,
    owner_scope TEXT NOT NULL DEFAULT 'service',
    secret_key TEXT NOT NULL COLLATE NOCASE,
    name TEXT NOT NULL,
    category TEXT NOT NULL,
    description TEXT NOT NULL,
    ciphertext BLOB NOT NULL,
    allowed_apps_csv TEXT NOT NULL DEFAULT '',
    version INTEGER NOT NULL DEFAULT 1,
    expires_at_ms INTEGER NULL,
    created_by INTEGER NOT NULL,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL,
    UNIQUE(owner_scope, secret_key)
);

INSERT INTO secret_records_v2 (
    id, owner_scope, secret_key, name, category, description, ciphertext,
    allowed_apps_csv, version, expires_at_ms, created_by, created_at_ms, updated_at_ms
)
SELECT
    id, 'service', secret_key, name, category, description, ciphertext,
    allowed_apps_csv, 1, NULL, created_by, created_at_ms, updated_at_ms
FROM secret_records;

DROP TABLE secret_records;
ALTER TABLE secret_records_v2 RENAME TO secret_records;

CREATE INDEX ix_secret_records_scope_category ON secret_records(owner_scope, category);

CREATE TABLE secret_folders (
    id INTEGER PRIMARY KEY,
    owner_scope TEXT NOT NULL,
    folder_path TEXT NOT NULL COLLATE NOCASE,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL,
    UNIQUE(owner_scope, folder_path)
);

CREATE INDEX ix_secret_folders_scope ON secret_folders(owner_scope);
