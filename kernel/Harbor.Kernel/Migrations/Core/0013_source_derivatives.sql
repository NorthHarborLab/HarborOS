ALTER TABLE source_grants ADD COLUMN derive INTEGER NOT NULL DEFAULT 0 CHECK(derive IN(0,1));
ALTER TABLE source_grants ADD COLUMN large_video INTEGER NOT NULL DEFAULT 0 CHECK(large_video IN(0,1));
CREATE TABLE source_collections(
 id TEXT PRIMARY KEY, owner INTEGER NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
 app_id TEXT NOT NULL REFERENCES installed_apps(app_id) ON DELETE CASCADE,
 collection TEXT NOT NULL, name TEXT NOT NULL, recipient INTEGER NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
 created INTEGER NOT NULL, UNIQUE(owner,app_id,collection,recipient)
);
CREATE TABLE source_members(
 id TEXT PRIMARY KEY, policy TEXT NOT NULL REFERENCES source_collections(id) ON DELETE CASCADE,
 source_id TEXT NOT NULL REFERENCES source_grants(id) ON DELETE CASCADE,
 fingerprint TEXT NOT NULL, UNIQUE(policy,source_id,fingerprint)
);
CREATE TRIGGER drop_collection_generation BEFORE UPDATE OF id ON source_grants
BEGIN DELETE FROM source_members WHERE source_id=OLD.id; END;
CREATE TRIGGER drop_collection_user AFTER DELETE ON user_app_grants
BEGIN DELETE FROM source_collections WHERE (owner=OLD.account_id OR recipient=OLD.account_id) AND app_id=OLD.app_id; END;
CREATE TRIGGER drop_collection_account AFTER UPDATE OF status,linux_uid,is_admin ON accounts
WHEN NEW.status!='active' OR NEW.linux_uid IS NOT OLD.linux_uid OR NEW.is_admin<OLD.is_admin
BEGIN DELETE FROM source_collections WHERE owner=OLD.id OR recipient=OLD.id; END;
CREATE TRIGGER drop_collection_package AFTER UPDATE OF publisher_key_id,enabled ON installed_apps
WHEN NEW.enabled=0 OR NEW.publisher_key_id!=OLD.publisher_key_id
BEGIN DELETE FROM source_collections WHERE app_id=OLD.app_id; END;
CREATE TRIGGER drop_collection_capability AFTER DELETE ON app_capability_grants
WHEN OLD.capability IN ('service.local-files.sources','service.local-files.share')
BEGIN DELETE FROM source_collections WHERE app_id=OLD.app_id; END;
DROP VIEW active_source_shares;
CREATE VIEW active_source_shares AS
WITH links(id,source_id,fingerprint,recipient,created,policy,collection,name,owner,app) AS (
 SELECT id,source_id,fingerprint,recipient,created,NULL,NULL,NULL,NULL,NULL FROM source_shares
 UNION ALL
 SELECT m.id,m.source_id,m.fingerprint,c.recipient,c.created,c.id,c.collection,c.name,c.owner,c.app_id
 FROM source_members m JOIN source_collections c ON c.id=m.policy
)
SELECT s.*,g.account_id,g.app_id,g.username AS sender,a.username AS receiver
FROM links s JOIN active_source_grants g ON g.id=s.source_id
JOIN app_capability_grants c ON c.app_id=g.app_id AND c.capability='service.local-files.share'
JOIN accounts a ON a.id=s.recipient AND a.status='active'
WHERE (s.owner IS NULL OR (s.owner=g.account_id AND s.app=g.app_id))
AND g.allow_media=1 AND g.allow_preview=1 AND g.expires_at_ms>unixepoch('subsec')*1000
AND (a.is_admin=1 OR EXISTS(SELECT 1 FROM user_app_grants WHERE account_id=a.id AND app_id=g.app_id));
