CREATE TABLE companion_states(
    account_id INTEGER PRIMARY KEY,
    app_id TEXT NOT NULL,
    status TEXT NOT NULL,
    summary TEXT,
    badge_text TEXT,
    updated_at_ms INTEGER NOT NULL
);

CREATE TABLE companion_proposals(
    proposal_id TEXT PRIMARY KEY,
    account_id INTEGER NOT NULL,
    app_id TEXT NOT NULL,
    dedupe_key TEXT NOT NULL,
    kind TEXT NOT NULL,
    title TEXT NOT NULL,
    summary TEXT NOT NULL,
    choreography_json TEXT,
    action_payload_json TEXT,
    status TEXT NOT NULL CHECK(status IN ('pending','accepted','rejected','grounded','expired','cancelled')),
    decision_note TEXT,
    created_at_ms INTEGER NOT NULL,
    expires_at_ms INTEGER NOT NULL,
    decided_at_ms INTEGER,
    UNIQUE(account_id, app_id, dedupe_key)
);
CREATE INDEX idx_companion_proposals_account ON companion_proposals(account_id, status, expires_at_ms);

CREATE TABLE account_presence_states(
    account_id INTEGER PRIMARY KEY,
    state TEXT NOT NULL CHECK(state IN ('active','idle','locked')),
    idle_seconds INTEGER NOT NULL DEFAULT 0,
    window_focused INTEGER NOT NULL DEFAULT 0,
    updated_at_ms INTEGER NOT NULL
);
