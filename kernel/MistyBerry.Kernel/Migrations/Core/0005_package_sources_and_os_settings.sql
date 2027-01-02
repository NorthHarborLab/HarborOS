-- MistyBerry 核心数据库 (os_core.db) M3.5 系统参数, 软件包源仓库与个人资料扩展表

CREATE TABLE os_settings (
    setting_key TEXT PRIMARY KEY,
    value_json TEXT NOT NULL,
    updated_at_ms INTEGER NOT NULL,
    updated_by TEXT NOT NULL
);

CREATE TABLE package_sources (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    kind TEXT NOT NULL,
    url TEXT NOT NULL,
    enabled INTEGER NOT NULL DEFAULT 1,
    is_builtin INTEGER NOT NULL DEFAULT 0,
    last_synced_at_ms INTEGER,
    last_error TEXT,
    cached_index_json TEXT,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

INSERT OR IGNORE INTO package_sources (
    id, name, kind, url, enabled, is_builtin, created_at_ms, updated_at_ms
) VALUES (
    'local-default', '本地测试软件源', 'local', 'local://package-repo', 1, 1, 0, 0
);

CREATE TABLE account_profiles (
    account_id INTEGER PRIMARY KEY,
    email TEXT,
    phone TEXT,
    birthday TEXT,
    avatar_mime TEXT,
    avatar_bytes BLOB,
    notification_policy_json TEXT,
    updated_at_ms INTEGER NOT NULL
);
