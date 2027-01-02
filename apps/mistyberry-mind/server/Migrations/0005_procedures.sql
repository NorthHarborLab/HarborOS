-- 流程只引用静态模板和实时工具契约, 禁止缓存提示词、模型答复与票据。
CREATE TABLE mind_procedures (
    account_id INTEGER NOT NULL,
    procedure_id TEXT NOT NULL,
    version INTEGER NOT NULL,
    generation INTEGER NOT NULL,
    workspace TEXT NOT NULL,
    engine TEXT NOT NULL,
    template TEXT NOT NULL,
    dependency TEXT NOT NULL,
    stage TEXT NOT NULL CHECK(stage IN ('observing','eligible','enabled','paused')),
    reason TEXT NOT NULL,
    expires_ms INTEGER NOT NULL,
    updated_ms INTEGER NOT NULL,
    PRIMARY KEY(account_id,procedure_id,version),
    UNIQUE(account_id,workspace,engine,template,version)
);
CREATE UNIQUE INDEX mind_procedure_active ON mind_procedures(account_id,workspace,engine,template)
    WHERE stage!='paused';

ALTER TABLE mind_plans ADD COLUMN path TEXT NOT NULL DEFAULT 'manual';
ALTER TABLE mind_plans ADD COLUMN procedure_id TEXT;
ALTER TABLE mind_plans ADD COLUMN procedure_version INTEGER;
ALTER TABLE mind_plans ADD COLUMN procedure_result TEXT;
ALTER TABLE mind_plans ADD COLUMN feedback_path TEXT;
ALTER TABLE mind_plans ADD COLUMN feedback_elapsed INTEGER;
ALTER TABLE mind_plans ADD COLUMN discarded INTEGER NOT NULL DEFAULT 0;
CREATE INDEX mind_procedure_runs ON mind_plans(account_id,procedure_id,procedure_version,procedure_result);

-- 一次只读任务只支持一个证据引用, 同一计划所有步骤均须独立复核。
CREATE TABLE mind_procedure_steps (
    account_id INTEGER NOT NULL,
    task TEXT NOT NULL,
    operation TEXT NOT NULL,
    plan_id TEXT NOT NULL,
    step INTEGER NOT NULL,
    PRIMARY KEY(account_id,task),
    UNIQUE(account_id,operation),
    UNIQUE(account_id,plan_id,step),
    FOREIGN KEY(account_id,plan_id) REFERENCES mind_plans(account_id,plan_id) ON DELETE CASCADE
);

-- 按计划而非回执条数计功。成功必须仍能追溯到每一步可信回执及用户批准。
CREATE VIEW mind_procedure_evidence AS
    SELECT p.account_id,p.plan_id,p.procedure_id,p.procedure_version,p.feedback_path AS path,
           p.procedure_result,p.updated_ms,p.feedback_elapsed AS elapsed
    FROM mind_plans p
    LEFT JOIN mind_procedure_steps s USING(account_id,plan_id)
    LEFT JOIN mind_reviews r ON r.account_id=s.account_id AND r.plan_id=s.plan_id
      AND r.operation=s.operation AND r.step=s.step AND r.attempt=0 AND r.outcome='approved'
    WHERE p.procedure_id IS NOT NULL AND p.feedback_path IS NOT NULL
    GROUP BY p.account_id,p.plan_id
    HAVING p.procedure_result!='approved' OR (p.stage='completed' AND COUNT(r.operation)=p.step+1);

-- 使所有在途版本退出快速路径。已发出的任务只能查账, 不能因暂停或删除自动重发。
CREATE TRIGGER mind_procedure_pause AFTER UPDATE OF stage ON mind_procedures
WHEN NEW.stage='paused' AND OLD.stage!='paused'
BEGIN
    UPDATE mind_plans SET path='replan',procedure_result='changed',discarded=1
    WHERE account_id=NEW.account_id AND procedure_id=NEW.procedure_id AND procedure_version=NEW.version
      AND procedure_result IS NULL AND stage IN ('sending','tracking','unknown');
    UPDATE mind_plans SET path='replan',procedure_result='changed',
        operation=CASE WHEN stage='ready' THEN lower(hex(randomblob(16))) ELSE operation END,
        reason=CASE WHEN stage IN ('ready','review') THEN 'replan' ELSE reason END,
        summary=CASE WHEN stage='review' THEN '' ELSE summary END,
        stage=CASE WHEN stage='review' THEN 'blocked' ELSE stage END
    WHERE account_id=NEW.account_id AND procedure_id=NEW.procedure_id
      AND procedure_version=NEW.version AND procedure_result IS NULL;
END;
CREATE TRIGGER mind_procedure_forget BEFORE DELETE ON mind_procedures
BEGIN
    UPDATE mind_procedures SET stage='paused' WHERE account_id=OLD.account_id
        AND procedure_id=OLD.procedure_id AND version=OLD.version;
    DELETE FROM mind_procedure_steps WHERE account_id=OLD.account_id AND plan_id IN (
        SELECT plan_id FROM mind_plans WHERE account_id=OLD.account_id
            AND procedure_id=OLD.procedure_id AND procedure_version=OLD.version);
    UPDATE mind_plans SET procedure_id=NULL,procedure_version=NULL,procedure_result=NULL,feedback_path=NULL,feedback_elapsed=NULL,path='replan'
        WHERE account_id=OLD.account_id AND procedure_id=OLD.procedure_id AND procedure_version=OLD.version;
END;
CREATE TRIGGER mind_procedure_revoke AFTER UPDATE OF auth_generation ON mind_accounts
WHEN NEW.auth_generation!=OLD.auth_generation
BEGIN
    DELETE FROM mind_procedures WHERE account_id=NEW.account_id;
END;
