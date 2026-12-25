import type {
  DesktopAudit,
  DesktopAuditExportCreate,
  DesktopAuditFilters,
  DesktopAuditKind,
  DesktopAuditListQuery,
  DesktopAuditMethod,
} from "@desktop/contracts";

function defined<T extends object>(value: T): T {
  return Object.fromEntries(Object.entries(value).filter(([, item]) => item !== undefined)) as T;
}

export function createAuditClient(
  call: <T>(method: DesktopAuditMethod, params: object) => Promise<T>,
): DesktopAudit {
  const cleanFilters = (filters: DesktopAuditFilters) => defined({ ...filters });
  return {
    stats: (query = {}) => call("audit.stats", defined({ ...query })),
    list: (query: DesktopAuditListQuery) => call("audit.list", defined({ ...query })),
    detail: (eventId, kind?: DesktopAuditKind) => call("audit.detail", defined({ eventId, kind })),
    exportOptions: (kind?: DesktopAuditKind) => call("audit.exportOptions", defined({ kind })),
    exportHistory: (kind?: DesktopAuditKind) => call("audit.exportHistory", defined({ kind })),
    createExport: (input: DesktopAuditExportCreate, kind?: DesktopAuditKind) =>
      call(
        "audit.createExport",
        defined({
          input: { fields: [...input.fields], filters: cleanFilters(input.filters) },
          kind,
        }),
      ),
    exportStatus: (id, kind?: DesktopAuditKind) =>
      call("audit.exportStatus", defined({ id, kind })),
    cancelExport: (id, kind?: DesktopAuditKind) =>
      call("audit.cancelExport", defined({ id, kind })),
    publishExport: (id, kind?: DesktopAuditKind) =>
      call("audit.publishExport", defined({ id, kind })),
    downloadExport: (id, kind?: DesktopAuditKind) =>
      call("audit.downloadExport", defined({ id, kind })),
  };
}
