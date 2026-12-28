-- 旧票据没有版本与调用身份绑定, 升级后全部撤销
ALTER TABLE mcp_capability_tickets ADD COLUMN identity_binding TEXT NOT NULL DEFAULT '';
UPDATE mcp_capability_tickets SET revoked=1;

-- 事件回执独立于有限长度的事件日志, 清理日志不能使旧操作再次发射
CREATE TABLE mcp_published_events (
    app_id TEXT NOT NULL,
    account_id INTEGER NOT NULL,
    operation_id TEXT NOT NULL,
    digest TEXT NOT NULL,
    sequence INTEGER NOT NULL,
    PRIMARY KEY(app_id, account_id, operation_id)
);
