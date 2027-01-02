-- 原件来件独立计费, 旧收集仅有去元数据预览
ALTER TABLE transfer_inbox ADD COLUMN original BLOB;
ALTER TABLE transfer_inbox ADD COLUMN extension TEXT CHECK(extension IN('.jpg','.png','.webp','.heic','.heif','.avif','.mov','.mp4'));
-- received 为空时为已完成回执, 不再保存分片, 严格按目录代次和只写链接隔离
CREATE TABLE backup_parts(
 source TEXT NOT NULL REFERENCES sources(id) ON DELETE CASCADE,
 link TEXT NOT NULL, upload TEXT NOT NULL, digest TEXT NOT NULL,
 total INTEGER NOT NULL CHECK(total BETWEEN 1 AND 67108864),
 expires INTEGER NOT NULL, touched INTEGER NOT NULL, received INTEGER,
 PRIMARY KEY(link,upload)
) WITHOUT ROWID;
CREATE INDEX backup_source ON backup_parts(source);
CREATE TABLE backup_chunks(
 link TEXT NOT NULL, upload TEXT NOT NULL, offset INTEGER NOT NULL,
 data BLOB NOT NULL CHECK(length(data)=1048576),
 PRIMARY KEY(link,upload,offset),
 FOREIGN KEY(link,upload) REFERENCES backup_parts(link,upload) ON DELETE CASCADE
) WITHOUT ROWID;
-- 撤回与在途投递并发时阻止重建部分上传
CREATE TABLE backup_revoked(link TEXT PRIMARY KEY, expires INTEGER NOT NULL);
-- 在途文件自首片起预留全部原件容量和 512 KiB 审核预览
CREATE VIEW backup_storage AS
 SELECT s.account,length(i.image)+length(i.original) AS bytes
 FROM transfer_inbox i JOIN sources s ON i.source=s.id WHERE i.original IS NOT NULL
 UNION ALL
 SELECT s.account,b.total+524288 FROM backup_parts b JOIN sources s ON b.source=s.id
 WHERE b.received IS NOT NULL;
