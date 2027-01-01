-- 旧偏好未包含用户对主脑启动容器的同意, 保留选择但要求重新授权。
ALTER TABLE browser_engine ADD COLUMN approved_spec TEXT;
