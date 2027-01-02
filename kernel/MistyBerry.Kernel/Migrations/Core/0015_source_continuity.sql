-- 只有未过期的同一目录连续续签可关联整理结果, 此标识不能用于任何读取。
CREATE TABLE source_continuity(
    grant_id TEXT PRIMARY KEY REFERENCES source_grants(id) ON DELETE CASCADE ON UPDATE CASCADE,
    lineage TEXT NOT NULL UNIQUE
) WITHOUT ROWID;
INSERT INTO source_continuity SELECT id,id FROM source_grants;
CREATE TRIGGER source_first_generation AFTER INSERT ON source_grants BEGIN
    INSERT INTO source_continuity VALUES(NEW.id,NEW.id);
END;
CREATE TRIGGER source_break_continuity AFTER UPDATE OF id ON source_grants
WHEN OLD.expires_at_ms<=unixepoch('subsec')*1000 OR NEW.account_id<>OLD.account_id OR NEW.linux_uid<>OLD.linux_uid
  OR NEW.root<>OLD.root OR NEW.app_id<>OLD.app_id OR NEW.allow_media<OLD.allow_media
  OR NEW.allow_preview<OLD.allow_preview OR NEW.derive<OLD.derive OR NEW.large_video<OLD.large_video
BEGIN
    UPDATE source_continuity SET lineage=NEW.id WHERE grant_id=NEW.id;
END;
