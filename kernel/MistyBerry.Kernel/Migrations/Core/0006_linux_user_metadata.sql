-- MistyBerry 核心数据库 (os_core.db) 宿主机 Linux 账号元数据扩展列

ALTER TABLE accounts ADD COLUMN linux_gid INTEGER NULL;
ALTER TABLE accounts ADD COLUMN home_directory TEXT NOT NULL DEFAULT '';
ALTER TABLE accounts ADD COLUMN login_shell TEXT NOT NULL DEFAULT '/bin/bash';
ALTER TABLE accounts ADD COLUMN linux_groups_json TEXT NOT NULL DEFAULT '[]';
