-- 独立保存并发上限, 保留已有偏好表和所有索引检查点。
CREATE TABLE processing_limits(
  account INTEGER PRIMARY KEY,
  media INTEGER NOT NULL DEFAULT 2 CHECK(media BETWEEN 1 AND 4),
  scan INTEGER NOT NULL DEFAULT 2 CHECK(scan BETWEEN 1 AND 4)
) STRICT;

-- 只从本账号队首取候选版本, 避免每个空位触发全库排序。
CREATE INDEX render_dispatch ON renders(account,done,asset);
