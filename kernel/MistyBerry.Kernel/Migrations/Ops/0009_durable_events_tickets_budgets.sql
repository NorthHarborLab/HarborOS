-- 持久化事件总线日志, 任务级 MCP 能力票据与 AI 预算策略配置

CREATE TABLE IF NOT EXISTS os_event_log (
    sequence INTEGER PRIMARY KEY AUTOINCREMENT,
    topic TEXT NOT NULL,
    publisher_app_id TEXT NOT NULL,
    account_id INTEGER NOT NULL DEFAULT 0,
    payload_json TEXT NOT NULL,
    created_at_ms INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS ix_os_event_log_topic_seq
    ON os_event_log(topic, sequence);

CREATE INDEX IF NOT EXISTS ix_os_event_log_created
    ON os_event_log(created_at_ms DESC);

CREATE TABLE IF NOT EXISTS mcp_capability_tickets (
    ticket_id TEXT PRIMARY KEY,
    batch_id TEXT NOT NULL,
    account_id INTEGER NOT NULL DEFAULT 0,
    app_id TEXT NOT NULL,
    allowed_tools_json TEXT NOT NULL,
    scope_json TEXT NOT NULL,
    max_calls INTEGER NOT NULL,
    used_calls INTEGER NOT NULL DEFAULT 0,
    expires_at_ms INTEGER NOT NULL,
    revoked INTEGER NOT NULL DEFAULT 0,
    created_at_ms INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS ix_mcp_tickets_batch
    ON mcp_capability_tickets(batch_id);

CREATE INDEX IF NOT EXISTS ix_mcp_tickets_app_expires
    ON mcp_capability_tickets(app_id, expires_at_ms);

CREATE TABLE IF NOT EXISTS ai_budget_policies (
    scope_key TEXT PRIMARY KEY,
    daily_limit_usd TEXT NOT NULL,
    max_output_tokens INTEGER NOT NULL,
    max_concurrency INTEGER NOT NULL DEFAULT 4,
    updated_at_ms INTEGER NOT NULL
);
