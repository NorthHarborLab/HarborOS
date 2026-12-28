CREATE TABLE import_receipts(
 account INTEGER NOT NULL, digest TEXT NOT NULL, completed INTEGER NOT NULL,
 PRIMARY KEY(account,digest)
) WITHOUT ROWID;
