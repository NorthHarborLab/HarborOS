-- MistyBerry 核心系统数据库 (os_core.db) 初始基线结构
-- 覆盖 OS 账号, 会话, 多因子凭据, 用户软件授权开关, 桌面个人加密存储, 已安装 .mbpkg 清单与系统能力授权及 Cron 调度表

CREATE TABLE accounts (
    id INTEGER PRIMARY KEY,
    username TEXT NOT NULL COLLATE NOCASE UNIQUE,
    display_name TEXT NOT NULL,
    password_hash TEXT NOT NULL,
    linux_uid INTEGER NULL,
    is_admin INTEGER NOT NULL DEFAULT 0,
    allow_sudo INTEGER NOT NULL DEFAULT 0,
    status TEXT NOT NULL DEFAULT 'active',
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE TABLE sessions (
    id INTEGER PRIMARY KEY,
    account_id INTEGER NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    token_hash TEXT NOT NULL UNIQUE,
    user_agent TEXT NOT NULL,
    client_ip TEXT NOT NULL,
    sudo_until_ms INTEGER NULL,
    expires_at_ms INTEGER NOT NULL,
    created_at_ms INTEGER NOT NULL,
    revoked_at_ms INTEGER NULL
);

CREATE INDEX ix_sessions_account_id ON sessions(account_id);

CREATE TABLE totp_factors (
    account_id INTEGER PRIMARY KEY REFERENCES accounts(id) ON DELETE CASCADE,
    secret_ciphertext BLOB NOT NULL,
    enabled INTEGER NOT NULL DEFAULT 0,
    updated_at_ms INTEGER NOT NULL
);

CREATE TABLE user_app_grants (
    account_id INTEGER NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    app_id TEXT NOT NULL,
    granted_by INTEGER NOT NULL,
    granted_at_ms INTEGER NOT NULL,
    PRIMARY KEY (account_id, app_id)
);

CREATE TABLE desktop_storage (
    account_id INTEGER NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    app_id TEXT NOT NULL,
    entry_key TEXT NOT NULL,
    envelope BLOB NOT NULL,
    revision INTEGER NOT NULL DEFAULT 1,
    updated_at_ms INTEGER NOT NULL,
    PRIMARY KEY (account_id, app_id, entry_key)
);

CREATE TABLE installed_apps (
    app_id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    active_version TEXT NOT NULL,
    enabled INTEGER NOT NULL DEFAULT 1,
    has_backend INTEGER NOT NULL DEFAULT 0,
    publisher_key_id TEXT NOT NULL,
    manifest_json TEXT NOT NULL,
    installed_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE TABLE app_versions (
    app_id TEXT NOT NULL REFERENCES installed_apps(app_id) ON DELETE CASCADE,
    version TEXT NOT NULL,
    public_web_dir TEXT NOT NULL,
    private_server_dir TEXT NULL,
    manifest_json TEXT NOT NULL,
    installed_at_ms INTEGER NOT NULL,
    PRIMARY KEY (app_id, version)
);

CREATE TABLE app_capability_grants (
    app_id TEXT NOT NULL REFERENCES installed_apps(app_id) ON DELETE CASCADE,
    capability TEXT NOT NULL,
    approved_by INTEGER NOT NULL,
    approved_at_ms INTEGER NOT NULL,
    PRIMARY KEY (app_id, capability)
);

CREATE TABLE cron_jobs (
    id INTEGER PRIMARY KEY,
    owner_app_id TEXT NOT NULL,
    name TEXT NOT NULL,
    cron_expression TEXT NOT NULL,
    target_endpoint TEXT NOT NULL,
    payload_json TEXT NULL,
    enabled INTEGER NOT NULL DEFAULT 1,
    next_run_ms INTEGER NULL,
    last_status TEXT NULL,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);
