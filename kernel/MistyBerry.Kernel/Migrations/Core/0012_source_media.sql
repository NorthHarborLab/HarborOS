ALTER TABLE source_grants ADD COLUMN allow_media INTEGER NOT NULL DEFAULT 0 CHECK(allow_media IN (0,1));
CREATE TABLE source_shares(
  id TEXT PRIMARY KEY,
  source_id TEXT NOT NULL REFERENCES source_grants(id) ON DELETE CASCADE ON UPDATE CASCADE,
  fingerprint TEXT NOT NULL,
  recipient INTEGER NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
  created INTEGER NOT NULL,
  UNIQUE(source_id,fingerprint,recipient)
);
CREATE INDEX received_media ON source_shares(recipient,created);
CREATE TRIGGER invalidate_media BEFORE UPDATE OF id ON source_grants
BEGIN
    DELETE FROM source_shares WHERE source_id=OLD.id;
END;
CREATE TRIGGER remove_received_media AFTER DELETE ON user_app_grants
BEGIN
    DELETE FROM source_shares WHERE recipient=OLD.account_id AND source_id IN
      (SELECT id FROM source_grants WHERE app_id=OLD.app_id);
END;
CREATE TRIGGER revoke_received_media AFTER UPDATE OF status,linux_uid ON accounts
WHEN NEW.status!='active' OR NEW.linux_uid IS NOT OLD.linux_uid
BEGIN
    DELETE FROM source_shares WHERE recipient=OLD.id;
END;
CREATE VIEW active_source_shares AS
SELECT s.*,g.account_id,g.app_id,g.username AS sender,a.username AS receiver
FROM source_shares s JOIN active_source_grants g ON g.id=s.source_id
JOIN app_capability_grants c ON c.app_id=g.app_id AND c.capability='service.local-files.share'
JOIN accounts a ON a.id=s.recipient AND a.status='active'
WHERE g.allow_media=1 AND g.allow_preview=1 AND g.expires_at_ms>unixepoch('subsec')*1000
AND (a.is_admin=1 OR EXISTS(SELECT 1 FROM user_app_grants WHERE account_id=a.id AND app_id=g.app_id));
