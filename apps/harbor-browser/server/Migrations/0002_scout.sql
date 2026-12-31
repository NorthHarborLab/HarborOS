-- 每个账号一份有界的来源授权和主动投喂记录，撤权时一并删除该来源的摘录。
CREATE TABLE IF NOT EXISTS browser_scout (
    account_id INTEGER PRIMARY KEY,
    content TEXT NOT NULL
);
