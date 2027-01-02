-- MistyBerry 系统级 AI 路由与成本账本数据库 (os_ai.db) 初始基线结构

CREATE TABLE ai_providers (
    id INTEGER PRIMARY KEY,
    name TEXT NOT NULL,
    protocol TEXT NOT NULL DEFAULT 'openai-compatible',
    base_url TEXT NOT NULL,
    secret_key_ref TEXT NULL,
    enabled INTEGER NOT NULL DEFAULT 1,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE TABLE ai_models (
    id INTEGER PRIMARY KEY,
    provider_id INTEGER NOT NULL REFERENCES ai_providers(id) ON DELETE CASCADE,
    logical_name TEXT NOT NULL COLLATE NOCASE UNIQUE,
    upstream_model TEXT NOT NULL,
    input_price_per_1m TEXT NOT NULL DEFAULT '0',
    output_price_per_1m TEXT NOT NULL DEFAULT '0',
    is_default INTEGER NOT NULL DEFAULT 0,
    enabled INTEGER NOT NULL DEFAULT 1,
    created_at_ms INTEGER NOT NULL,
    updated_at_ms INTEGER NOT NULL
);

CREATE TABLE ai_invocations (
    id INTEGER PRIMARY KEY,
    account_id INTEGER NOT NULL,
    caller_source TEXT NOT NULL,
    model_logical_name TEXT NOT NULL,
    upstream_model TEXT NOT NULL,
    prompt_tokens INTEGER NOT NULL,
    completion_tokens INTEGER NOT NULL,
    cost_decimal TEXT NOT NULL,
    duration_ms INTEGER NOT NULL,
    status TEXT NOT NULL,
    error_message TEXT NULL,
    created_at_ms INTEGER NOT NULL
);

CREATE INDEX ix_ai_invocations_created ON ai_invocations(created_at_ms DESC);
