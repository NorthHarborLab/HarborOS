CREATE TABLE privacy_options(
 account INTEGER PRIMARY KEY,flags INTEGER NOT NULL,threshold INTEGER NOT NULL,
 words TEXT NOT NULL,revision INTEGER NOT NULL
);
CREATE TABLE privacy_checks(
 asset INTEGER PRIMARY KEY REFERENCES assets(asset_id) ON DELETE CASCADE,
 revision INTEGER NOT NULL,risk INTEGER NOT NULL,state TEXT NOT NULL
);
CREATE VIEW privacy_scope AS
 SELECT a.asset_id AS asset,s.account AS owner,coalesce(o.revision,0) AS revision,coalesce(c.risk,0) AS risk,
 CASE WHEN c.state IN ('ordinary','ignore','manual') THEN c.state
      WHEN coalesce(o.flags,0)&3=0 OR (a.video AND (o.flags&4)=0) THEN 'safe'
      WHEN c.revision=o.revision THEN c.state ELSE 'waiting' END AS state
 FROM assets a JOIN sources s ON a.source=s.id LEFT JOIN privacy_options o ON o.account=s.account
 LEFT JOIN privacy_checks c ON c.asset=a.asset_id;
CREATE VIEW visible_assets AS SELECT a.* FROM assets a JOIN privacy_scope v ON v.asset=a.asset_id
 WHERE v.state IN ('safe','ordinary');
CREATE TABLE vault_keys(account INTEGER PRIMARY KEY,header TEXT NOT NULL,verifier BLOB NOT NULL);
CREATE TABLE vault_items(
 account INTEGER NOT NULL REFERENCES vault_keys(account),id TEXT NOT NULL,meta TEXT NOT NULL,
 total INTEGER NOT NULL,ready INTEGER NOT NULL DEFAULT 0,created INTEGER NOT NULL DEFAULT (unixepoch()),
 PRIMARY KEY(account,id)
) WITHOUT ROWID;
CREATE TABLE vault_parts(
 account INTEGER NOT NULL,id TEXT NOT NULL,part INTEGER NOT NULL,data BLOB NOT NULL,
 PRIMARY KEY(account,id,part),FOREIGN KEY(account,id) REFERENCES vault_items(account,id) ON DELETE CASCADE
) WITHOUT ROWID;
-- 仅持久化不含路径的版本排除项, 续签和同一物理文件重命名都不能恢复普通索引
CREATE TABLE sealed_versions(account INTEGER NOT NULL,fingerprint TEXT NOT NULL,physical TEXT,version TEXT NOT NULL,
 PRIMARY KEY(account,fingerprint)) WITHOUT ROWID;
CREATE INDEX sealed_node ON sealed_versions(account,physical,version);
CREATE TRIGGER exclude_sealed BEFORE INSERT ON assets
WHEN EXISTS(SELECT 1 FROM sealed_versions x JOIN sources s ON x.account=s.account WHERE s.id=NEW.source
 AND (x.fingerprint=NEW.fingerprint OR (x.physical=NEW.physical AND x.version=NEW.version)))
BEGIN SELECT RAISE(IGNORE); END;

-- 用户对单项点击重试时清除指数退避
CREATE TRIGGER privacy_retry AFTER UPDATE ON privacy_checks WHEN NEW.state='reset' BEGIN
 UPDATE renders SET failures=0,retry=0 WHERE asset=NEW.asset;
END;
CREATE TRIGGER privacy_retry_first AFTER INSERT ON privacy_checks WHEN NEW.state='reset' BEGIN
 UPDATE renders SET failures=0,retry=0 WHERE asset=NEW.asset;
END;

-- 让已缓存的向量页和正在进行的查询随可见性同步失效
CREATE TRIGGER privacy_begin AFTER INSERT ON privacy_options BEGIN
 UPDATE sources SET revision=revision+1 WHERE account=NEW.account;
END;
CREATE TRIGGER privacy_change AFTER UPDATE ON privacy_options BEGIN
 UPDATE sources SET revision=revision+1 WHERE account=NEW.account;
END;
CREATE TRIGGER privacy_checked AFTER INSERT ON privacy_checks BEGIN
 UPDATE sources SET revision=revision+1 WHERE id=(SELECT source FROM assets WHERE asset_id=NEW.asset);
END;
CREATE TRIGGER privacy_corrected AFTER UPDATE ON privacy_checks BEGIN
 UPDATE sources SET revision=revision+1 WHERE id=(SELECT source FROM assets WHERE asset_id=NEW.asset);
END;
