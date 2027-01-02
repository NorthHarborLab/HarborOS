-- 激活和回退必须与软件记录同事务提交。实际私库快照留在内核私有目录。
CREATE TABLE package_recovery(
    ticket INTEGER PRIMARY KEY REFERENCES governed_operations(ticket),
    app_id TEXT NOT NULL,
    active_version TEXT NOT NULL,
    revision INTEGER NOT NULL,
    previous_version TEXT,
    previous_grants TEXT NOT NULL,
    previous_code TEXT NOT NULL,
    active_code TEXT NOT NULL,
    data_digest TEXT NOT NULL,
    activated INTEGER NOT NULL DEFAULT 0 CHECK(activated IN (0,1)),
    reverted INTEGER NOT NULL DEFAULT 0 CHECK(reverted IN (0,1))
);
