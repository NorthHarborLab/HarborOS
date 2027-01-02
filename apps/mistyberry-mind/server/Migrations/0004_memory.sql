-- 记忆域使用独立修订号。推理结束后只有此号未变才可提交。
ALTER TABLE mind_accounts ADD COLUMN memory_revision INTEGER NOT NULL DEFAULT 1;
ALTER TABLE mind_accounts ADD COLUMN memory_checkpoint TEXT NOT NULL DEFAULT '';
ALTER TABLE mind_memories ADD COLUMN project_id TEXT NOT NULL DEFAULT '';
ALTER TABLE mind_memories ADD COLUMN purpose TEXT NOT NULL DEFAULT 'chat';
ALTER TABLE mind_memories ADD COLUMN status TEXT NOT NULL DEFAULT 'active';
ALTER TABLE mind_memories ADD COLUMN conflict_with TEXT;
CREATE INDEX mind_memory_scope ON mind_memories(account_id, project_id, purpose, title, status);

-- 历史仅保留版本区间和出处。纠错时不再保留旧正文。
CREATE TABLE mind_memory_versions (
    account_id INTEGER NOT NULL,
    memory_id TEXT NOT NULL,
    version INTEGER NOT NULL,
    valid_from_ms INTEGER NOT NULL,
    valid_to_ms INTEGER NOT NULL,
    source_ref TEXT,
    PRIMARY KEY (account_id, memory_id, version)
);
CREATE TABLE mind_memory_evidence (
    account_id INTEGER NOT NULL,
    memory_id TEXT NOT NULL,
    version INTEGER NOT NULL,
    source_ref TEXT NOT NULL,
    recorded_at_ms INTEGER NOT NULL,
    PRIMARY KEY (account_id, memory_id, version, source_ref)
);
INSERT INTO mind_memory_evidence
    SELECT account_id, memory_id, version, COALESCE(source_ref,'manual-crystal'), updated_at_ms FROM mind_memories;

-- 只保存事件键的摘要用于去重。删除后清除指向条目的编号。
CREATE TABLE mind_memory_receipts (
    account_id INTEGER NOT NULL,
    event_key TEXT NOT NULL,
    memory_id TEXT,
    version INTEGER,
    PRIMARY KEY (account_id, event_key)
);
CREATE INDEX mind_receipts_by_memory ON mind_memory_receipts(account_id, memory_id);
CREATE TABLE mind_memory_edges (
    account_id INTEGER NOT NULL,
    origin TEXT NOT NULL,
    origin_version INTEGER NOT NULL,
    target TEXT NOT NULL,
    target_version INTEGER NOT NULL,
    source_ref TEXT NOT NULL,
    PRIMARY KEY (account_id, origin, target),
    CHECK (origin <> target)
);
CREATE INDEX mind_memory_inverse ON mind_memory_edges(account_id, target, origin);

CREATE TRIGGER mind_memory_changed AFTER UPDATE OF version ON mind_memories
WHEN OLD.version <> NEW.version BEGIN
    INSERT INTO mind_memory_versions VALUES(
        OLD.account_id, OLD.memory_id, OLD.version, OLD.created_at_ms, NEW.updated_at_ms, OLD.source_ref);
    DELETE FROM mind_memory_edges WHERE account_id=OLD.account_id AND (origin=OLD.memory_id OR target=OLD.memory_id);
    DELETE FROM mind_sanctuary_notes WHERE account_id=OLD.account_id AND source_ref='memory:'||OLD.memory_id;
    DELETE FROM mind_memory_evidence WHERE account_id=OLD.account_id AND memory_id=OLD.memory_id;
END;
CREATE TRIGGER mind_memory_deleted AFTER DELETE ON mind_memories BEGIN
    DELETE FROM mind_memory_edges WHERE account_id=OLD.account_id AND (origin=OLD.memory_id OR target=OLD.memory_id);
    DELETE FROM mind_sanctuary_notes WHERE account_id=OLD.account_id AND source_ref='memory:'||OLD.memory_id;
    DELETE FROM mind_memory_versions WHERE account_id=OLD.account_id AND memory_id=OLD.memory_id;
    DELETE FROM mind_memory_evidence WHERE account_id=OLD.account_id AND memory_id=OLD.memory_id;
    UPDATE mind_memory_receipts SET memory_id=NULL,version=NULL WHERE account_id=OLD.account_id AND memory_id=OLD.memory_id;
END;
CREATE TRIGGER mind_memory_drop_pending BEFORE DELETE ON mind_memories WHEN OLD.status='active' BEGIN
    DELETE FROM mind_memories WHERE account_id=OLD.account_id AND conflict_with=OLD.memory_id;
END;
