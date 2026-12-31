-- 前台决定按账号和代次串行，闲时整理按项目分别授权。
ALTER TABLE mind_accounts ADD COLUMN growth_rev INTEGER NOT NULL DEFAULT 1;
ALTER TABLE mind_accounts ADD COLUMN focus_start INTEGER NOT NULL DEFAULT 0;
ALTER TABLE mind_accounts ADD COLUMN focus_end INTEGER NOT NULL DEFAULT 0;
ALTER TABLE mind_accounts ADD COLUMN rest_until INTEGER NOT NULL DEFAULT 0;
ALTER TABLE mind_accounts ADD COLUMN quiet_until INTEGER NOT NULL DEFAULT 0;
ALTER TABLE mind_accounts ADD COLUMN mood_until INTEGER NOT NULL DEFAULT 0;
ALTER TABLE mind_accounts ADD COLUMN mood_delta REAL NOT NULL DEFAULT 0;
ALTER TABLE mind_memories ADD COLUMN archived_ms INTEGER;
ALTER TABLE mind_turns ADD COLUMN rating TEXT;
ALTER TABLE mind_turns ADD COLUMN rating_generation INTEGER;
UPDATE mind_turns SET rating_generation=context_generation;
ALTER TABLE mind_reviews ADD COLUMN feedback TEXT;

CREATE TABLE mind_growth_scopes(
 account_id INTEGER NOT NULL,project_id TEXT NOT NULL,allowance INTEGER NOT NULL DEFAULT 0,
 day INTEGER NOT NULL DEFAULT 0,used INTEGER NOT NULL DEFAULT 0,credits INTEGER NOT NULL DEFAULT 0,
 cursor INTEGER NOT NULL DEFAULT 0,last_run INTEGER NOT NULL DEFAULT 0,
 PRIMARY KEY(account_id,project_id)
);
CREATE TABLE mind_library(
 id TEXT PRIMARY KEY,account_id INTEGER NOT NULL,project_id TEXT NOT NULL,
 kind TEXT NOT NULL,title TEXT NOT NULL,body TEXT NOT NULL,
 source TEXT REFERENCES mind_memories(memory_id) ON DELETE CASCADE,
 source_version INTEGER,created_ms INTEGER NOT NULL,starred INTEGER NOT NULL DEFAULT 0,
 review TEXT,day TEXT NOT NULL DEFAULT '',excerpt TEXT NOT NULL DEFAULT ''
);
CREATE INDEX mind_library_scope ON mind_library(account_id,project_id,created_ms);
CREATE UNIQUE INDEX mind_library_origin ON mind_library(account_id,source,kind);
CREATE TABLE mind_gym(
 account_id INTEGER NOT NULL,project_id TEXT NOT NULL,replay_id TEXT NOT NULL,
 scenario TEXT NOT NULL,state TEXT NOT NULL,updated_ms INTEGER NOT NULL,
 PRIMARY KEY(account_id,replay_id),
 FOREIGN KEY(account_id,replay_id) REFERENCES mind_replays(account_id,replay_id) ON DELETE CASCADE
);
CREATE TABLE mind_quiet_actions(
 account_id INTEGER NOT NULL,id TEXT PRIMARY KEY,generation INTEGER NOT NULL,
 stage TEXT NOT NULL,created_ms INTEGER NOT NULL,updated_ms INTEGER NOT NULL,
 evidence INTEGER NOT NULL,reason TEXT NOT NULL,verdict TEXT
);
CREATE INDEX mind_quiet_current ON mind_quiet_actions(account_id,created_ms);
CREATE TABLE mind_drift(
 account_id INTEGER NOT NULL,created_ms INTEGER NOT NULL,reason TEXT NOT NULL,
 candor REAL NOT NULL,humor REAL NOT NULL,entropy REAL NOT NULL,empathy REAL NOT NULL,proactivity REAL NOT NULL
);
CREATE INDEX mind_drift_history ON mind_drift(account_id,created_ms);
CREATE TRIGGER mind_library_edit AFTER UPDATE ON mind_memories
WHEN OLD.version<>NEW.version OR NEW.status<>'active' OR NEW.locked=1 OR NEW.sensitivity<>'normal'
BEGIN
 DELETE FROM mind_library WHERE account_id=OLD.account_id AND source=OLD.memory_id;
END;
CREATE TRIGGER mind_growth_revoke AFTER UPDATE OF auth_generation ON mind_accounts
WHEN NEW.auth_generation<>OLD.auth_generation
BEGIN
 DELETE FROM mind_library WHERE account_id=NEW.account_id AND source IS NOT NULL;
 DELETE FROM mind_growth_scopes WHERE account_id=NEW.account_id;
 DELETE FROM mind_gym WHERE account_id=NEW.account_id;
 DELETE FROM mind_quiet_actions WHERE account_id=NEW.account_id;
 DELETE FROM mind_drift WHERE account_id=NEW.account_id;
 UPDATE mind_turns SET rating=NULL WHERE account_id=NEW.account_id;
 UPDATE mind_persona_profiles SET drift_candor=0,drift_humor=0,drift_entropy=0,drift_empathy=0,drift_proactivity=0 WHERE account_id=NEW.account_id;
 UPDATE mind_accounts SET growth_rev=growth_rev+1,focus_end=0,rest_until=0,quiet_until=0,mood_until=0,mood_delta=0 WHERE account_id=NEW.account_id;
END;
-- 分钟值只保留一小时，另按 UTC 日保存七天均值。
CREATE TABLE mind_daily(
 account_id INTEGER NOT NULL,day INTEGER NOT NULL,modulator TEXT NOT NULL,
 total REAL NOT NULL,n INTEGER NOT NULL,PRIMARY KEY(account_id,day,modulator)
);
CREATE TRIGGER mind_daily_sample AFTER INSERT ON mind_samples BEGIN
 INSERT INTO mind_daily VALUES(NEW.account_id,NEW.bucket/1440,NEW.modulator,NEW.value,1)
 ON CONFLICT(account_id,day,modulator) DO UPDATE SET total=total+NEW.value,n=n+1;
 DELETE FROM mind_daily WHERE account_id=NEW.account_id AND day<NEW.bucket/1440-6;
END;
CREATE TRIGGER mind_daily_change AFTER UPDATE OF value ON mind_samples BEGIN
 UPDATE mind_daily SET total=total+NEW.value-OLD.value WHERE account_id=NEW.account_id AND day=NEW.bucket/1440 AND modulator=NEW.modulator;
END;
CREATE TRIGGER mind_daily_revoke AFTER UPDATE OF auth_generation ON mind_accounts
WHEN NEW.auth_generation<>OLD.auth_generation BEGIN
 DELETE FROM mind_daily WHERE account_id=NEW.account_id;
END;
-- 只有明确的结算回执才能把未知成本记为零。
ALTER TABLE mind_turns ADD COLUMN billed INTEGER NOT NULL DEFAULT 0;
ALTER TABLE mind_turns ADD COLUMN executor TEXT;
ALTER TABLE mind_plans ADD COLUMN executor TEXT;
ALTER TABLE mind_reviews ADD COLUMN executor TEXT;
CREATE TRIGGER mind_review_executor AFTER INSERT ON mind_reviews BEGIN
 UPDATE mind_reviews SET executor=(SELECT executor FROM mind_plans WHERE account_id=NEW.account_id AND plan_id=NEW.plan_id)
 WHERE account_id=NEW.account_id AND operation=NEW.operation;
END;
-- 用户已清除的整理建议只允许在来源变更后重新生成。
ALTER TABLE mind_memories ADD COLUMN dismissed_version INTEGER;
