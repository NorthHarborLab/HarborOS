-- 旧轮次可以回看, 但无法证明当时使用的记忆仍然有效。
ALTER TABLE mind_turns ADD COLUMN project_id TEXT NOT NULL DEFAULT '';
ALTER TABLE mind_turns ADD COLUMN context_generation INTEGER;
