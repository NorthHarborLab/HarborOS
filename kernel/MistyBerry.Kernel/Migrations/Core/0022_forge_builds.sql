CREATE TABLE IF NOT EXISTS governance_forge_builds (
    id INTEGER PRIMARY KEY,
    app_id TEXT NOT NULL,
    version TEXT NOT NULL,
    source_path TEXT NOT NULL,
    staged_dir TEXT NOT NULL,
    package_path TEXT NULL,
    package_sha256 TEXT NULL,
    consent_ticket_id INTEGER NULL,
    previous_version TEXT NULL,
    status TEXT NOT NULL,
    verification_log TEXT NOT NULL DEFAULT '',
    error_code TEXT NULL,
    requested_by_account_id INTEGER NOT NULL,
    requested_by_username TEXT NOT NULL,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_governance_forge_builds_created ON governance_forge_builds(created_at_ms DESC);
CREATE INDEX IF NOT EXISTS ix_governance_forge_builds_status ON governance_forge_builds(status, updated_at_ms DESC);
