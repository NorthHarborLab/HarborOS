ALTER TABLE ai_invocations ADD COLUMN meter TEXT NOT NULL DEFAULT 'chat';
ALTER TABLE ai_invocations ADD COLUMN task_scope TEXT;
CREATE INDEX ix_ai_task_day ON ai_invocations(task_scope,created_at_ms);
CREATE TABLE ai_cli_reservations (
    engine TEXT NOT NULL,
    model TEXT NOT NULL,
    ceiling_usd TEXT NOT NULL,
    PRIMARY KEY(engine,model)
) WITHOUT ROWID;
CREATE INDEX ix_ai_invocations_pending ON ai_invocations(status,created_at_ms)
    WHERE status IN ('reserved','unconfirmed');
