ALTER TABLE mind_accounts ADD COLUMN lease_generation INTEGER NOT NULL DEFAULT 0;
CREATE TABLE mind_delivery (
    account_id INTEGER NOT NULL,
    event_id INTEGER NOT NULL,
    signal TEXT NOT NULL,
    metric REAL NOT NULL,
    title TEXT NOT NULL,
    summary TEXT NOT NULL,
    proposal_id TEXT,
    status TEXT NOT NULL DEFAULT 'queued',
    PRIMARY KEY(account_id,event_id),
    UNIQUE(account_id,proposal_id)
);
CREATE INDEX mind_delivery_queue ON mind_delivery(account_id,status,event_id);
-- 已有用户原创记录随账号保留，修复旧版拒绝后不可见的问题。
UPDATE mind_memories SET auth_generation=(SELECT auth_generation FROM mind_accounts a WHERE a.account_id=mind_memories.account_id)
WHERE source_ref IN ('manual-crystal','explicit-chat') OR source_ref IS NULL;
-- 旧版模拟按钮曾以 Unix 毫秒作为真实游标。清理旧演练，再按正式回执重新读取保留窗口。
DELETE FROM mind_soma_cursors WHERE last_event_id >= 1000000000000;
DELETE FROM mind_event_receipts WHERE event_id >= 1000000000000;
DELETE FROM mind_receptor_cooldowns WHERE instr(receptor_key,':drill:')>0;
