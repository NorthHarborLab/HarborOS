-- 模型文件不是运行授权, 关闭会清空本账号索引以及后台完成标记
CREATE TABLE semantic_settings(account INTEGER PRIMARY KEY, generation INTEGER NOT NULL, model TEXT NOT NULL);
CREATE TABLE semantic_images(
 asset INTEGER PRIMARY KEY REFERENCES assets(asset_id) ON DELETE CASCADE,
 owner INTEGER NOT NULL REFERENCES semantic_settings(account) ON DELETE CASCADE,
 feature BLOB NOT NULL CHECK(length(feature)=2048),
 category INTEGER CHECK(category BETWEEN 0 AND 27)
);
CREATE INDEX semantic_owner ON semantic_images(owner,category);
-- 图文模型失败不能推迟同一资产的文字识别, 也不能被其他阶段的成功清除
CREATE TABLE semantic_retries(
 asset INTEGER PRIMARY KEY REFERENCES assets(asset_id) ON DELETE CASCADE,
 owner INTEGER NOT NULL REFERENCES semantic_settings(account) ON DELETE CASCADE,
 failures INTEGER NOT NULL CHECK(failures BETWEEN 1 AND 4), retry INTEGER NOT NULL
);

CREATE VIEW semantic_assets AS
 SELECT a.asset_id AS asset,a.source,a.fingerprint AS fingerprint,s.account AS owner,o.generation,o.model
 FROM visible_assets a JOIN sources s ON s.id=a.source JOIN semantic_settings o ON o.account=s.account
 WHERE s.derive AND s.media AND s.preview AND s.expires>unixepoch('subsec')*1000
 AND a.fingerprint IS NOT NULL AND NOT a.video;
CREATE TRIGGER semantic_reset AFTER DELETE ON semantic_settings BEGIN
 UPDATE renders SET done=done&~256 WHERE account=OLD.account;
END;
CREATE TRIGGER semantic_invalidate AFTER DELETE ON semantic_images BEGIN
 UPDATE renders SET done=done&~256 WHERE asset=OLD.asset;
END;
CREATE TRIGGER semantic_hide AFTER UPDATE ON privacy_checks WHEN NEW.state NOT IN ('ordinary','safe') BEGIN
 DELETE FROM semantic_images WHERE asset=NEW.asset;
 DELETE FROM semantic_retries WHERE asset=NEW.asset;
END;
CREATE TRIGGER semantic_hide_first AFTER INSERT ON privacy_checks WHEN NEW.state NOT IN ('ordinary','safe') BEGIN
 DELETE FROM semantic_images WHERE asset=NEW.asset;
 DELETE FROM semantic_retries WHERE asset=NEW.asset;
END;
