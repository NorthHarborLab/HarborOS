-- 人工判断跨索引代次保留, 删除用途或原件变化时作废
CREATE TABLE scene_feedback(
 asset INTEGER NOT NULL REFERENCES assets(asset_id) ON DELETE CASCADE,
 owner INTEGER NOT NULL REFERENCES semantic_settings(account) ON DELETE CASCADE,
 label TEXT NOT NULL, decision INTEGER NOT NULL CHECK(decision IN (-1,1)),
 PRIMARY KEY(asset,label)
);
CREATE TRIGGER scene_version AFTER UPDATE OF version,fingerprint ON assets
 WHEN NEW.version<>OLD.version OR NEW.fingerprint IS NOT OLD.fingerprint BEGIN
 DELETE FROM scene_feedback WHERE asset=NEW.asset_id;
END;
CREATE TRIGGER scene_revoke AFTER UPDATE OF derive,media,preview ON sources
 WHEN NOT NEW.derive OR NOT NEW.media OR NOT NEW.preview BEGIN
 DELETE FROM scene_feedback WHERE asset IN (SELECT asset_id FROM assets WHERE source=NEW.id);
END;
