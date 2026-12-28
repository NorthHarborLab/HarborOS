-- 人脸编号独立于照片和人物, 合并同一照片中的两个人时保留两条观测
DROP TRIGGER remove_unused_person;
DROP INDEX matches_by_person;
ALTER TABLE people ADD COLUMN alias TEXT;
ALTER TABLE people ADD COLUMN hidden INTEGER NOT NULL DEFAULT 0;
ALTER TABLE people ADD COLUMN cover TEXT;
ALTER TABLE face_matches RENAME TO old_face_matches;
CREATE TABLE face_matches(
  face TEXT PRIMARY KEY,
  asset INTEGER NOT NULL REFERENCES assets(asset_id) ON DELETE CASCADE,
  person TEXT NOT NULL REFERENCES people(id) ON DELETE CASCADE,
  model TEXT NOT NULL, descriptor BLOB CHECK(length(descriptor)=512),
  crop TEXT NOT NULL CHECK(json_valid(crop)),
  confirmed INTEGER NOT NULL DEFAULT 0,
  ignored INTEGER NOT NULL DEFAULT 0,
  suggestion TEXT REFERENCES people(id) ON DELETE SET NULL
);
INSERT INTO face_matches(face,asset,person,model,descriptor,crop,confirmed)
  SELECT lower(hex(randomblob(16))),asset,person,model,descriptor,crop,1 FROM old_face_matches;
DROP TABLE old_face_matches;
CREATE INDEX matches_by_person ON face_matches(person,confirmed DESC,asset DESC);
CREATE INDEX matches_by_asset ON face_matches(asset);
CREATE INDEX matches_by_suggestion ON face_matches(suggestion) WHERE suggestion IS NOT NULL;
CREATE TABLE face_exclusions(
  first TEXT NOT NULL REFERENCES people(id) ON DELETE CASCADE,
  second TEXT NOT NULL REFERENCES people(id) ON DELETE CASCADE,
  PRIMARY KEY(first,second), CHECK(first<second)
) WITHOUT ROWID;
-- 仅保留最近一次纠错前的标注, 不复制向量, 删除或撤权即销毁
CREATE TABLE face_undo(account INTEGER PRIMARY KEY, persons TEXT NOT NULL,
  marks TEXT NOT NULL, exclusions TEXT NOT NULL, created TEXT, original TEXT NOT NULL);
CREATE TRIGGER clear_before_person_delete BEFORE DELETE ON people
  WHEN EXISTS (SELECT 1 FROM face_matches WHERE person=OLD.id)
BEGIN
  DELETE FROM face_undo WHERE account=OLD.account;
END;
CREATE TRIGGER remove_unused_person AFTER DELETE ON face_matches
BEGIN
  DELETE FROM face_undo WHERE account=(SELECT account FROM people WHERE id=OLD.person);
  UPDATE people SET cover=NULL WHERE id=OLD.person AND cover=OLD.face;
  DELETE FROM people WHERE id=OLD.person AND NOT EXISTS(SELECT 1 FROM face_matches WHERE person=OLD.person);
END;
