-- 记录封面排序所需的综合分, 不保存关键点或增加向量副本。
ALTER TABLE face_matches ADD COLUMN quality INTEGER NOT NULL DEFAULT 0;
CREATE INDEX face_exclusions_by_second ON face_exclusions(second,first);
-- 自动重算仅可替换没有任何人工操作、且未参与最近一次撤销的观测。
CREATE VIEW replaceable_faces AS
  SELECT x.face,x.asset,p.account FROM face_matches x JOIN people p ON p.id=x.person
  WHERE x.confirmed=0 AND x.ignored=0 AND x.model!='manual' AND p.hidden=0
    AND p.name IS NULL AND p.alias IS NULL AND p.cover IS NULL
    AND NOT EXISTS(SELECT 1 FROM face_matches y WHERE y.person=x.person AND (y.confirmed OR y.ignored))
    AND NOT EXISTS(SELECT 1 FROM face_exclusions WHERE first=p.id OR second=p.id)
    AND NOT EXISTS(SELECT 1 FROM face_undo u WHERE u.account=p.account AND
      (u.original=p.id OR u.created=p.id OR EXISTS(SELECT 1 FROM json_each(u.persons) WHERE value->>0=p.id)
       OR EXISTS(SELECT 1 FROM json_each(u.marks) WHERE value->>0=x.face OR value->>5=p.id)));
-- 自动记录被替换时不清空无关人员的撤销信息。若涉及人工记录, 删除仍使相应快照失效。
DROP TRIGGER remove_unused_person;
CREATE TRIGGER remove_unused_person AFTER DELETE ON face_matches
BEGIN
  DELETE FROM face_undo WHERE account=(SELECT account FROM people WHERE id=OLD.person)
    AND (original=OLD.person OR created=OLD.person OR EXISTS(SELECT 1 FROM json_each(persons) WHERE value->>0=OLD.person)
      OR EXISTS(SELECT 1 FROM json_each(marks) WHERE value->>0=OLD.face OR value->>5=OLD.person));
  UPDATE people SET cover=NULL WHERE id=OLD.person AND cover=OLD.face;
  DELETE FROM people WHERE id=OLD.person AND NOT EXISTS(SELECT 1 FROM face_matches WHERE person=OLD.person);
END;
-- 旧版无可复用的质量与姿态证据。保留人工资料, 仅使未确认的旧自动结果退出日常展示。
UPDATE face_matches SET review=1 WHERE suggestion IS NOT NULL OR face IN (SELECT face FROM replaceable_faces);
UPDATE media_labels SET faces_scanned=0 WHERE faces_scanned=1;
UPDATE renders SET done=done&~8 WHERE (done&8)!=0;
-- 主列表必须有人工确认或另一张仍可见照片的独立证据。同图多框不能让单次发现升级。
CREATE VIEW face_publication AS
  SELECT x.*,CASE
    WHEN p.hidden THEN 'hidden'
    WHEN x.ignored THEN 'ignored'
    WHEN x.confirmed OR x.model='manual' THEN 'person'
    WHEN x.review OR x.suggestion IS NOT NULL THEN 'review'
    WHEN p.name IS NOT NULL OR p.alias IS NOT NULL OR x.face=p.cover OR EXISTS(
      SELECT 1 FROM face_matches y JOIN visible_assets a ON a.asset_id=y.asset JOIN sources s ON s.id=a.source
      WHERE y.person=x.person AND y.asset!=x.asset AND y.ignored=0 AND s.account=p.account
        AND s.expires>unixepoch('subsec')*1000 AND a.fingerprint IS NOT NULL
        AND (y.confirmed OR (y.review=0 AND y.suggestion IS NULL AND y.model=x.model))
    ) THEN 'person'
    ELSE 'single' END AS publication
  FROM face_matches x JOIN people p ON p.id=x.person;
