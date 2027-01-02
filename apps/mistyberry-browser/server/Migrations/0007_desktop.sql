-- 旧仓保留原归属和代理, 不自动选为个人默认仓。
ALTER TABLE browser_profiles ADD COLUMN personal_default INTEGER NOT NULL DEFAULT 0
    CHECK (personal_default = 0 OR (personal_default = 1 AND kind = 'authenticated'));
CREATE UNIQUE INDEX idx_browser_default_profile ON browser_profiles(account_id) WHERE personal_default = 1;
ALTER TABLE browser_engine ADD COLUMN desktop_json TEXT;
