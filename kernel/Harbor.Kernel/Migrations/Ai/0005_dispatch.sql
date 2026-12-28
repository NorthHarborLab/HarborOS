-- 升级前遗留的预占无法证明尚未派发, 仍需人工对账
ALTER TABLE ai_invocations ADD COLUMN dispatched INTEGER NOT NULL DEFAULT 1;
