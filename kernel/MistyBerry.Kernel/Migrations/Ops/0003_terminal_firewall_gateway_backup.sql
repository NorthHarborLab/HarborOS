-- MistyBerry 运维数据库 (os_ops.db) M2-C 终端 SSH 配置、防火墙策略、反向代理网关与系统加密备份表

CREATE TABLE ssh_profiles (
    id INTEGER PRIMARY KEY,
    name TEXT NOT NULL UNIQUE,
    host TEXT NOT NULL,
    port INTEGER NOT NULL DEFAULT 22,
    username TEXT NOT NULL,
    auth_kind TEXT NOT NULL DEFAULT 'key',
    secret_key_ref TEXT NULL,
    default_directory TEXT NOT NULL DEFAULT '~',
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE TABLE firewall_settings (
    singleton_id INTEGER PRIMARY KEY CHECK (singleton_id = 1),
    default_input_policy TEXT NOT NULL DEFAULT 'ACCEPT',
    updated_at_ms INTEGER NOT NULL
);

INSERT INTO firewall_settings(singleton_id, default_input_policy, updated_at_ms)
VALUES (1, 'ACCEPT', 0);

CREATE TABLE firewall_rules (
    id INTEGER PRIMARY KEY,
    priority INTEGER NOT NULL DEFAULT 100,
    direction TEXT NOT NULL DEFAULT 'INPUT',
    action TEXT NOT NULL DEFAULT 'ACCEPT',
    protocol TEXT NOT NULL DEFAULT 'tcp',
    port_range TEXT NOT NULL DEFAULT '',
    source_cidr TEXT NOT NULL DEFAULT '',
    comment TEXT NOT NULL DEFAULT '',
    enabled INTEGER NOT NULL DEFAULT 1,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE TABLE gateway_routes (
    id INTEGER PRIMARY KEY,
    name TEXT NOT NULL UNIQUE,
    domain TEXT NOT NULL,
    path_prefix TEXT NOT NULL DEFAULT '/',
    upstream_url TEXT NOT NULL,
    tls_mode TEXT NOT NULL DEFAULT 'auto',
    cert_secret_ref TEXT NULL,
    preserve_host INTEGER NOT NULL DEFAULT 1,
    websocket_enabled INTEGER NOT NULL DEFAULT 1,
    enabled INTEGER NOT NULL DEFAULT 1,
    last_health_status TEXT NULL,
    last_checked_at_ms INTEGER NULL,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE TABLE backup_records (
    id INTEGER PRIMARY KEY,
    name TEXT NOT NULL,
    include_databases INTEGER NOT NULL DEFAULT 1,
    include_workspace INTEGER NOT NULL DEFAULT 1,
    file_name TEXT NOT NULL,
    size_bytes INTEGER NOT NULL,
    sha256_hex TEXT NOT NULL,
    custom_passphrase INTEGER NOT NULL DEFAULT 0,
    created_by TEXT NOT NULL,
    created_at_ms INTEGER NOT NULL
);
