CREATE TABLE sdk_provisioned_resources (
    app_id TEXT NOT NULL,
    resource_kind TEXT NOT NULL,
    engine TEXT NOT NULL,
    resource_name TEXT NOT NULL,
    connection_info_json TEXT NOT NULL,
    created_at_ms INTEGER NOT NULL,
    PRIMARY KEY (app_id, resource_kind, resource_name)
);
