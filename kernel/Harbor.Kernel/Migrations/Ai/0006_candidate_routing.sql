-- 每个账号、应用、能力及用途独立授权。空库、升级后均无默认授权。
CREATE TABLE ai_candidate_policies (
    scope TEXT PRIMARY KEY, revision INTEGER NOT NULL, policy_json TEXT NOT NULL
) WITHOUT ROWID;
ALTER TABLE ai_invocations ADD COLUMN route_request TEXT;
ALTER TABLE ai_invocations ADD COLUMN route_revision INTEGER;
ALTER TABLE ai_invocations ADD COLUMN route_location TEXT;
ALTER TABLE ai_invocations ADD COLUMN route_reason TEXT;
ALTER TABLE ai_invocations ADD COLUMN route_purpose TEXT;
ALTER TABLE ai_invocations ADD COLUMN route_attempt INTEGER;
ALTER TABLE ai_invocations ADD COLUMN route_unit TEXT;
ALTER TABLE ai_invocations ADD COLUMN route_units INTEGER;
CREATE UNIQUE INDEX ux_ai_route_request ON ai_invocations(account_id,caller_source,route_request)
    WHERE route_request IS NOT NULL;
