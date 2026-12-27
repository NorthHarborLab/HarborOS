-- 每次授权生成新的引用, 撤销后原引用永不复用
CREATE TABLE source_grants (
    id TEXT PRIMARY KEY,
    account_id INTEGER NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    linux_uid INTEGER NOT NULL,
    app_id TEXT NOT NULL REFERENCES installed_apps(app_id) ON DELETE CASCADE,
    root TEXT NOT NULL,
    expires_at_ms INTEGER NOT NULL,
    allow_preview INTEGER NOT NULL DEFAULT 0 CHECK(allow_preview IN (0,1)),
    UNIQUE(account_id,app_id,root)
);

CREATE VIEW active_source_grants AS
SELECT g.*,a.username FROM source_grants g
JOIN accounts a ON a.id=g.account_id AND a.status='active' AND a.linux_uid=g.linux_uid
JOIN installed_apps client ON client.app_id=g.app_id AND client.enabled=1
JOIN installed_apps provider ON provider.app_id='local-files' AND provider.enabled=1
JOIN app_capability_grants c ON c.app_id=g.app_id AND c.capability='service.local-files.sources'
WHERE (a.is_admin=1 OR (
    EXISTS(SELECT 1 FROM user_app_grants WHERE account_id=a.id AND app_id=client.app_id)
    AND EXISTS(SELECT 1 FROM user_app_grants WHERE account_id=a.id AND app_id=provider.app_id)
));

CREATE TRIGGER expire_source_access AFTER DELETE ON user_app_grants
BEGIN
    DELETE FROM source_grants WHERE account_id=OLD.account_id AND (app_id=OLD.app_id OR OLD.app_id='local-files');
END;

CREATE TRIGGER expire_source_account AFTER UPDATE OF status,linux_uid,is_admin ON accounts
WHEN NEW.status!='active' OR NEW.linux_uid IS NOT OLD.linux_uid OR NEW.is_admin<OLD.is_admin
BEGIN
    DELETE FROM source_grants WHERE account_id=OLD.id;
END;

CREATE TRIGGER expire_source_package AFTER UPDATE OF enabled,publisher_key_id ON installed_apps
WHEN NEW.enabled=0 OR NEW.publisher_key_id!=OLD.publisher_key_id
BEGIN
    DELETE FROM source_grants WHERE app_id=OLD.app_id OR OLD.app_id='local-files';
END;

CREATE TRIGGER expire_source_provider AFTER DELETE ON installed_apps WHEN OLD.app_id='local-files'
BEGIN
    DELETE FROM source_grants;
END;
