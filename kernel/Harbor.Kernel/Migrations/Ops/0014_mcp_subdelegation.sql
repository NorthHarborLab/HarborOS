-- 支持单层受限子委托票据, 父票据或批次吊销时级联失效
ALTER TABLE mcp_capability_tickets ADD COLUMN parent_ticket_id TEXT;
ALTER TABLE mcp_capability_tickets ADD COLUMN issuer_app_id TEXT;
CREATE INDEX idx_mcp_tickets_parent ON mcp_capability_tickets(parent_ticket_id);
