-- 保存已批准的特征空间定义, 旧版以组合摘要标识的模型采用相同处理链
CREATE TABLE semantic_profiles(
 id TEXT PRIMARY KEY, package_sha256 TEXT NOT NULL, vocabulary_sha256 TEXT NOT NULL,
 weights_sha256 TEXT NOT NULL, image TEXT NOT NULL, text TEXT NOT NULL, dimensions INTEGER NOT NULL,
 encoding TEXT NOT NULL
);
INSERT INTO semantic_profiles VALUES(
 'clip-zh-f2690486-v1',
 'bd75faefa22160d592a6de6edb8c7f8f9eaa2460bf1faa490cc5885dbafb5ed8',
 '45bbac6b341c319adc98a532532882e91a9cefc0329aa57bac9ae761c27b291c',
 'a2c2849329eafb24100acec5a9421a39f8cb445296444c5c98855b69e5e7a751',
 'RGB P6 bicubic 224x224 CHW /255 mean=0.48145466,0.4578275,0.40821073 std=0.26862954,0.26130258,0.27577711',
 'NFD lower strip-Mn BasicTokenizer WordPiece 21128 CLS=101 SEP=102 UNK=100 max=52',
 512,'unit-f32le-v1'
);
UPDATE semantic_settings SET model='clip-zh-f2690486-v1'
 WHERE model=(SELECT package_sha256 FROM semantic_profiles);
-- 这里的 ADD COLUMN 不附加 CHECK。由下方触发器约束切换状态，避免旧库校验返回
-- 中间结果集导致驱动忽略整段迁移中后续 SQL 的错误。中断回滚见 SemanticGenerationTests。
ALTER TABLE semantic_settings ADD COLUMN active INTEGER NOT NULL DEFAULT 0;
ALTER TABLE semantic_settings ADD COLUMN building_generation INTEGER;
ALTER TABLE semantic_settings ADD COLUMN backup INTEGER NOT NULL DEFAULT 0;

CREATE TRIGGER semantic_transition BEFORE UPDATE OF active,backup,building_generation ON semantic_settings
 WHEN NEW.active NOT IN (0,1) OR NEW.backup NOT IN (0,1)
 OR (NEW.backup AND NEW.building_generation IS NOT NULL)
 BEGIN SELECT RAISE(ABORT,'invalid semantic state'); END;

DROP TRIGGER semantic_hide;
DROP TRIGGER semantic_hide_first;
DROP TRIGGER semantic_invalidate;
CREATE TABLE semantic_vectors(
 asset INTEGER NOT NULL REFERENCES assets(asset_id) ON DELETE CASCADE,
 owner INTEGER NOT NULL REFERENCES semantic_settings(account) ON DELETE CASCADE,
 slot INTEGER NOT NULL CHECK(slot IN (0,1)),
 feature BLOB NOT NULL CHECK(length(feature)=2048),
 category INTEGER CHECK(category BETWEEN 0 AND 27),
 PRIMARY KEY(asset,slot)
);
INSERT INTO semantic_vectors SELECT asset,owner,0,feature,category FROM semantic_images;
DROP TABLE semantic_images;
CREATE INDEX semantic_owner ON semantic_vectors(owner,slot,category);
CREATE VIEW semantic_images AS
 SELECT i.asset,i.owner,i.feature,i.category FROM semantic_vectors i
 JOIN semantic_settings o ON o.account=i.owner AND o.active=i.slot;
-- 仅单列已耗尽重试的原图解码失败项。已有向量、临时失败、授权或模型错误均不得跳过。
CREATE VIEW semantic_unreadable AS
 SELECT r.asset FROM renders r JOIN photo_details d ON d.asset=r.asset
 WHERE r.failures>=4 AND (r.done&1)=0 AND d.failure IN ('decode','avif')
 AND NOT EXISTS(SELECT 1 FROM semantic_vectors i WHERE i.asset=r.asset);
CREATE VIEW semantic_writers AS
 SELECT a.asset,a.source,a.fingerprint,a.owner,a.model,coalesce(o.building_generation,o.generation) AS generation,
 CASE WHEN o.building_generation IS NULL THEN o.active ELSE 1-o.active END AS slot
 FROM semantic_assets a JOIN semantic_settings o ON o.account=a.owner
 WHERE NOT EXISTS(SELECT 1 FROM semantic_unreadable u WHERE u.asset=a.asset);

CREATE TRIGGER semantic_invalidate AFTER DELETE ON semantic_vectors
 WHEN EXISTS(SELECT 1 FROM semantic_settings WHERE account=OLD.owner
             AND OLD.slot=CASE WHEN building_generation IS NULL THEN active ELSE 1-active END) BEGIN
 UPDATE renders SET done=done&~256 WHERE asset=OLD.asset;
END;
CREATE TRIGGER semantic_hide AFTER UPDATE ON privacy_checks WHEN NEW.state NOT IN ('ordinary','safe') BEGIN
 DELETE FROM semantic_vectors WHERE asset=NEW.asset;
 DELETE FROM semantic_retries WHERE asset=NEW.asset;
END;
CREATE TRIGGER semantic_hide_first AFTER INSERT ON privacy_checks WHEN NEW.state NOT IN ('ordinary','safe') BEGIN
 DELETE FROM semantic_vectors WHERE asset=NEW.asset;
 DELETE FROM semantic_retries WHERE asset=NEW.asset;
END;
CREATE TRIGGER semantic_revoke AFTER UPDATE OF derive,media,preview ON sources
 WHEN NOT NEW.derive OR NOT NEW.media OR NOT NEW.preview BEGIN
 DELETE FROM semantic_vectors WHERE asset IN (SELECT asset_id FROM assets WHERE source=NEW.id);
 DELETE FROM semantic_retries WHERE asset IN (SELECT asset_id FROM assets WHERE source=NEW.id);
END;
