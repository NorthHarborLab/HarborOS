-- MistyBerry 核心数据库 (os_core.db) M3 受信任 .mbpkg 发布者公钥表

CREATE TABLE trusted_publishers (
    key_id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    public_key_pem TEXT NOT NULL,
    is_builtin INTEGER NOT NULL DEFAULT 0,
    created_at_ms INTEGER NOT NULL
);
