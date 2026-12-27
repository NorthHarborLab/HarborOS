CREATE UNIQUE INDEX asset_version_key ON assets(source,fingerprint);
CREATE TABLE albums(
  id TEXT PRIMARY KEY, account INTEGER NOT NULL, name TEXT NOT NULL,
  UNIQUE(account,name)
);
CREATE TABLE album_items(
  album TEXT NOT NULL REFERENCES albums(id) ON DELETE CASCADE,
  asset INTEGER NOT NULL REFERENCES assets(asset_id) ON DELETE CASCADE,
  PRIMARY KEY(album,asset)
) WITHOUT ROWID;
CREATE INDEX albums_by_asset ON album_items(asset);
CREATE TABLE media_labels(
  asset INTEGER PRIMARY KEY REFERENCES assets(asset_id) ON DELETE CASCADE,
  scene TEXT, place TEXT, taken INTEGER, faces_scanned INTEGER NOT NULL DEFAULT 0
);
CREATE TABLE people(id TEXT PRIMARY KEY, account INTEGER NOT NULL, name TEXT);
CREATE TABLE face_matches(
  asset INTEGER NOT NULL REFERENCES assets(asset_id) ON DELETE CASCADE,
  person TEXT NOT NULL REFERENCES people(id) ON DELETE CASCADE,
  model TEXT NOT NULL, descriptor BLOB NOT NULL CHECK(length(descriptor)=512),
  crop TEXT NOT NULL CHECK(json_valid(crop)),
  PRIMARY KEY(asset,person)
) WITHOUT ROWID;
CREATE INDEX matches_by_person ON face_matches(person);
CREATE TRIGGER remove_unused_person AFTER DELETE ON face_matches
BEGIN
  DELETE FROM people WHERE id=OLD.person AND NOT EXISTS(SELECT 1 FROM face_matches WHERE person=OLD.person);
END;
