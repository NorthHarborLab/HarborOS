import type {
  DesktopAuditExport,
  DesktopAuditFieldName,
  DesktopAuditFilters,
  DesktopAuditRecord,
} from "@mistyberry/desktop-sdk";

export interface AuditActions {
  export: boolean;
  read: boolean;
}

export interface AuditFilterDraft {
  actorId: string;
  category: "" | NonNullable<DesktopAuditFilters["category"]>;
  from: string;
  operation: string;
  outcome: "" | NonNullable<DesktopAuditFilters["outcome"]>;
  sourceService: string;
  targetId: string;
  targetResource: string;
  to: string;
}

export type AuditRow = DesktopAuditRecord & { __rowKey: string };

export interface AuditExportRow {
  createdAt: string;
  expiresAt: string;
  id: string;
  rowCount: number;
  status: DesktopAuditExport["status"];
  progress: number;
  attemptCount: number;
  cancellationRequested: boolean;
  errorCode: string | null;
  errorMessage: string | null;
}

export interface AuditDetailEntry {
  key: keyof DesktopAuditRecord;
  label: string;
  value: string;
}

export interface AuditExportSelection {
  fields: DesktopAuditFieldName[];
}
