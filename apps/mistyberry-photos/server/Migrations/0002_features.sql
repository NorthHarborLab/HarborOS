CREATE TABLE features(
  source TEXT NOT NULL, path TEXT NOT NULL, version TEXT NOT NULL, kind TEXT NOT NULL CHECK(kind IN ('image','face')),
  model TEXT NOT NULL, dimension INTEGER NOT NULL CHECK(dimension BETWEEN 1 AND 16384),
  encoding INTEGER NOT NULL DEFAULT 1 CHECK(encoding=1),
  data BLOB NOT NULL CHECK(length(data)=4*dimension),
  PRIMARY KEY(source,kind,model,path),
  FOREIGN KEY(source,path,version) REFERENCES assets(source,path,version) ON DELETE CASCADE
);
CREATE TABLE model_work(
  id INTEGER PRIMARY KEY AUTOINCREMENT, source TEXT NOT NULL, path TEXT NOT NULL, version TEXT NOT NULL,
  kind TEXT NOT NULL CHECK(kind IN ('image','face')), model TEXT NOT NULL, dimension INTEGER NOT NULL,
  due INTEGER NOT NULL DEFAULT 0, lease INTEGER NOT NULL DEFAULT 0, epoch INTEGER NOT NULL DEFAULT 0,
  failures INTEGER NOT NULL DEFAULT 0, UNIQUE(source,kind,model,path,version),
  FOREIGN KEY(source,path,version) REFERENCES assets(source,path,version) ON DELETE CASCADE
);
CREATE INDEX runnable ON model_work(source,kind,model,due) WHERE failures<5;
CREATE TRIGGER acknowledge_feature AFTER INSERT ON features BEGIN
  DELETE FROM model_work WHERE source=NEW.source AND path=NEW.path AND version=NEW.version
    AND kind=NEW.kind AND model=NEW.model AND dimension=NEW.dimension;
END;
CREATE TABLE active_models(
  source TEXT NOT NULL REFERENCES sources(id) ON DELETE CASCADE,
  kind TEXT NOT NULL, model TEXT NOT NULL, dimension INTEGER NOT NULL,
  PRIMARY KEY(source,kind)
) WITHOUT ROWID;
CREATE TRIGGER invalidate_features AFTER INSERT ON features
  BEGIN UPDATE sources SET revision=revision+1 WHERE id=NEW.source; END;
CREATE TRIGGER delete_features AFTER DELETE ON features
  BEGIN UPDATE sources SET revision=revision+1 WHERE id=OLD.source; END;
