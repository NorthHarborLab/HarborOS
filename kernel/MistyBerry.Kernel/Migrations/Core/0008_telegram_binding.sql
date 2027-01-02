-- 为账号资料表新增 Telegram 用户绑定及一次性绑定口令字段

ALTER TABLE account_profiles ADD COLUMN telegram_chat_id TEXT NULL;
ALTER TABLE account_profiles ADD COLUMN telegram_username TEXT NULL;
ALTER TABLE account_profiles ADD COLUMN telegram_display_name TEXT NULL;
ALTER TABLE account_profiles ADD COLUMN telegram_bound_at_ms INTEGER NULL;
ALTER TABLE account_profiles ADD COLUMN telegram_pending_code TEXT NULL;
ALTER TABLE account_profiles ADD COLUMN telegram_pending_created_at_ms INTEGER NULL;
ALTER TABLE account_profiles ADD COLUMN telegram_pending_expires_at_ms INTEGER NULL;
