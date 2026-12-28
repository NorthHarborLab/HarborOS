CREATE TABLE background_app_delegations(
    id TEXT PRIMARY KEY,
    account_id INTEGER NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    app_id TEXT NOT NULL,
    scope_csv TEXT NOT NULL,
    generation INTEGER NOT NULL DEFAULT 1,
    expires_at_ms INTEGER NOT NULL,
    paused INTEGER NOT NULL DEFAULT 0,
    revoked_at_ms INTEGER,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL,
    UNIQUE(account_id, app_id)
);
CREATE INDEX idx_bg_delegations_lookup ON background_app_delegations(app_id, account_id, paused, expires_at_ms);
