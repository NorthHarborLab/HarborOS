-- 旧按仓授权不能跨会话沿用, 新授权只存在于当前出站代理内存中
DELETE FROM intranet_grants;
