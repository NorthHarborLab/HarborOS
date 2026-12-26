-- 持久化物理磁盘 SMART 中文指标知识库, 资产档案, 历史快照, 告警状态, 巡检配置与系统服务收藏

CREATE TABLE IF NOT EXISTS smart_attribute_definitions (
    id INTEGER PRIMARY KEY,
    protocol TEXT NOT NULL,
    attribute_key TEXT NOT NULL,
    vendor_pattern TEXT NULL,
    model_pattern TEXT NULL,
    english_name TEXT NOT NULL,
    chinese_name TEXT NOT NULL,
    category TEXT NOT NULL,
    raw_decode_kind TEXT NOT NULL,
    severity_rule TEXT NOT NULL,
    unit_label TEXT NULL,
    chinese_description TEXT NOT NULL,
    is_built_in INTEGER NOT NULL DEFAULT 1,
    concurrency_version INTEGER NOT NULL DEFAULT 1,
    updated_at_ms INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_smart_defs_proto_key
    ON smart_attribute_definitions(protocol, attribute_key);

CREATE TABLE IF NOT EXISTS disk_assets (
    id INTEGER PRIMARY KEY,
    hardware_key TEXT NOT NULL UNIQUE,
    hardware_key_reliable INTEGER NOT NULL DEFAULT 1,
    current_device_path TEXT NOT NULL,
    protocol TEXT NOT NULL,
    media_kind TEXT NOT NULL,
    vendor TEXT NULL,
    model TEXT NULL,
    serial_number TEXT NULL,
    firmware_version TEXT NULL,
    capacity_bytes INTEGER NOT NULL DEFAULT 0,
    assessment TEXT NOT NULL,
    health_grade TEXT NOT NULL,
    status_message TEXT NULL,
    latest_temperature_c INTEGER NULL,
    latest_available_spare_percent INTEGER NULL,
    latest_life_used_percent INTEGER NULL,
    latest_power_on_hours INTEGER NULL,
    reallocated_count INTEGER NULL,
    pending_count INTEGER NULL,
    uncorrectable_count INTEGER NULL,
    media_error_count_decimal TEXT NULL,
    data_written_bytes_decimal TEXT NULL,
    data_read_bytes_decimal TEXT NULL,
    latest_attributes_json TEXT NOT NULL DEFAULT '[]',
    first_seen_at_ms INTEGER NOT NULL,
    last_sampled_at_ms INTEGER NOT NULL
);

CREATE TABLE IF NOT EXISTS disk_smart_snapshots (
    id INTEGER PRIMARY KEY,
    disk_asset_id INTEGER NOT NULL,
    trigger_source TEXT NOT NULL,
    assessment TEXT NOT NULL,
    health_grade TEXT NOT NULL,
    temperature_c INTEGER NULL,
    power_on_hours INTEGER NULL,
    life_used_percent INTEGER NULL,
    reallocated_count INTEGER NULL,
    pending_count INTEGER NULL,
    uncorrectable_count INTEGER NULL,
    media_error_count_decimal TEXT NULL,
    data_written_bytes_decimal TEXT NULL,
    attributes_json TEXT NOT NULL DEFAULT '[]',
    sampled_at_ms INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_disk_smart_snapshots_asset_time
    ON disk_smart_snapshots(disk_asset_id, sampled_at_ms DESC);

CREATE TABLE IF NOT EXISTS disk_alert_states (
    id INTEGER PRIMARY KEY,
    target_key TEXT NOT NULL,
    rule_key TEXT NOT NULL,
    severity TEXT NOT NULL,
    summary TEXT NOT NULL,
    last_observed_value TEXT NULL,
    first_detected_at_ms INTEGER NOT NULL,
    last_detected_at_ms INTEGER NOT NULL,
    is_active INTEGER NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_disk_alert_states_target_rule
    ON disk_alert_states(target_key, rule_key);

CREATE TABLE IF NOT EXISTS disk_inspection_settings (
    id INTEGER PRIMARY KEY CHECK (id = 1),
    enabled INTEGER NOT NULL DEFAULT 1,
    schedule_kind TEXT NOT NULL DEFAULT 'interval',
    interval_minutes INTEGER NOT NULL DEFAULT 360,
    cron_expression TEXT NULL,
    time_zone_id TEXT NOT NULL DEFAULT 'Asia/Shanghai',
    standby_policy TEXT NOT NULL DEFAULT 'SkipSleeping',
    ssd_temp_warn_celsius INTEGER NOT NULL DEFAULT 70,
    hdd_temp_warn_celsius INTEGER NOT NULL DEFAULT 55,
    snapshot_retention_days INTEGER NOT NULL DEFAULT 90,
    auto_raid_check_monthly INTEGER NOT NULL DEFAULT 0,
    concurrency_version INTEGER NOT NULL DEFAULT 1,
    updated_at_ms INTEGER NOT NULL
);

CREATE TABLE IF NOT EXISTS host_service_favorites (
    unit_name TEXT PRIMARY KEY,
    is_favorite INTEGER NOT NULL DEFAULT 1,
    updated_at_ms INTEGER NOT NULL
);
