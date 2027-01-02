-- 每账号仅允许一份待演练副本，结束后仅保留结果，不保留条目正文。
CREATE TABLE mind_drill (
    account_id INTEGER PRIMARY KEY REFERENCES mind_accounts(account_id) ON DELETE CASCADE,
    source_ids TEXT NOT NULL,
    backup BLOB,
    checksum TEXT NOT NULL,
    query_checksum TEXT NOT NULL,
    entry_count INTEGER NOT NULL,
    state TEXT NOT NULL,
    updated_ms INTEGER NOT NULL
);
CREATE TRIGGER mind_drill_generation AFTER UPDATE OF auth_generation ON mind_accounts
WHEN OLD.auth_generation <> NEW.auth_generation BEGIN
    DELETE FROM mind_drill WHERE account_id=OLD.account_id;
END;
CREATE TRIGGER mind_drill_edit AFTER UPDATE ON mind_memories BEGIN
    DELETE FROM mind_drill WHERE account_id=OLD.account_id AND instr(source_ids, '|' || OLD.memory_id || '|') > 0;
END;
CREATE TRIGGER mind_drill_delete AFTER DELETE ON mind_memories BEGIN
    DELETE FROM mind_drill WHERE account_id=OLD.account_id AND instr(source_ids, '|' || OLD.memory_id || '|') > 0;
END;
