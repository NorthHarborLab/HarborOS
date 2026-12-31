-- 旧轮次保留阅读权, 不自动授予重新发送权。
ALTER TABLE mind_turns ADD COLUMN resume_generation INTEGER;
ALTER TABLE mind_turns ADD COLUMN route_reason TEXT;
ALTER TABLE mind_delivery ADD COLUMN priority INTEGER NOT NULL DEFAULT 0;
ALTER TABLE mind_delivery ADD COLUMN queued_at INTEGER NOT NULL DEFAULT 0;
ALTER TABLE mind_accounts ADD COLUMN last_notice_ms INTEGER NOT NULL DEFAULT 0;
ALTER TABLE mind_accounts ADD COLUMN last_priority INTEGER NOT NULL DEFAULT 0;
CREATE TABLE mind_samples (
    account_id INTEGER NOT NULL,
    bucket INTEGER NOT NULL,
    modulator TEXT NOT NULL,
    value REAL NOT NULL,
    PRIMARY KEY(account_id,bucket,modulator)
);
CREATE TABLE mind_plans (
    account_id INTEGER NOT NULL,
    plan_id TEXT NOT NULL,
    generation INTEGER NOT NULL,
    workspace TEXT NOT NULL,
    goal TEXT NOT NULL,
    step INTEGER NOT NULL DEFAULT 0,
    engine TEXT NOT NULL,
    summary TEXT NOT NULL DEFAULT '',
    operation TEXT NOT NULL UNIQUE,
    task TEXT,
    stage TEXT NOT NULL,
    attempt INTEGER NOT NULL,
    reason TEXT NOT NULL,
    updated_ms INTEGER NOT NULL,
    PRIMARY KEY(account_id,plan_id)
);
CREATE UNIQUE INDEX mind_plans_inflight ON mind_plans(account_id,workspace)
WHERE stage IN ('sending','tracking','unknown');
ALTER TABLE mind_delivery ADD COLUMN deferred_until INTEGER NOT NULL DEFAULT 0;
UPDATE mind_delivery SET priority=5 WHERE signal LIKE 'os.health.%' OR signal='os.resources.pressure';
CREATE INDEX mind_recent_turns ON mind_turns(account_id,role,conversation_id);
-- 保存每次派工的最终结果和人工复核依据, 不保存工具参数或摘要副本。
CREATE TABLE mind_reviews (
    account_id INTEGER NOT NULL, plan_id TEXT NOT NULL, operation TEXT NOT NULL,
    step INTEGER NOT NULL, attempt INTEGER NOT NULL, outcome TEXT NOT NULL,
    elapsed INTEGER NOT NULL, time_ms INTEGER NOT NULL,
    PRIMARY KEY(account_id,operation),
    FOREIGN KEY(account_id,plan_id) REFERENCES mind_plans(account_id,plan_id) ON DELETE CASCADE
);
ALTER TABLE mind_plans ADD COLUMN started_ms INTEGER;
CREATE TRIGGER mind_review_receipt AFTER UPDATE OF stage ON mind_plans
WHEN NEW.stage IN ('blocked','failed','review','unknown') AND OLD.stage IN ('sending','tracking','unknown')
BEGIN
    INSERT INTO mind_reviews(account_id,plan_id,operation,step,attempt,outcome,elapsed,time_ms)
    VALUES(NEW.account_id,NEW.plan_id,NEW.operation,NEW.step,NEW.attempt,NEW.stage,
        MAX(0,NEW.updated_ms-NEW.started_ms),NEW.updated_ms)
    ON CONFLICT(account_id,operation) DO UPDATE SET
        outcome=excluded.outcome,elapsed=excluded.elapsed,time_ms=excluded.time_ms;
    UPDATE mind_soma_modulators SET current_value=MIN(1.5,current_value+0.14),updated_at_ms=NEW.updated_ms
        WHERE account_id=NEW.account_id AND modulator_key='ScarImpedance' AND NEW.stage IN ('blocked','failed','unknown');
END;
CREATE TRIGGER mind_review_decision AFTER UPDATE OF stage ON mind_plans
WHEN OLD.stage IN ('review','failed') AND NEW.stage IN ('ready','closed','completed')
BEGIN
    UPDATE mind_reviews SET outcome=CASE WHEN NEW.reason='next' THEN 'approved' ELSE NEW.reason END
        WHERE account_id=OLD.account_id AND operation=OLD.operation;
END;
ALTER TABLE mind_accounts ADD COLUMN wake_task TEXT;
