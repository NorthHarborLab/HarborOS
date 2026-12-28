-- 旧链接保留原有行为, 原件分片必须签发独立的只写委托
ALTER TABLE external_transfers ADD COLUMN backup INTEGER NOT NULL DEFAULT 0
 CHECK(backup=0 OR (backup=1 AND fingerprint IS NULL));
