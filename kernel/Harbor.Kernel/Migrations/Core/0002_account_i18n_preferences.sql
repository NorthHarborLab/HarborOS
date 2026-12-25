-- 为 OS 账号补充跨设备同步的首选界面语言与显示时区偏好字段

ALTER TABLE accounts ADD COLUMN preferred_locale TEXT NOT NULL DEFAULT 'zh-CN';
ALTER TABLE accounts ADD COLUMN time_zone_id TEXT NOT NULL DEFAULT 'Asia/Shanghai';
