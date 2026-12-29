CREATE TABLE IF NOT EXISTS app_visit_log (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    username TEXT NOT NULL,
    visited_at_ms INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_app_visit_log_visited_at
    ON app_visit_log (visited_at_ms DESC);
