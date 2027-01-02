CREATE TABLE export_receipts(
    ticket INTEGER PRIMARY KEY REFERENCES governance_consent_tickets(id),
    account_id INTEGER NOT NULL,
    app_id TEXT NOT NULL,
    task_id TEXT NOT NULL,
    target TEXT NOT NULL,
    rolled_back INTEGER NOT NULL DEFAULT 0,
    UNIQUE(account_id,app_id,task_id)
);
CREATE UNIQUE INDEX active_export_target ON export_receipts(account_id,app_id,target) WHERE rolled_back=0;
