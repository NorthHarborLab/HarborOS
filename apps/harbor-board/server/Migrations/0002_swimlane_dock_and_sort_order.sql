ALTER TABLE board_tasks ADD COLUMN sort_order INTEGER NOT NULL DEFAULT 0;

INSERT INTO board_sections (
    id, account_id, workspace_id, name, bound_status, color,
    x, y, width, height, sort_order, revision, created_at_ms, updated_at_ms
)
SELECT
    'sec_' || lower(hex(randomblob(8))),
    w.account_id,
    w.id,
    '待办 / Todo',
    'todo',
    'neutral',
    40,
    60,
    320,
    560,
    0,
    1,
    w.created_at_ms,
    w.updated_at_ms
FROM board_workspaces w
WHERE NOT EXISTS (
    SELECT 1
    FROM board_sections s
    WHERE s.account_id = w.account_id
      AND s.workspace_id = w.id
);

UPDATE board_tasks
SET section_id = COALESCE(
    (
        SELECT s.id
        FROM board_sections s
        WHERE s.account_id = board_tasks.account_id
          AND s.workspace_id = board_tasks.workspace_id
          AND s.bound_status = board_tasks.status
        ORDER BY s.sort_order ASC, s.created_at_ms ASC, s.id ASC
        LIMIT 1
    ),
    (
        SELECT s.id
        FROM board_sections s
        WHERE s.account_id = board_tasks.account_id
          AND s.workspace_id = board_tasks.workspace_id
        ORDER BY s.sort_order ASC, s.created_at_ms ASC, s.id ASC
        LIMIT 1
    )
)
WHERE section_id IS NULL
   OR NOT EXISTS (
        SELECT 1
        FROM board_sections s
        WHERE s.id = board_tasks.section_id
          AND s.account_id = board_tasks.account_id
          AND s.workspace_id = board_tasks.workspace_id
    );

WITH ranked_tasks AS (
    SELECT
        id,
        ROW_NUMBER() OVER (
            PARTITION BY account_id, workspace_id, section_id
            ORDER BY y ASC, created_at_ms ASC, id ASC
        ) - 1 AS computed_sort_order
    FROM board_tasks
)
UPDATE board_tasks
SET sort_order = (
    SELECT r.computed_sort_order
    FROM ranked_tasks r
    WHERE r.id = board_tasks.id
);

UPDATE board_tasks
SET
    x = COALESCE((SELECT s.x + 16.0 FROM board_sections s WHERE s.id = board_tasks.section_id), x),
    y = COALESCE((SELECT s.y + 56.0 + (board_tasks.sort_order * 156.0) FROM board_sections s WHERE s.id = board_tasks.section_id), y),
    width = COALESCE((SELECT MAX(220.0, s.width - 32.0) FROM board_sections s WHERE s.id = board_tasks.section_id), width)
WHERE section_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS idx_board_tasks_section_order
    ON board_tasks(account_id, workspace_id, section_id, sort_order ASC, created_at_ms ASC);
