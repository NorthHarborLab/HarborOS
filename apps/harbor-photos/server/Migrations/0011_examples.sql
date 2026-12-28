-- 本机样本索引与人脸模型的特征空间隔离, 每个特征随原件版本删除
CREATE TABLE example_sessions(account INTEGER PRIMARY KEY, generation TEXT NOT NULL);
CREATE TABLE example_vectors(
  asset INTEGER PRIMARY KEY REFERENCES assets(asset_id) ON DELETE CASCADE,
  feature BLOB NOT NULL CHECK(length(feature)=1024)
);
