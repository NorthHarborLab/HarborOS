-- 为 AI 供应商与模型增加完整元数据扩展字段

ALTER TABLE ai_providers ADD COLUMN metadata_json TEXT NULL;
ALTER TABLE ai_models ADD COLUMN metadata_json TEXT NULL;
