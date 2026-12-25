import type { DesktopResourceQuery } from "./resourceQuery";

export type DesktopConfigurationKind = "parameters";

export type DesktopConfigurationValueType = "boolean" | "decimal" | "integer" | "json" | "string";

export type DesktopConfigurationEffectMode = "immediate" | "next-login" | "restart";

export interface DesktopConfigurationPageQuery {
  resourceQuery?: DesktopResourceQuery;
  page: number;
  pageSize: number;
  query?: string;
  group?: string;
  groupId?: string;
}

export interface DesktopConfigurationGroupsQuery {
  page: number;
  pageSize: number;
  query?: string;
}

export interface DesktopConfigurationHistoryQuery {
  id: string;
  page: number;
  pageSize: number;
}

export interface DesktopConfigurationRecordBase {
  id: string;
  version: string;
  updatedAt: string;
  editableFields: string[];
  isBuiltIn: boolean;
}

/** Properties omitted by field projection are intentionally optional. */
export interface DesktopParameterConfiguration extends DesktopConfigurationRecordBase {
  key?: string;
  group?: string;
  name?: string;
  description?: string | null;
  valueType?: DesktopConfigurationValueType;
  isSensitive?: boolean;
  valueJson?: string;
  validationJson?: string;
  effectMode?: DesktopConfigurationEffectMode;
  hasValue: boolean;
}

export type DesktopConfigurationRecord = DesktopParameterConfiguration;

export interface DesktopConfigurationPage {
  items: DesktopConfigurationRecord[];
  total: number;
  version: string;
}

export interface DesktopConfigurationEditAccess {
  id: string;
  version: string;
  editableFields: string[];
}

export interface DesktopConfigurationActor {
  actorId?: string;
  displayName?: string;
  kind?: string;
}

export interface DesktopConfigurationHistoryItem {
  id: string;
  recordId: string;
  version: string;
  resourceVersion: string;
  operation: string;
  changedFields: string[];
  actor: DesktopConfigurationActor | null;
  occurredAt: string;
}

export interface DesktopConfigurationHistoryPage {
  items: DesktopConfigurationHistoryItem[];
  total: number;
}

export interface DesktopParameterGroup {
  id: string;
  key: string;
  name: string;
  version: string;
  count?: number;
  parentId?: string | null;
}

export type DesktopConfigurationGroup = DesktopParameterGroup;

export interface DesktopConfigurationGroupPage {
  items: DesktopConfigurationGroup[];
  total: number;
}

export interface DesktopParameterCreate {
  key: string;
  group: string;
  name: string;
  description?: string | null;
  valueType: DesktopConfigurationValueType;
  isSensitive: boolean;
  valueJson: string;
  validationJson: string;
  effectMode: DesktopConfigurationEffectMode;
}

export interface DesktopParameterPatch {
  version: string;
  group?: string;
  name?: string;
  description?: string | null;
  valueJson?: string;
  validationJson?: string;
  effectMode?: DesktopConfigurationEffectMode;
}

export type DesktopConfigurationCreate = DesktopParameterCreate;
export type DesktopConfigurationPatch = DesktopParameterPatch;

export interface DesktopConfigurationMutationResult {
  id: string;
  version: string;
  resourceVersion: string;
}

export interface DesktopParameterGroupCreate {
  key: string;
  name: string;
  parentId?: string | null;
}

export interface DesktopParameterGroupPatch {
  name: string;
  version: string;
  parentId?: string | null;
}

export interface DesktopConfigurationMaintenanceSettings {
  partitionsEnabled: boolean;
  deliveryHistoryRetentionDays: number;
  scheduleKind: "interval" | "cron";
  intervalSeconds: number;
  cronExpression: string | null;
  timeZoneId: string;
  revision: string;
  updatedAt: string;
  nextRunAt?: string | null;
  lastAttemptAt?: string | null;
  lastSucceededAt?: string | null;
  lastStatus?: string | null;
  lastErrorMessage?: string | null;
  synced?: boolean;
}

export interface DesktopConfigurationMaintenanceUpdate {
  partitionsEnabled: boolean;
  deliveryHistoryRetentionDays: number;
  scheduleKind: "interval" | "cron";
  intervalSeconds: number;
  cronExpression: string | null;
  timeZoneId: string;
  revision?: string | null;
}

export interface DesktopConfiguration {
  list(query: DesktopConfigurationPageQuery): Promise<DesktopConfigurationPage>;
  maintenanceSettings(): Promise<DesktopConfigurationMaintenanceSettings>;
  updateMaintenanceSettings(
    input: DesktopConfigurationMaintenanceUpdate,
  ): Promise<DesktopConfigurationMaintenanceSettings>;
  get(id: string): Promise<DesktopConfigurationRecord>;
  editAccess(id: string): Promise<DesktopConfigurationEditAccess>;
  history(query: DesktopConfigurationHistoryQuery): Promise<DesktopConfigurationHistoryPage>;
  create(input: DesktopConfigurationCreate): Promise<DesktopConfigurationMutationResult>;
  update(id: string, input: DesktopConfigurationPatch): Promise<DesktopConfigurationMutationResult>;
  remove(id: string, version: string): Promise<void>;
  groups(query: DesktopConfigurationGroupsQuery): Promise<DesktopConfigurationGroupPage>;
  createParameterGroup(input: DesktopParameterGroupCreate): Promise<DesktopParameterGroup>;
  updateParameterGroup(
    id: string,
    input: DesktopParameterGroupPatch,
  ): Promise<DesktopParameterGroup>;
  removeParameterGroup(id: string, version: string): Promise<void>;
}

export type DesktopConfigurationMethod = `configuration.${keyof DesktopConfiguration}`;
