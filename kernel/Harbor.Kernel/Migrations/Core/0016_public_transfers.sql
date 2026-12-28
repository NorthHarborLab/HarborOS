-- 旧目录委托不能用于发布外链或开启收件区
ALTER TABLE source_grants ADD COLUMN allow_publish INTEGER NOT NULL DEFAULT 0 CHECK(allow_publish IN(0,1));
CREATE TABLE external_transfers(
 id TEXT PRIMARY KEY, digest TEXT NOT NULL UNIQUE,
 source_id TEXT NOT NULL REFERENCES source_grants(id) ON DELETE CASCADE,
 fingerprint TEXT, expires INTEGER NOT NULL,
 created INTEGER NOT NULL
);
CREATE INDEX external_by_source ON external_transfers(source_id);
CREATE TRIGGER drop_external_generation BEFORE UPDATE OF id ON source_grants
BEGIN DELETE FROM external_transfers WHERE source_id=OLD.id; END;
CREATE TRIGGER drop_external_capability AFTER DELETE ON app_capability_grants
WHEN OLD.capability='service.local-files.share'
BEGIN DELETE FROM external_transfers WHERE source_id IN (SELECT id FROM source_grants WHERE app_id=OLD.app_id); END;
CREATE VIEW active_external_transfers AS
SELECT e.*,g.account_id,g.app_id FROM external_transfers e JOIN active_source_grants g ON e.source_id=g.id
JOIN app_capability_grants c ON c.app_id=g.app_id AND c.capability='service.local-files.share'
WHERE g.allow_publish=1 AND g.derive=1 AND g.allow_media=1 AND g.allow_preview=1
AND g.expires_at_ms>unixepoch('subsec')*1000 AND e.expires>unixepoch('subsec')*1000;
