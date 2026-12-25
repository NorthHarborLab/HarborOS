export type DesktopAuditKind = "person" | "system";

export type DesktopAuditCategory = "authorization" | "login" | "operation" | "sensitive";

export type DesktopAuditOutcome = "Denied" | "Failed" | "Succeeded";

export type DesktopAuditFieldName =
  | "actorId"
  | "actorName"
  | "authorizationDecisionId"
  | "category"
  | "changedFields"
  | "correlationId"
  | "errorCode"
  | "eventId"
  | "initiator"
  | "occurredAtUtc"
  | "operation"
  | "outcome"
  | "reason"
  | "receivedAtUtc"
  | "sourceService"
  | "targetId"
  | "targetResource";

export interface DesktopAuditActorSnapshot {
  actorId: string;
  displayName: string;
  kind: number | string;
}

/** Fields are omitted when the current field grant cannot view them. */
export interface DesktopAuditRecord {
  actorId?: string;
  actorName?: string;
  authorizationDecisionId?: string | null;
  category?: DesktopAuditCategory;
  changedFields?: string[];
  correlationId?: string;
  errorCode?: string | null;
  eventId?: string;
  initiator?: DesktopAuditActorSnapshot | null;
  occurredAtUtc?: string;
  operation?: string;
  outcome?: DesktopAuditOutcome;
  reason?: string | null;
  receivedAtUtc?: string;
  sourceService?: string;
  targetId?: string;
  targetResource?: string;
}

export interface DesktopAuditFilters {
  actorId?: string;
  category?: DesktopAuditCategory;
  from?: string;
  operation?: string;
  outcome?: DesktopAuditOutcome;
  sourceService?: string;
  targetId?: string;
  targetResource?: string;
  to?: string;
}

export interface DesktopAuditTrendPoint {
  date: string;
  total: number;
  succeeded?: number;
  failed?: number;
  denied?: number;
}

export interface DesktopAuditDimensionCount {
  key: string;
  label?: string | null;
  count: number;
}

export interface DesktopAuditOutcomeCounts {
  succeeded: number;
  failed: number;
  denied: number;
}

export interface DesktopAuditStatsQuery extends DesktopAuditFilters {
  kind?: DesktopAuditKind;
  windowDays?: number;
}

export interface DesktopAuditStats {
  from: string;
  to: string;
  total: number;
  outcomes?: DesktopAuditOutcomeCounts;
  dailyTrend?: DesktopAuditTrendPoint[];
  categories?: DesktopAuditDimensionCount[];
  topServices?: DesktopAuditDimensionCount[];
  topOperations?: DesktopAuditDimensionCount[];
  topResources?: DesktopAuditDimensionCount[];
  topActors?: DesktopAuditDimensionCount[];
  readableFields: DesktopAuditFieldName[];
}

export interface DesktopAuditListQuery extends DesktopAuditFilters {
  kind?: DesktopAuditKind;
  limit: number;
  offset: number;
}

export interface DesktopAuditPage {
  items: DesktopAuditRecord[];
  total: number;
}

export interface DesktopAuditExportField {
  label: string;
  name: DesktopAuditFieldName;
}

export interface DesktopAuditExportOptions {
  fields: DesktopAuditExportField[];
}

export interface DesktopAuditExportCreate {
  fields: DesktopAuditFieldName[];
  filters: DesktopAuditFilters;
}

export interface DesktopAuditExport {
  createdAt: string;
  completedAt?: string | null;
  expiresAt: string;
  id: string;
  rowCount: number;
  status:
    | "cancelled"
    | "failed"
    | "published"
    | "queued"
    | "retrying"
    | "running"
    | "succeeded"
    | "timed-out";
  progress: number;
  attemptCount: number;
  cancellationRequested: boolean;
  errorCode: string | null;
  errorMessage: string | null;
}

export interface DesktopAuditPublishedExport {
  id: string;
  status: "published";
}

export interface DesktopAudit {
  stats(query?: DesktopAuditStatsQuery): Promise<DesktopAuditStats>;
  list(query: DesktopAuditListQuery): Promise<DesktopAuditPage>;
  detail(eventId: string, kind?: DesktopAuditKind): Promise<DesktopAuditRecord>;
  exportOptions(kind?: DesktopAuditKind): Promise<DesktopAuditExportOptions>;
  createExport(
    input: DesktopAuditExportCreate,
    kind?: DesktopAuditKind,
  ): Promise<DesktopAuditExport>;
  exportHistory(kind?: DesktopAuditKind): Promise<{ items: DesktopAuditExport[]; total: number }>;
  exportStatus(id: string, kind?: DesktopAuditKind): Promise<DesktopAuditExport>;
  cancelExport(id: string, kind?: DesktopAuditKind): Promise<DesktopAuditExport>;
  publishExport(id: string, kind?: DesktopAuditKind): Promise<DesktopAuditPublishedExport>;
  downloadExport(id: string, kind?: DesktopAuditKind): Promise<void>;
}

export type DesktopAuditMethod =
  | "audit.cancelExport"
  | "audit.createExport"
  | "audit.detail"
  | "audit.downloadExport"
  | "audit.exportOptions"
  | "audit.exportHistory"
  | "audit.exportStatus"
  | "audit.list"
  | "audit.stats"
  | "audit.publishExport";
