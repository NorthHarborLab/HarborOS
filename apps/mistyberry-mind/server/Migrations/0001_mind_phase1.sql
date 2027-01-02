-- MistyBerry Mind Phase 1 (P1 / 1C + Multimodal Text & Voice Symbiosis) Private SQLite WAL Schema

CREATE TABLE IF NOT EXISTS mind_accounts (
    account_id INTEGER PRIMARY KEY,
    auth_generation INTEGER NOT NULL DEFAULT 1,
    active_conversation_id TEXT,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE TABLE IF NOT EXISTS mind_soma_cursors (
    account_id INTEGER NOT NULL,
    topic TEXT NOT NULL,
    last_event_id INTEGER NOT NULL DEFAULT 0,
    updated_at_ms INTEGER NOT NULL,
    PRIMARY KEY (account_id, topic)
);

CREATE TABLE IF NOT EXISTS mind_soma_modulators (
    account_id INTEGER NOT NULL,
    modulator_key TEXT NOT NULL,
    dynamics_kind TEXT NOT NULL,
    current_value REAL NOT NULL,
    baseline_value REAL NOT NULL,
    status_code TEXT NOT NULL DEFAULT 'nominal',
    updated_at_ms INTEGER NOT NULL,
    PRIMARY KEY (account_id, modulator_key)
);

CREATE TABLE IF NOT EXISTS mind_event_receipts (
    account_id INTEGER NOT NULL,
    event_key TEXT NOT NULL,
    event_id INTEGER NOT NULL DEFAULT 0,
    topic TEXT NOT NULL,
    outcome TEXT NOT NULL,
    proposal_id TEXT,
    processed_at_ms INTEGER NOT NULL,
    PRIMARY KEY (account_id, event_key)
);

CREATE INDEX IF NOT EXISTS idx_mind_event_receipts_time
    ON mind_event_receipts (account_id, processed_at_ms DESC);

CREATE TABLE IF NOT EXISTS mind_receptor_cooldowns (
    account_id INTEGER NOT NULL,
    receptor_key TEXT NOT NULL,
    severity_step INTEGER NOT NULL DEFAULT 0,
    cooldown_until_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL,
    PRIMARY KEY (account_id, receptor_key)
);

CREATE TABLE IF NOT EXISTS mind_tare_baselines (
    account_id INTEGER NOT NULL,
    dedupe_key TEXT NOT NULL,
    modulator_key TEXT NOT NULL,
    baseline_value REAL NOT NULL DEFAULT 0,
    grounded_at_ms INTEGER NOT NULL,
    note TEXT,
    PRIMARY KEY (account_id, dedupe_key)
);

CREATE TABLE IF NOT EXISTS mind_persona_profiles (
    account_id INTEGER PRIMARY KEY,
    brain_core_mode TEXT NOT NULL DEFAULT 'hybrid',
    api_model_name TEXT,
    cli_engine TEXT NOT NULL DEFAULT 'agy',
    voice_enabled INTEGER NOT NULL DEFAULT 1,
    voice_model_name TEXT,
    voice_id TEXT NOT NULL DEFAULT 'alloy',
    curfew_enabled INTEGER NOT NULL DEFAULT 1,
    curfew_start_hour INTEGER NOT NULL DEFAULT 23,
    curfew_end_hour INTEGER NOT NULL DEFAULT 7,
    candor REAL NOT NULL DEFAULT 0.72,
    dry_humor REAL NOT NULL DEFAULT 0.58,
    anti_entropy REAL NOT NULL DEFAULT 0.76,
    empathy REAL NOT NULL DEFAULT 0.68,
    proactivity REAL NOT NULL DEFAULT 0.55,
    drift_candor REAL NOT NULL DEFAULT 0.0,
    drift_humor REAL NOT NULL DEFAULT 0.0,
    drift_entropy REAL NOT NULL DEFAULT 0.0,
    drift_empathy REAL NOT NULL DEFAULT 0.0,
    drift_proactivity REAL NOT NULL DEFAULT 0.0,
    mood_code TEXT NOT NULL DEFAULT 'phase_locked',
    trust_stake INTEGER NOT NULL DEFAULT 92,
    updated_at_ms INTEGER NOT NULL
);

CREATE TABLE IF NOT EXISTS mind_conversations (
    conversation_id TEXT PRIMARY KEY,
    account_id INTEGER NOT NULL,
    title TEXT NOT NULL,
    archived INTEGER NOT NULL DEFAULT 0,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_mind_conversations_account
    ON mind_conversations (account_id, archived, updated_at_ms DESC);

CREATE TABLE IF NOT EXISTS mind_turns (
    turn_id TEXT PRIMARY KEY,
    conversation_id TEXT NOT NULL,
    account_id INTEGER NOT NULL,
    role TEXT NOT NULL,
    input_modality TEXT NOT NULL DEFAULT 'text',
    content TEXT NOT NULL,
    spoken_brief TEXT,
    screen_cards_json TEXT,
    references_json TEXT,
    brain_core_used TEXT NOT NULL DEFAULT 'offline',
    token_count INTEGER NOT NULL DEFAULT 0,
    cost_decimal TEXT NOT NULL DEFAULT '0',
    duration_ms INTEGER NOT NULL DEFAULT 0,
    created_at_ms INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_mind_turns_conversation
    ON mind_turns (account_id, conversation_id, created_at_ms ASC);

CREATE TABLE IF NOT EXISTS mind_memories (
    memory_id TEXT PRIMARY KEY,
    account_id INTEGER NOT NULL,
    kind TEXT NOT NULL,
    title TEXT NOT NULL,
    content TEXT NOT NULL,
    source_ref TEXT,
    sensitivity TEXT NOT NULL DEFAULT 'normal',
    locked INTEGER NOT NULL DEFAULT 0,
    auth_generation INTEGER NOT NULL DEFAULT 1,
    expires_at_ms INTEGER,
    version INTEGER NOT NULL DEFAULT 1,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_mind_memories_account
    ON mind_memories (account_id, auth_generation, updated_at_ms DESC);

CREATE TABLE IF NOT EXISTS mind_sanctuary_notes (
    note_id TEXT PRIMARY KEY,
    account_id INTEGER NOT NULL,
    category TEXT NOT NULL,
    title TEXT NOT NULL,
    body TEXT NOT NULL,
    source_ref TEXT,
    auth_generation INTEGER NOT NULL DEFAULT 1,
    created_at_ms INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_mind_sanctuary_account
    ON mind_sanctuary_notes (account_id, auth_generation, created_at_ms DESC);
