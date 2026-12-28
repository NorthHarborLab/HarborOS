-- 已发布条目沿用逐账号原件读取许可, 过期后视图立即拒绝新请求
ALTER TABLE source_shares ADD COLUMN expires INTEGER NOT NULL DEFAULT 0 CHECK(expires>=0);
ALTER TABLE source_shares ADD COLUMN role TEXT NOT NULL DEFAULT 'viewer' CHECK(role IN ('viewer','commenter'));
ALTER TABLE source_shares ADD COLUMN download INTEGER NOT NULL DEFAULT 1 CHECK(download IN (0,1));
ALTER TABLE source_collections ADD COLUMN expires INTEGER NOT NULL DEFAULT 0 CHECK(expires>=0);
ALTER TABLE source_collections ADD COLUMN role TEXT NOT NULL DEFAULT 'viewer' CHECK(role IN ('viewer','commenter'));
ALTER TABLE source_collections ADD COLUMN download INTEGER NOT NULL DEFAULT 1 CHECK(download IN (0,1));
DROP VIEW active_source_shares;
CREATE VIEW active_source_shares AS
WITH links(id,source_id,fingerprint,recipient,created,policy,collection,name,owner,app,expires,role,download) AS (
 SELECT id,source_id,fingerprint,recipient,created,NULL,NULL,NULL,NULL,NULL,expires,role,download FROM source_shares
 UNION ALL
 SELECT m.id,m.source_id,m.fingerprint,c.recipient,c.created,c.id,c.collection,c.name,c.owner,c.app_id,c.expires,c.role,c.download
 FROM source_members m JOIN source_collections c ON c.id=m.policy
)
SELECT s.*,g.account_id,g.app_id,g.username AS sender,a.username AS receiver
FROM links s JOIN active_source_grants g ON g.id=s.source_id
JOIN app_capability_grants c ON c.app_id=g.app_id AND c.capability='service.local-files.share'
JOIN accounts a ON a.id=s.recipient AND a.status='active'
WHERE (s.owner IS NULL OR (s.owner=g.account_id AND s.app=g.app_id))
AND g.allow_media=1 AND g.allow_preview=1 AND g.expires_at_ms>unixepoch('subsec')*1000
AND (s.expires=0 OR s.expires>unixepoch('subsec')*1000)
AND (a.is_admin=1 OR EXISTS(SELECT 1 FROM user_app_grants WHERE account_id=a.id AND app_id=g.app_id));

-- 自动集合仅在发布时的目录授权代次内更新, 接收人和角色始终由在途发布者控制
ALTER TABLE source_collections ADD COLUMN automatic_zone TEXT;
ALTER TABLE source_collections ADD COLUMN bound_sources TEXT CHECK(bound_sources IS NULL OR json_valid(bound_sources));
UPDATE source_collections SET bound_sources=(
  SELECT json_group_array(g.id) FROM active_source_grants g
  WHERE g.app_id=source_collections.app_id AND g.account_id=source_collections.owner
    AND g.allow_media=1 AND g.allow_preview=1 AND g.expires_at_ms>unixepoch('subsec')*1000
);
CREATE VIEW active_automatic_collections AS
SELECT c.*,
  (SELECT json_group_array(json_object('id',g.id)) FROM active_source_grants g
   WHERE g.app_id=c.app_id AND g.account_id=c.owner AND g.allow_media=1 AND g.allow_preview=1
   AND g.id IN (SELECT value FROM json_each(c.bound_sources)) AND g.expires_at_ms>unixepoch('subsec')*1000) AS grants
FROM source_collections c JOIN accounts a ON a.id=c.recipient AND a.status='active'
WHERE c.automatic_zone IS NOT NULL AND (c.expires=0 OR c.expires>unixepoch('subsec')*1000)
AND (a.is_admin=1 OR EXISTS(SELECT 1 FROM user_app_grants WHERE account_id=a.id AND app_id=c.app_id));
