ALTER TABLE albums ADD COLUMN rule TEXT;
ALTER TABLE sources ADD COLUMN derive INTEGER NOT NULL DEFAULT 0;
ALTER TABLE sources ADD COLUMN large_video INTEGER NOT NULL DEFAULT 0;
ALTER TABLE assets ADD COLUMN stamp INTEGER NOT NULL DEFAULT 0;
UPDATE assets SET stamp=coalesce((SELECT taken FROM media_labels WHERE asset=asset_id),
 (CAST(substr(version,1,instr(version,'/')-1) AS INTEGER)-621355968000000000)/10000);
CREATE INDEX timeline_order ON assets(stamp DESC,asset_id DESC);
CREATE TABLE preferences(account INTEGER PRIMARY KEY,paused INTEGER NOT NULL DEFAULT 0,
 flags INTEGER NOT NULL DEFAULT 0,quota INTEGER NOT NULL DEFAULT 2048);
CREATE TABLE render_usage(account INTEGER PRIMARY KEY,bytes INTEGER NOT NULL);
CREATE TABLE renders(
 account INTEGER NOT NULL,
 asset INTEGER PRIMARY KEY REFERENCES assets(asset_id) ON DELETE CASCADE,
 thumb BLOB,preview BLOB,accessed INTEGER NOT NULL DEFAULT 0,done INTEGER NOT NULL DEFAULT 0,
 retry INTEGER NOT NULL DEFAULT 0, failures INTEGER NOT NULL DEFAULT 0
);
CREATE TRIGGER add_render AFTER INSERT ON assets BEGIN
 UPDATE assets SET stamp=(CAST(substr(NEW.version,1,instr(NEW.version,'/')-1) AS INTEGER)-621355968000000000)/10000 WHERE asset_id=NEW.asset_id;
 INSERT OR IGNORE INTO renders(asset,account) SELECT NEW.asset_id,account FROM sources WHERE id=NEW.source;
END;
INSERT INTO renders(asset,account) SELECT asset_id,account FROM assets JOIN sources ON id=source;
CREATE INDEX render_queue ON renders(done,asset) WHERE failures<4;
CREATE TRIGGER render_size AFTER UPDATE OF thumb,preview ON renders BEGIN
 INSERT INTO render_usage VALUES(NEW.account,
 coalesce(length(NEW.thumb),0)+coalesce(length(NEW.preview),0)
 -coalesce(length(OLD.thumb),0)-coalesce(length(OLD.preview),0))
 ON CONFLICT(account) DO UPDATE SET bytes=bytes+excluded.bytes;
END;
CREATE TRIGGER render_drop AFTER DELETE ON renders BEGIN
 UPDATE render_usage SET bytes=bytes-coalesce(length(OLD.thumb),0)-coalesce(length(OLD.preview),0)
 WHERE account=OLD.account;
END;
CREATE TRIGGER dated_insert AFTER INSERT ON media_labels WHEN NEW.taken IS NOT NULL BEGIN
 UPDATE assets SET stamp=NEW.taken WHERE asset_id=NEW.asset;
END;
CREATE TRIGGER dated_update AFTER UPDATE OF taken ON media_labels WHEN NEW.taken IS NOT NULL BEGIN
 UPDATE assets SET stamp=NEW.taken WHERE asset_id=NEW.asset;
END;
CREATE TRIGGER dated_remove AFTER DELETE ON media_labels BEGIN
 UPDATE assets SET stamp=(CAST(substr(version,1,instr(version,'/')-1) AS INTEGER)-621355968000000000)/10000 WHERE asset_id=OLD.asset;
END;
CREATE TRIGGER remove_annotations AFTER DELETE ON assets BEGIN
 DELETE FROM annotations WHERE source=OLD.source AND path=OLD.path;
END;
