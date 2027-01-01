CREATE TABLE IF NOT EXISTS browser_engine (
    account_id INTEGER PRIMARY KEY,
    engine TEXT NOT NULL CHECK (engine IN ('native', 'selkies'))
);
