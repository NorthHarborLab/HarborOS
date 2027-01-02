-- 讨论区按精确共享引用隔离, 不记录路径、姓名或媒体正文
CREATE TABLE share_notes(
 id TEXT PRIMARY KEY,
 share TEXT NOT NULL,
 policy TEXT,
 author INTEGER NOT NULL,
 owner INTEGER NOT NULL CHECK(owner IN (0,1)),
 body TEXT NOT NULL CHECK(length(body) BETWEEN 1 AND 500),
 created INTEGER NOT NULL
);
CREATE INDEX share_notes_by_item ON share_notes(share,created);
CREATE INDEX share_notes_by_policy ON share_notes(policy) WHERE policy IS NOT NULL;
-- 收件区与媒体索引相互独立, 只保留经过格式检查与重新编码的图像
CREATE TABLE transfer_inbox(
 id TEXT PRIMARY KEY,
 source TEXT NOT NULL REFERENCES sources(id) ON DELETE CASCADE,
 link TEXT NOT NULL,
 received INTEGER NOT NULL,
 image BLOB NOT NULL
);
CREATE INDEX transfer_inbox_by_source ON transfer_inbox(source,received);
