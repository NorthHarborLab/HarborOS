import type { DesktopResourceQueryDefinition, DesktopResourceQueryView } from "./resourceQuery";
import type { DesktopDelegableGrant } from "./roles";

export type DesktopFoundationAdminKind = "permissions";
export type DesktopFoundationAdminBridgeKind = "permissions" | "audit-settings";

export interface DesktopFoundationPageQuery {
  page: number;
  pageSize: number;
  query?: string;
}

export interface DesktopFoundationPage<T> {
  items: T[];
  total: number;
  page?: number;
  pageSize?: number;
}

export interface DesktopFoundationPermissionAction {
  name: string;
  label: string;
  description: string | null;
  sort: number;
  isOverridden: boolean;
  version: string;
  endpoints: string[];
  endpointIds: string[];
  endpointDefinitions?: DesktopFoundationPermissionEndpoint[] | null;
  isMutation: boolean;
  isExport: boolean;
}
export interface DesktopFoundationPermissionEndpointAccess {
  kind: string;
  policy: string | null;
  permissionMode: string;
  allowedCallers: string[];
  permissions: Array<{ resource: string; action: string }>;
}
export interface DesktopFoundationPermissionEndpointRequest {
  route: string | null;
  query: string | null;
  body: string | null;
}
export interface DesktopFoundationPermissionEndpointResponse {
  status: number;
  kind: string;
  contract: string | null;
}
export interface DesktopFoundationPermissionEndpoint {
  serviceId: string;
  id: string;
  moduleKey: string;
  name: string;
  description: string | null;
  handler: string;
  exposure: string;
  httpMethod: string;
  routePattern: string;
  access: DesktopFoundationPermissionEndpointAccess;
  request: DesktopFoundationPermissionEndpointRequest | null;
  responses: DesktopFoundationPermissionEndpointResponse[];
  lifecycle: string;
  sort: number;
  isOverridden: boolean;
  version: string;
}
export interface DesktopFoundationPermissionField {
  name: string;
  label: string;
  description: string | null;
  sort: number;
  isOverridden: boolean;
  version: string;
  canEdit: boolean;
  supportsMaskedView: boolean;
  supportsExport: boolean;
}
export interface DesktopFoundationPermissionRegistration {
  serviceId: string;
  catalogVersion: string;
  serviceVersion: string;
  registeredAt: string;
  lastSeenAt: string;
  status: string;
  routePrefixes: string[];
  lastConflict?: string | null;
}
export interface DesktopFoundationPermissionResource {
  queryDefinition?: DesktopResourceQueryDefinition | null;
  queryView?: DesktopResourceQueryView | null;
  resource: string;
  name: string;
  description: string | null;
  version: string;
  targetService: string;
  type: "module" | "resource";
  group: string | null;
  parentResource: string | null;
  sort: number;
  actions: string[];
  actionDefinitions: DesktopFoundationPermissionAction[];
  fields: DesktopFoundationPermissionField[];
  mutationActions: string[];
  exportActions: string[];
  origin?: "manual" | "registered";
  lifecycle?: string;
  registration?: DesktopFoundationPermissionRegistration | null;
}
export interface DesktopPermissionDisplayWrite {
  name: string;
  description: string | null;
  sort: number;
  expectedVersion: string;
}
export type DesktopPermissionDisplayKind = "module" | "resource" | "action" | "field" | "endpoint";
export interface DesktopPermissionDisplayTarget {
  kind: DesktopPermissionDisplayKind;
  serviceId: string;
  key: string;
  parentKey?: string;
}
export interface DesktopPermissionDisplayNode {
  kind: DesktopPermissionDisplayKind;
  serviceId: string;
  parentKey: string | null;
  key: string;
  name: string;
  description: string | null;
  sort: number;
  lifecycle: string;
  isOverridden: boolean;
  version: string;
}
export interface DesktopPermissionDisplayAccess {
  editableFields: Array<"name" | "description" | "sort">;
  item: DesktopPermissionDisplayNode;
}
export interface DesktopEndpointPermission {
  resource: string;
  action: string;
}
export type DesktopEndpointPermissionMode = "all" | "any";
export interface DesktopEndpointAccessDefaults {
  permissionMode: DesktopEndpointPermissionMode;
  permissions: DesktopEndpointPermission[];
}
export interface DesktopEndpointAccessEffective extends DesktopEndpointAccessDefaults {
  isEnabled: boolean;
}
export interface DesktopEndpointAccessPolicy {
  serviceId: string;
  endpointId: string;
  kind: string;
  policy: string | null;
  allowedCallers: string[];
  editableFields: Array<"isEnabled" | "permissionMode" | "permissions">;
  default: DesktopEndpointAccessDefaults;
  effective: DesktopEndpointAccessEffective;
  isOverridden: boolean;
  isValid: boolean;
  validationError: string | null;
  version: string;
}
export interface DesktopEndpointAccessWrite extends DesktopEndpointAccessEffective {
  expectedVersion: string;
}
export interface DesktopFieldAccess {
  editableFields: string[];
  readableFields?: string[];
}

export interface DesktopAuditSettings extends DesktopFieldAccess {
  retentionDays?: number;
  exportMaxRows?: number;
  autoCleanupEnabled?: boolean;
  cleanupScheduleKind?: "interval" | "cron";
  cleanupIntervalSeconds?: number;
  cleanupCronExpression?: string | null;
  deliveryHistoryRetentionDays?: number;
  partitionsEnabled?: boolean;
  partitionScheduleKind?: "interval" | "cron";
  partitionIntervalSeconds?: number;
  partitionCronExpression?: string | null;
  timeZoneId?: string;
  cleanupNextRunAt?: string | null;
  cleanupLastStatus?: string | null;
  cleanupLastSucceededAt?: string | null;
  partitionNextRunAt?: string | null;
  partitionLastStatus?: string | null;
  partitionLastSucceededAt?: string | null;
  canCleanup: boolean;
}
export interface DesktopAuditSettingsUpdate {
  retentionDays: number;
  exportMaxRows?: number;
  autoCleanupEnabled?: boolean;
  cleanupScheduleKind?: "interval" | "cron";
  cleanupIntervalSeconds?: number;
  cleanupCronExpression?: string | null;
  deliveryHistoryRetentionDays?: number;
  partitionsEnabled?: boolean;
  partitionScheduleKind?: "interval" | "cron";
  partitionIntervalSeconds?: number;
  partitionCronExpression?: string | null;
  timeZoneId?: string;
}
export interface DesktopPermissionCatalogMaintenanceSettings {
  catalogRetirementEnabled: boolean;
  catalogRetentionDays: number;
  catalogScheduleKind: "interval" | "cron";
  catalogIntervalSeconds: number;
  catalogCronExpression: string | null;
  partitionsEnabled: boolean;
  deliveryHistoryRetentionDays: number;
  partitionScheduleKind: "interval" | "cron";
  partitionIntervalSeconds: number;
  partitionCronExpression: string | null;
  timeZoneId: string;
  revision: string;
  updatedAtUtc: string;
  retirementNextRunAt?: string | null;
  retirementLastStatus?: string | null;
  partitionNextRunAt?: string | null;
  partitionLastStatus?: string | null;
  synced?: boolean;
}
export interface DesktopPermissionCatalogMaintenanceUpdate {
  catalogRetirementEnabled: boolean;
  catalogRetentionDays: number;
  catalogScheduleKind: "interval" | "cron";
  catalogIntervalSeconds: number;
  catalogCronExpression: string | null;
  partitionsEnabled: boolean;
  deliveryHistoryRetentionDays: number;
  partitionScheduleKind: "interval" | "cron";
  partitionIntervalSeconds: number;
  partitionCronExpression: string | null;
  timeZoneId: string;
  revision?: string | null;
}
export interface DesktopAuditCleanupResult {
  cutoff: string;
  eventsRemoved: number;
  exportsRemoved: number;
}

export interface DesktopFoundationAdmin {
  listPermissions(): Promise<{
    items: DesktopFoundationPermissionResource[];
    endpoints: DesktopFoundationPermissionEndpoint[];
    total: number;
    isHighestAdministrator: boolean;
    delegableGrants: DesktopDelegableGrant[];
  }>;
  permissionDisplayAccess(
    target: DesktopPermissionDisplayTarget,
  ): Promise<DesktopPermissionDisplayAccess>;
  updatePermissionDisplay(
    target: DesktopPermissionDisplayTarget,
    input: DesktopPermissionDisplayWrite,
  ): Promise<DesktopPermissionDisplayNode>;
  resetPermissionDisplay(
    target: DesktopPermissionDisplayTarget,
    expectedVersion: string,
  ): Promise<DesktopPermissionDisplayNode>;
  endpointAccess(serviceId: string, endpointId: string): Promise<DesktopEndpointAccessPolicy>;
  updateEndpointAccess(
    serviceId: string,
    endpointId: string,
    input: DesktopEndpointAccessWrite,
  ): Promise<DesktopEndpointAccessPolicy>;
  resetEndpointAccess(
    serviceId: string,
    endpointId: string,
    expectedVersion: string,
  ): Promise<DesktopEndpointAccessPolicy>;
  getAuditSettings(): Promise<DesktopAuditSettings>;
  updateAuditSettings(
    input: number | DesktopAuditSettingsUpdate | { exportMaxRows: number; retentionDays?: never },
  ): Promise<void>;
  cleanupAudit(): Promise<DesktopAuditCleanupResult>;
  permissionMaintenanceSettings(): Promise<DesktopPermissionCatalogMaintenanceSettings>;
  updatePermissionMaintenanceSettings(
    input: DesktopPermissionCatalogMaintenanceUpdate,
  ): Promise<DesktopPermissionCatalogMaintenanceSettings>;
}

export type DesktopFoundationAdminMethod = `foundationAdmin.${keyof DesktopFoundationAdmin}`;
