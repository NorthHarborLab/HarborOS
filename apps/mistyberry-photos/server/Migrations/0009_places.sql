-- 地名仅关联已授权的标签记录, 原件版本失效或关闭地点分类时级联删除
CREATE TABLE place_names(
  asset INTEGER PRIMARY KEY REFERENCES media_labels(asset) ON DELETE CASCADE,
  name TEXT NOT NULL CHECK(length(name) BETWEEN 1 AND 100)
);
CREATE INDEX labels_by_place ON media_labels(place) WHERE place IS NOT NULL;
CREATE TRIGGER forget_place AFTER UPDATE OF place ON media_labels
WHEN NEW.place IS NOT OLD.place BEGIN
  DELETE FROM place_names WHERE asset=OLD.asset;
END;
