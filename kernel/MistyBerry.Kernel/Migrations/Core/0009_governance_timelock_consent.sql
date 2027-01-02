-- 治理时间锁挑战与审批票据持久化结构

CREATE TABLE governance_timelocks (
    id INTEGER PRIMARY KEY,
    challenge_token_hash TEXT NOT NULL UNIQUE,
    operation_kind TEXT NOT NULL,
    operation_digest TEXT NOT NULL,
    requested_by_account_id INTEGER NOT NULL,
    requested_by_username TEXT NOT NULL,
    reason TEXT NOT NULL,
    cooling_off_seconds INTEGER NOT NULL,
    protected_window_active INTEGER NOT NULL DEFAULT 0,
    protected_window_label TEXT NULL,
    created_at_monotonic_ms INTEGER NOT NULL,
    unlock_at_monotonic_ms INTEGER NOT NULL,
    created_at_ms INTEGER NOT NULL,
    expires_at_ms INTEGER NOT NULL,
    status TEXT NOT NULL DEFAULT 'cooling_off',
    break_glass_used INTEGER NOT NULL DEFAULT 0,
    audit_event_id TEXT NULL,
    executed_at_ms INTEGER NULL,
    cancelled_at_ms INTEGER NULL
);

CREATE INDEX ix_governance_timelocks_status ON governance_timelocks(status, expires_at_ms);

CREATE TABLE governance_consent_tickets (
    id INTEGER PRIMARY KEY,
    operation_kind TEXT NOT NULL,
    operation_digest TEXT NOT NULL,
    title TEXT NOT NULL,
    reason TEXT NOT NULL,
    requested_by_account_id INTEGER NOT NULL,
    requested_by_username TEXT NOT NULL,
    status TEXT NOT NULL DEFAULT 'pending',
    decision_by_account_id INTEGER NULL,
    decision_by_username TEXT NULL,
    decision_reason TEXT NULL,
    audit_event_id TEXT NULL,
    created_at_ms INTEGER NOT NULL,
    expires_at_ms INTEGER NOT NULL,
    decided_at_ms INTEGER NULL
);

CREATE INDEX ix_governance_consent_status ON governance_consent_tickets(status, expires_at_ms);
