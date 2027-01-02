import type {
  DesktopAudit,
  DesktopAuditCategory,
  DesktopAuditExport,
  DesktopAuditExportCreate,
  DesktopAuditFieldName,
  DesktopAuditFilters,
  DesktopAuditKind,
  DesktopAuditListQuery,
  DesktopAuditRecord,
  DesktopAuditStats,
  DesktopAuditStatsQuery,
} from "@desktop/contracts";
import { createSnowflakeId, type AppManifest } from "@desktop/core";
import { requestUrl } from "../auth/requestUrl";
import { appAccess, kernelClient, required, unsupported } from "../identityAdministration/kernel";

const access = appAccess((app) => app.auditManagement === "person");
export function canUseAuditManagement(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  kind: DesktopAuditKind,
  permission: string,
) {
  return (
    (kind === "person" || kind === "system") && access(running, installed, permissions, permission)
  );
}
interface Event {
  id: string;
  category: string;
  action: string;
  actorUsername: string;
  target: string;
  outcome: string;
  detail: string;
  clientIp: string;
  createdAtMs: number;
}
interface Selection {
  month?: string;
  search?: string;
}
type ExportInput = DesktopAuditExportCreate & {
  format?: "csv" | "json";
  filters: DesktopAuditFilters & Selection;
};
interface AuditBridge extends DesktopAudit {
  months(): Promise<string[]>;
  list(query: DesktopAuditListQuery & Selection): ReturnType<DesktopAudit["list"]>;
  stats(query?: DesktopAuditStatsQuery & Selection): Promise<DesktopAuditStats>;
  createExport(input: ExportInput, kind?: DesktopAuditKind): Promise<DesktopAuditExport>;
}
const fields: DesktopAuditFieldName[] = [
  "eventId",
  "occurredAtUtc",
  "actorName",
  "actorId",
  "category",
  "operation",
  "outcome",
  "sourceService",
  "targetResource",
  "targetId",
  "reason",
];
function category(name: string): DesktopAuditCategory {
  switch (name) {
    case "auth":
    case "login":
      return "login";
    case "secret":
    case "sensitive":
      return "sensitive";
    case "sudo":
    case "authorization":
      return "authorization";
    default:
      return "operation";
  }
}
function record(event: Event) {
  return {
    eventId: event.id,
    actorName: event.actorUsername,
    actorId: event.actorUsername,
    operation: event.action,
    sourceService: event.category,
    category: category(event.category),
    targetId: event.target,
    targetResource: event.target,
    reason: event.detail,
    clientIp: event.clientIp,
    occurredAtUtc: new Date(event.createdAtMs).toISOString(),
    outcome:
      event.outcome === "success" ? "Succeeded" : event.outcome === "denied" ? "Denied" : "Failed",
  } satisfies DesktopAuditRecord & { clientIp: string };
}
type Row = ReturnType<typeof record>;
function counts(rows: Row[]) {
  const result = { succeeded: 0, failed: 0, denied: 0 };
  for (const row of rows) {
    if (row.outcome === "Succeeded") result.succeeded++;
    else if (row.outcome === "Denied") result.denied++;
    else result.failed++;
  }
  return result;
}
function dimension(rows: Row[], key: keyof Row) {
  const map = new Map<string, number>();
  for (const row of rows) map.set(row[key], (map.get(row[key]) ?? 0) + 1);
  return Array.from(map, ([key, count]) => ({ key, count })).sort((a, b) => b.count - a.count);
}
function csvCell(value: string) {
  const safe = /^\s*[=+@-]|^[\r\n\t]/.test(value) ? "'" + value : value;
  return '"' + safe.replaceAll('"', '""') + '"';
}
function file(rows: Row[], selected: DesktopAuditFieldName[], format: "json" | "csv") {
  const columns = selected.length ? selected.filter((field) => fields.includes(field)) : fields;
  const values = rows.map((row: DesktopAuditRecord) =>
    Object.fromEntries(columns.map((field) => [field, row[field]])),
  );
  if (format === "json") return new Blob([JSON.stringify(values)], { type: "application/json" });
  const csv = [
    columns.join(","),
    ...values.map((row) => columns.map((key) => csvCell(String(row[key] ?? ""))).join(",")),
  ].join("\r\n");
  return new Blob(["\uFEFF", csv], { type: "text/csv;charset=utf-8" });
}
interface LocalExport {
  kind: DesktopAuditKind;
  info: DesktopAuditExport;
  blob?: Blob;
  format: "csv" | "json";
}
export function createAuditManagementBridge(options: {
  active(): boolean;
  can(kind: DesktopAuditKind, permission: string): boolean;
  kind?: DesktopAuditKind;
  signal: AbortSignal;
}): AuditBridge {
  const defaultKind = options.kind ?? "person";
  const client = (kind = defaultKind) =>
    kernelClient(options, () =>
      options.can(kind, kind === "person" ? "audit.event/read" : "audit.system/read"),
    );
  const history = new Map<string, LocalExport>();
  const details = new Map<string, Row>();
  options.signal.addEventListener(
    "abort",
    () => {
      history.clear();
      details.clear();
    },
    { once: true },
  );
  async function months(kind = defaultKind) {
    return (await client(kind).send<{ months: string[] }>("/api/system/audit/months")).months;
  }
  async function events(query: DesktopAuditFilters & Selection, kind: DesktopAuditKind) {
    const { send } = client(kind);
    const start = query.from ? Date.parse(query.from) : -Infinity;
    const end = query.to ? Date.parse(query.to) : Infinity;
    let selected: (string | undefined)[] = [query.month];
    if (!query.month && (query.from || query.to)) {
      selected = (await months(kind)).filter(
        (month) =>
          (!query.from || month >= query.from.slice(0, 7)) &&
          (!query.to || month <= query.to.slice(0, 7)),
      );
    }
    const rows: Row[] = [];
    for (const month of selected) {
      // There is no cursor or offset. Fetch the kernel maximum before local paging.
      const url = requestUrl("/api/system/audit/events", {
        month,
        category: query.sourceService,
        search: query.search,
        limit: 1000,
      });
      const { items } = await send<{ items: Event[]; activeMonth: string }>(url);
      for (const event of items) {
        if (event.createdAtMs < start || event.createdAtMs > end) continue;
        const row = record(event);
        if (
          (
            [
              "actorId",
              "category",
              "operation",
              "outcome",
              "sourceService",
              "targetId",
              "targetResource",
            ] as const
          ).every((key) => !query[key] || query[key] === row[key])
        )
          rows.push(row);
      }
    }
    return rows;
  }
  function local(id: string, kind = defaultKind) {
    client(kind).ensure();
    const entry = history.get(id);
    if (!entry || entry.kind !== kind || Date.parse(entry.info.expiresAt) <= Date.now())
      throw Object.assign(new Error("export_unavailable"), { status: 403, code: "FORBIDDEN" });
    return entry;
  }
  return {
    months: () => months(),
    async list(query) {
      const rows = await events(query, query.kind ?? defaultKind);
      const items = rows.slice(query.offset, query.offset + query.limit);
      details.clear();
      for (const row of items) details.set(row.eventId, row);
      return { items, total: rows.length };
    },
    async detail(id, kind = defaultKind) {
      client(kind).ensure();
      return required(
        details.get(id) ?? (await events({}, kind)).find((row) => row.eventId === id),
      );
    },
    async stats(query = {}) {
      const to = query.to ?? new Date().toISOString();
      const from =
        query.from ??
        (query.windowDays
          ? new Date(Date.parse(to) - query.windowDays * 86400000).toISOString()
          : undefined);
      const rows = await events({ ...query, from }, query.kind ?? defaultKind);
      const days = new Map<string, Row[]>();
      for (const row of rows) {
        const date = row.occurredAtUtc.slice(0, 10);
        if (!days.has(date)) days.set(date, []);
        days.get(date)!.push(row);
      }
      return {
        from: from ?? rows.at(-1)?.occurredAtUtc ?? to,
        to,
        total: rows.length,
        outcomes: counts(rows),
        dailyTrend: Array.from(days, ([date, items]) => ({
          date,
          total: items.length,
          ...counts(items),
        })).sort((a, b) => a.date.localeCompare(b.date)),
        categories: dimension(rows, "category"),
        topServices: dimension(rows, "sourceService"),
        topOperations: dimension(rows, "operation"),
        topResources: dimension(rows, "targetResource"),
        topActors: dimension(rows, "actorName"),
        readableFields: [...fields],
      };
    },
    async exportOptions(kind) {
      client(kind).ensure();
      return { fields: fields.map((name) => ({ name, label: name })) };
    },
    async createExport({ fields, filters, format = "csv" }, kind = defaultKind) {
      const rows = await events(filters, kind);
      client(kind).ensure();
      const now = Date.now();
      const info: DesktopAuditExport = {
        id: createSnowflakeId(),
        status: "succeeded",
        rowCount: rows.length,
        progress: 100,
        attemptCount: 1,
        createdAt: new Date(now).toISOString(),
        completedAt: new Date(now).toISOString(),
        expiresAt: new Date(now + 3600000).toISOString(),
        cancellationRequested: false,
        errorCode: null,
        errorMessage: null,
      };
      history.set(info.id, { kind, info, format, blob: file(rows, fields, format) });
      return { ...info };
    },
    async exportHistory(kind = defaultKind) {
      client(kind).ensure();
      const items: DesktopAuditExport[] = [];
      for (const [id, entry] of history) {
        if (Date.parse(entry.info.expiresAt) <= Date.now()) history.delete(id);
        else if (entry.kind === kind) items.unshift({ ...entry.info });
      }
      return { items, total: items.length };
    },
    async exportStatus(id, kind) {
      return { ...local(id, kind).info };
    },
    async cancelExport(id, kind) {
      const entry = local(id, kind);
      entry.blob = undefined;
      entry.info.status = "cancelled";
      entry.info.cancellationRequested = true;
      return { ...entry.info };
    },
    publishExport: unsupported,
    async downloadExport(id, kind) {
      const { blob, format } = local(id, kind);
      const url = URL.createObjectURL(required(blob));
      try {
        const link = document.createElement("a");
        link.href = url;
        link.download = "mistyberry-audit-" + id + "." + format;
        link.click();
      } finally {
        setTimeout(() => URL.revokeObjectURL(url), 0);
      }
    },
  };
}
