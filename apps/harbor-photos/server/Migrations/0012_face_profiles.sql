-- 选择检测器不改变识别权重或既有人工决定, 修订号使旧推理结果失效
CREATE TABLE face_profiles(
  account INTEGER PRIMARY KEY,
  detector TEXT NOT NULL CHECK(detector IN ('tiny','ssd')),
  revision INTEGER NOT NULL
);
ALTER TABLE face_matches ADD COLUMN detector TEXT NOT NULL DEFAULT 'tiny';
ALTER TABLE face_matches ADD COLUMN review INTEGER NOT NULL DEFAULT 0;
CREATE TRIGGER reject_pending_face_writes AFTER UPDATE OF flags ON preferences
WHEN (OLD.flags & 8) != 0 AND (NEW.flags & 8) = 0
BEGIN
  INSERT INTO face_profiles VALUES(NEW.account,'tiny',1)
    ON CONFLICT(account) DO UPDATE SET revision=revision+1;
END;
