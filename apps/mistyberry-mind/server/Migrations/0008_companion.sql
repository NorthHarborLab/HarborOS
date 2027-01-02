-- 每个项目独立选择是否启用预测。历史关联只保留笔记引用，不复制正文。
ALTER TABLE mind_accounts ADD COLUMN companion_version INTEGER NOT NULL DEFAULT 1;
CREATE TABLE mind_shadow_scopes (
    account_id INTEGER NOT NULL, project_id TEXT NOT NULL, enabled_ms INTEGER NOT NULL,
    PRIMARY KEY(account_id, project_id)
);
CREATE TABLE mind_replays (
    account_id INTEGER NOT NULL, project_id TEXT NOT NULL, generation INTEGER NOT NULL,
    replay_id TEXT NOT NULL, created_ms INTEGER NOT NULL,
    memory_id TEXT NOT NULL, memory_version INTEGER NOT NULL,
    commit_hash TEXT NOT NULL, commit_date TEXT NOT NULL, incident TEXT NOT NULL, incident_date TEXT NOT NULL,
    samples TEXT NOT NULL, original INTEGER NOT NULL, alternative INTEGER NOT NULL, deadline_ms INTEGER NOT NULL,
    PRIMARY KEY(account_id, replay_id),
    UNIQUE(account_id,project_id,memory_id,commit_hash,incident,incident_date),
    FOREIGN KEY(memory_id) REFERENCES mind_memories(memory_id) ON DELETE CASCADE
);
CREATE INDEX mind_replays_by_memory ON mind_replays(account_id,memory_id);
CREATE INDEX mind_replays_by_project ON mind_replays(account_id,project_id,created_ms DESC);

-- 预测与人工选择分开保存，揭示时以同一行的先验核对误差。
CREATE TABLE mind_shadow_journal (
    account_id INTEGER NOT NULL, replay_id TEXT NOT NULL, prediction TEXT NOT NULL,
    predicted_ms INTEGER NOT NULL, decision TEXT, decided_ms INTEGER,
    PRIMARY KEY(account_id,replay_id),
    FOREIGN KEY(account_id,replay_id) REFERENCES mind_replays(account_id,replay_id) ON DELETE CASCADE
);
CREATE VIEW mind_replay_sources AS
    SELECT m.account_id,m.auth_generation,m.project_id,m.memory_id,m.version,m.title,m.updated_at_ms,m.expires_at_ms
    FROM mind_memories m JOIN mind_accounts a USING(account_id)
    WHERE m.auth_generation=a.auth_generation AND m.status='active' AND m.purpose='journal'
        AND m.sensitivity='normal';
CREATE TRIGGER mind_replay_change AFTER UPDATE OF version,status,purpose,sensitivity ON mind_memories
WHEN NEW.version!=OLD.version OR NEW.status!='active' OR NEW.purpose!='journal' OR NEW.sensitivity!='normal'
BEGIN
    DELETE FROM mind_replays WHERE account_id=OLD.account_id AND memory_id=OLD.memory_id;
END;
CREATE TRIGGER mind_replay_revoke AFTER UPDATE OF auth_generation ON mind_accounts
WHEN NEW.auth_generation!=OLD.auth_generation
BEGIN
    DELETE FROM mind_shadow_scopes WHERE account_id=NEW.account_id;
    DELETE FROM mind_replays WHERE account_id=NEW.account_id;
    UPDATE mind_accounts SET companion_version=companion_version+1 WHERE account_id=NEW.account_id;
END;
