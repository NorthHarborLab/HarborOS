-- 旧回执未提供用量或授权差异, 不能将其解释为免费或未变化。
ALTER TABLE mind_reviews ADD COLUMN cost_decimal TEXT;
ALTER TABLE mind_reviews ADD COLUMN tokens INTEGER;
ALTER TABLE mind_reviews ADD COLUMN comparison TEXT CHECK(comparison IN ('changed','unchanged'));
ALTER TABLE mind_reviews ADD COLUMN attribution TEXT CHECK(attribution IN ('format','scope','rework','rollback'));
