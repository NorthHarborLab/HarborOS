CREATE TABLE IF NOT EXISTS browser_profiles (
    id TEXT PRIMARY KEY,
    account_id INTEGER NOT NULL,
    name TEXT NOT NULL,
    kind TEXT NOT NULL CHECK (kind IN ('anonymous', 'authenticated')),
    upstream_proxy_url TEXT,
    sealed_archive_name TEXT,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_browser_profiles_account
    ON browser_profiles (account_id, created_at_ms ASC);

CREATE TABLE IF NOT EXISTS browser_bookmarks (
    id TEXT PRIMARY KEY,
    account_id INTEGER NOT NULL,
    title TEXT NOT NULL,
    url TEXT NOT NULL,
    created_at_ms INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_browser_bookmarks_account
    ON browser_bookmarks (account_id, created_at_ms DESC);

CREATE TABLE IF NOT EXISTS intranet_grants (
    id TEXT PRIMARY KEY,
    account_id INTEGER NOT NULL,
    profile_id TEXT NOT NULL,
    host_or_cidr TEXT NOT NULL,
    allowed_ports_json TEXT NOT NULL,
    ttl_minutes INTEGER NOT NULL,
    reason TEXT NOT NULL,
    created_at_ms INTEGER NOT NULL,
    expires_at_ms INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_intranet_grants_lookup
    ON intranet_grants (account_id, profile_id, expires_at_ms DESC);
