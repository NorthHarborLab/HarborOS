-- 每个可见版本仅保留最近一次 JPEG 写回的摘要和片段边界, 原件和 XMP 正文只在 .bak 中。
CREATE TABLE jpeg_recovery(
  asset INTEGER PRIMARY KEY REFERENCES assets(asset_id) ON DELETE CASCADE,
  account INTEGER NOT NULL, operation TEXT NOT NULL UNIQUE,
  phase TEXT NOT NULL CHECK(phase IN ('writing','written','restoring','restored')),
  original_key TEXT NOT NULL, updated_key TEXT, backup TEXT, restored_key TEXT, restored_backup TEXT,
  original_digest TEXT NOT NULL, updated_digest TEXT NOT NULL,
  original_size INTEGER NOT NULL, start INTEGER NOT NULL, removed INTEGER NOT NULL, inserted INTEGER NOT NULL
);
-- 外链在内核登记的实际授权为准, 已发起的撤销需在下次读取授权时核对未完成的本地分片清理。
CREATE TABLE link_revocations(
  account INTEGER NOT NULL, link TEXT NOT NULL, completed INTEGER NOT NULL DEFAULT 0,
  PRIMARY KEY(account,link)
) WITHOUT ROWID;
-- 索引切换和退回与其回执在同一 SQLite 事务, 不保存向量副本和查询词。
CREATE TABLE semantic_transitions(
  account INTEGER NOT NULL REFERENCES semantic_settings(account) ON DELETE CASCADE,
  action TEXT NOT NULL, ticket TEXT NOT NULL, resulting TEXT NOT NULL, at INTEGER NOT NULL DEFAULT (unixepoch()),
  PRIMARY KEY(account,action,ticket)
);
