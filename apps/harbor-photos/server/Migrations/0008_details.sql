-- 视频只做封面, 不计入照片分类或文字识别的处理队列
ALTER TABLE assets ADD COLUMN video INTEGER GENERATED ALWAYS AS
 (lower(substr(path,-4)) IN ('.mp4','.m4v','.mov','.mkv','.avi') OR lower(substr(path,-5))='.webm') VIRTUAL;
CREATE TABLE photo_details(
 asset INTEGER PRIMARY KEY REFERENCES assets(asset_id) ON DELETE CASCADE,
 rating INTEGER NOT NULL DEFAULT 0 CHECK(rating BETWEEN 0 AND 5),
 picked INTEGER, corrected INTEGER, utc_offset INTEGER, caption TEXT,
 camera TEXT, lens TEXT, camera_time INTEGER, camera_zone TEXT,
 visual TEXT, recognized TEXT, failure TEXT
);
ALTER TABLE albums ADD COLUMN cover INTEGER REFERENCES assets(asset_id) ON DELETE SET NULL;
ALTER TABLE albums ADD COLUMN ordering TEXT NOT NULL DEFAULT 'newest';
CREATE TRIGGER clear_album_cover AFTER DELETE ON album_items BEGIN
 UPDATE albums SET cover=NULL WHERE id=OLD.album AND cover=OLD.asset;
END;
-- 手工时间优先于分类任务的拍摄时间和文件版本时间
CREATE TRIGGER photo_keep_stamp AFTER UPDATE OF stamp ON assets
 WHEN NEW.stamp<>(SELECT coalesce(corrected,camera_time) FROM photo_details WHERE asset=NEW.asset_id)
 BEGIN
 UPDATE assets SET stamp=(SELECT coalesce(corrected,camera_time) FROM photo_details WHERE asset=NEW.asset_id)
 WHERE asset_id=NEW.asset_id;
END;
CREATE TRIGGER photo_date AFTER UPDATE OF corrected,camera_time ON photo_details BEGIN
 UPDATE assets SET stamp=coalesce(NEW.corrected,NEW.camera_time,
 (SELECT taken FROM media_labels WHERE asset=NEW.asset),
 (CAST(version AS INTEGER)-621355968000000000)/10000) WHERE asset_id=NEW.asset;
END;
CREATE TRIGGER photo_date_created AFTER INSERT ON photo_details
 WHEN coalesce(NEW.corrected,NEW.camera_time) IS NOT NULL BEGIN
 UPDATE assets SET stamp=coalesce(NEW.corrected,NEW.camera_time) WHERE asset_id=NEW.asset;
END;
CREATE TRIGGER clear_derived AFTER UPDATE OF flags ON preferences WHEN OLD.flags<>NEW.flags BEGIN
 UPDATE photo_details SET camera=CASE WHEN NEW.flags&16 THEN camera END,
 lens=CASE WHEN NEW.flags&16 THEN lens END,camera_time=CASE WHEN NEW.flags&16 THEN camera_time END,
 camera_zone=CASE WHEN NEW.flags&16 THEN camera_zone END,visual=CASE WHEN NEW.flags&32 THEN visual END,
 recognized=CASE WHEN NEW.flags&64 THEN recognized END
 WHERE asset IN (SELECT asset_id FROM assets a JOIN sources s ON s.id=a.source WHERE s.account=NEW.account);
END;
