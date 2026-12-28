ALTER TABLE sources ADD COLUMN lineage TEXT;
ALTER TABLE sources ADD COLUMN volume TEXT;
ALTER TABLE sources ADD COLUMN media INTEGER NOT NULL DEFAULT 0;
ALTER TABLE sources ADD COLUMN preview INTEGER NOT NULL DEFAULT 0;
UPDATE sources SET lineage=id,cursor='start',due=0;
CREATE INDEX source_lineage ON sources(account,lineage);
ALTER TABLE assets ADD COLUMN physical TEXT;
ALTER TABLE assets ADD COLUMN pending_key TEXT;
-- 首次升级后可能先续签再扫描, 旧节点的核验基准不能依附于新授权的空完成时间
ALTER TABLE assets ADD COLUMN legacy_completed INTEGER NOT NULL DEFAULT 0;
UPDATE assets SET legacy_completed=(SELECT completed FROM sources WHERE id=assets.source);
CREATE INDEX asset_physical ON assets(physical,version) WHERE physical IS NOT NULL;
-- 只有完整批次可写入正式表, 代次替换或撤销时级联清理未提交的临时清单
CREATE TABLE pending_entries(
  source TEXT NOT NULL REFERENCES sources(id) ON DELETE CASCADE,
  path TEXT NOT NULL, version TEXT NOT NULL, fingerprint TEXT, physical TEXT, changed INTEGER,
  PRIMARY KEY(source,path)
) WITHOUT ROWID;
CREATE INDEX pending_physical ON pending_entries(physical,version) WHERE physical IS NOT NULL;
CREATE TABLE pending_removed(
  source TEXT NOT NULL REFERENCES sources(id) ON DELETE CASCADE,
  fingerprint TEXT NOT NULL, PRIMARY KEY(source,fingerprint)
) WITHOUT ROWID;
