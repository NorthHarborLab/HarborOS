import type { AppManifest } from "@desktop/core";
import type {
  DesktopAuditFieldName,
  DesktopAuditFilters,
  DesktopAuditKind,
  DesktopAuditRecord,
  DesktopAuditSettingsUpdate,
  DesktopAuditStats,
  DesktopAuditStatsQuery,
  DesktopAuditDimensionCount,
} from "@desktop/contracts";
import { expect, type Page, type Route } from "@playwright/test";
import { fixtureCatalog, installSession, json } from "./session";

export const auditEventId = "257324193587204101";
export const auditExportId = "257324193587204102";

export type AuditAction = "export" | "read" | "edit" | "cleanup";
export type AuditFixtureTab = DesktopAuditKind | "settings";

export interface AuditListRequest extends DesktopAuditFilters {
  kind: DesktopAuditKind;
  limit: number;
  offset: number;
}

export interface AuditExportRequest {
  fields: DesktopAuditFieldName[];
  filters: DesktopAuditFilters;
  kind: DesktopAuditKind;
}

export const auditApp = (): AppManifest => ({
  id: "system-audit",
  packageName: "@mistyberry/system-audit",
  menuId: "audit.system",
  name: "系统审计",
  description: "检索人员与系统操作审计事件、查看统计图表、管理导出任务及审计配置",
  icon: "ClipboardCheck",
  version: "1.1.1",
  entryUrl: "http://127.0.0.1:5689/",
  protocolVersion: 1,
  permissionMode: "any",
  permissions: ["audit.event/read", "audit.system/read", "audit.settings/read"],
  optionalPermissions: [
    "audit.event/export",
    "audit.system/export",
    "audit.settings/edit",
    "audit.settings/cleanup",
  ],
  auditManagement: "person",
  defaultSize: { width: 1180, height: 720 },
  minSize: { width: 820, height: 520 },
});

export function auditRecord(
  id: string,
  index = 1,
  fields: Partial<DesktopAuditRecord> = {},
): DesktopAuditRecord {
  return {
    eventId: id,
    occurredAtUtc: `2026-10-06T06:${String(index % 60).padStart(2, "0")}:00Z`,
    receivedAtUtc: `2026-10-06T06:${String(index % 60).padStart(2, "0")}:01Z`,
    category: "operation",
    sourceService: "mistyberry-identity",
    operation: `identity.person.view.${index}`,
    actorId: "257324193587204103",
    actorName: "审计管理员",
    targetResource: "identity.person",
    targetId: `target-${index}`,
    outcome: "Succeeded",
    correlationId: `correlation-${index}`,
    changedFields: [],
    initiator: null,
    reason: null,
    errorCode: null,
    authorizationDecisionId: `decision-${index}`,
    ...fields,
  };
}

export async function auditFixture(
  page: Page,
  kind: AuditFixtureTab,
  actions: AuditAction[] = kind === "settings" ? ["read", "edit", "cleanup"] : ["read", "export"],
) {
  await installSession(page);
  const resource =
    kind === "person" ? "audit.event" : kind === "system" ? "audit.system" : "audit.settings";
  const state = {
    actions,
    records: [auditRecord(auditEventId)],
    permissions: [{ resource, actions }],
    settings: {
      retentionDays: 90,
      deliveryHistoryRetentionDays: 45,
      exportMaxRows: 10000,
      autoCleanupEnabled: true,
      cleanupScheduleKind: "cron",
      cleanupCronExpression: "0 20 3 * * ?",
      partitionsEnabled: false,
      partitionScheduleKind: "interval",
      partitionIntervalSeconds: 21600,
      timeZoneId: "Asia/Shanghai",
    } as Partial<DesktopAuditSettingsUpdate>,
    settingsStatus: 200,
    editableFields: actions.includes("edit") ? ["retentionDays"] : [],
    settingsWrites: [] as Array<{ path: string; body: string | null }>,
    exportFields: [
      { name: "eventId" as const, label: "事件 ID" },
      { name: "operation" as const, label: "操作" },
      { name: "outcome" as const, label: "结果" },
    ],
    exports: [] as Array<{
      id: string;
      status: "cancelled" | "published" | "queued" | "running" | "succeeded";
      rowCount: number;
      createdAt: string;
      expiresAt: string;
      progress: number;
      attemptCount: number;
      cancellationRequested: boolean;
      errorCode: null;
      errorMessage: null;
    }>,
    statsStatus: 200,
    statsRequests: [] as DesktopAuditStatsQuery[],
    readableStatsFields: Object.keys(auditRecord(auditEventId)) as DesktopAuditFieldName[],
    listRequests: [] as AuditListRequest[],
    detailRequests: [] as string[],
    optionRequests: 0,
    createRequests: [] as AuditExportRequest[],
    publishRequests: [] as string[],
    downloadRequests: [] as string[],
    listStatus: 200,
    detailStatus: 200,
    optionsStatus: 200,
    createStatus: 200,
    publishStatus: 200,
    downloadStatus: 200,
    statusRequests: 0,
  };

  await page.unroute("**/api/identity/auth/desktop-catalog");
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, {
      ...fixtureCatalog,
      apps: [...fixtureCatalog.apps, auditApp()],
    }),
  );
  await page.unroute("**/api/identity/admin/access**");
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: state.permissions,
    }),
  );
  await page.route("**/api/audit/**", async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    const path = url.pathname;
    const method = request.method();

    if (path === "/api/audit/settings" && method === "GET") {
      if (state.settingsStatus !== 200)
        return auditError(route, state.settingsStatus, "审计配置访问权限已收回");
      return json(route, {
        ...state.settings,
        canCleanup: state.actions.includes("cleanup"),
        editableFields: state.editableFields,
      });
    }
    if (path === "/api/audit/settings/edit-access" && method === "GET") {
      return json(route, {
        canCleanup: state.actions.includes("cleanup"),
        editableFields: state.editableFields,
      });
    }
    if (path === "/api/audit/settings" && method === "PUT") {
      Object.assign(state.settings, request.postDataJSON() as Partial<DesktopAuditSettingsUpdate>);
      state.settingsWrites.push({ path, body: request.postData() });
      return json(route, { success: true });
    }
    if (path === "/api/audit/settings/cleanup" && method === "POST") {
      state.settingsWrites.push({ path, body: request.postData() });
      return json(route, { cutoff: "2026-01-01T00:00:00Z", eventsRemoved: 4, exportsRemoved: 2 });
    }

    if (path === "/api/audit/stats" && method === "GET") {
      const query = {
        ...filtersFrom(url.searchParams),
        kind: url.searchParams.get("kind") as DesktopAuditKind,
        windowDays: Number(url.searchParams.get("windowDays") ?? 30),
      };
      state.statsRequests.push(query);
      if (state.statsStatus !== 200)
        return auditError(route, state.statsStatus, "审计读取权限已收回");
      return json(route, mockStats(state.records, query, state.readableStatsFields));
    }
    if (path === "/api/audit/events" && method === "GET") {
      const queryKind = url.searchParams.get("kind") as DesktopAuditKind;
      const offset = Number(url.searchParams.get("offset") ?? 0);
      const limit = Number(url.searchParams.get("limit") ?? 20);
      const filters = filtersFrom(url.searchParams);
      state.listRequests.push({ kind: queryKind, offset, limit, ...filters });
      if (state.listStatus !== 200)
        return auditError(route, state.listStatus, "审计读取权限已收回");
      const rows = state.records.filter((record) => matches(record, filters));
      return json(route, { items: rows.slice(offset, offset + limit), total: rows.length });
    }

    const detail = path.match(/^\/api\/audit\/events\/([^/]+)$/);
    if (detail && method === "GET") {
      const eventId = detail[1]!;
      state.detailRequests.push(eventId);
      if (state.detailStatus !== 200)
        return auditError(route, state.detailStatus, "审计详情权限已收回");
      const record = state.records.find((item) => item.eventId === eventId);
      return record
        ? json(route, record)
        : json(route, { code: "audit-event-not-found", message: "审计事件不存在" }, 404);
    }

    if (path === "/api/audit/export-options" && method === "GET") {
      state.optionRequests += 1;
      if (state.optionsStatus !== 200)
        return auditError(route, state.optionsStatus, "审计导出权限已收回");
      return json(route, { fields: state.exportFields });
    }

    if (path === "/api/audit/exports" && method === "GET")
      return json(route, { items: state.exports, total: state.exports.length });

    if (path === "/api/audit/exports" && method === "POST") {
      const body = request.postDataJSON() as AuditExportRequest;
      state.createRequests.push(body);
      if (state.createStatus !== 200)
        return auditError(route, state.createStatus, "导出范围或字段权限已变化");
      const item = {
        id: auditExportId,
        status: "queued" as const,
        rowCount: 0,
        createdAt: "2026-10-06T07:00:00Z",
        expiresAt: "2099-10-07T07:00:00Z",
        progress: 0,
        attemptCount: 0,
        cancellationRequested: false,
        errorCode: null,
        errorMessage: null,
      };
      state.exports = [item];
      return json(route, item);
    }

    const status = path.match(/^\/api\/audit\/exports\/([^/]+)$/);
    if (status && method === "GET") {
      state.statusRequests += 1;
      const item = state.exports.find((value) => value.id === status[1]);
      if (!item) return auditError(route, 404, "导出不存在");
      if (item.status === "queued")
        Object.assign(item, {
          status: "succeeded" as const,
          progress: 100,
          attemptCount: 1,
          rowCount: state.records.length,
        });
      return json(route, item);
    }

    const cancel = path.match(/^\/api\/audit\/exports\/([^/]+)\/cancel$/);
    if (cancel && method === "POST") {
      const item = state.exports.find((value) => value.id === cancel[1]);
      if (!item) return auditError(route, 404, "导出不存在");
      Object.assign(item, { status: "cancelled" as const, cancellationRequested: true });
      return json(route, item);
    }

    const publish = path.match(/^\/api\/audit\/exports\/([^/]+)\/publish$/);
    if (publish && method === "POST") {
      const id = publish[1]!;
      state.publishRequests.push(id);
      if (state.publishStatus !== 200)
        return auditError(route, state.publishStatus, "导出发布时授权已变化");
      const item = state.exports.find((value) => value.id === id);
      if (item) item.status = "published";
      return json(route, {
        id,
        status: "published",
        downloadUrl: `/api/audit/exports/${id}/download`,
      });
    }

    const download = path.match(/^\/api\/audit\/exports\/([^/]+)\/download$/);
    if (download && method === "GET") {
      const id = download[1]!;
      state.downloadRequests.push(id);
      if (state.downloadStatus !== 200)
        return auditError(route, state.downloadStatus, "导出已过期");
      return route.fulfill({
        status: 200,
        contentType: "text/csv; charset=utf-8",
        headers: {
          "Content-Disposition": `attachment; filename="mistyberry-audit-${id.replaceAll("-", "")}.csv"`,
        },
        body: "eventId,operation\n257324193587204101,identity.person.view\n",
      });
    }

    return route.fallback();
  });
  return state;
}

export async function openAudit(page: Page, kind: AuditFixtureTab | "analytics") {
  const name = "系统审计";
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: name }).click();
  const win = page.locator(`.desktop-window[aria-label="${name}"]`);
  const frame = page.frameLocator(`iframe[aria-label="${name}"]`);
  await expect(frame.getByTestId("audit-management")).toBeVisible({ timeout: 15_000 });
  const tabs = frame.getByRole("tablist", { name: "系统审计功能页" });
  if (kind === "settings") {
    const settings = win.getByTestId("window-settings-button");
    await expect(settings).toBeVisible();
    await expect(settings).toHaveAttribute("aria-pressed", "true");
    await expect(frame.getByRole("region", { name: "审计配置", exact: true })).toBeVisible();
    await expect(frame.getByTestId("audit-retention-panel")).toBeVisible();
    await expect(frame.locator(".audit-nav-rail")).toHaveCount(0);
  } else {
    await expect(tabs).toHaveAttribute("aria-orientation", "vertical");
    const first = tabs.getByRole("tab").first();
    await expect(first).toHaveAccessibleName("统计图表");
    await expect(first).toHaveAttribute("aria-selected", "true");
    await expect(tabs.getByRole("tab", { name: "审计配置" })).toHaveCount(0);
    await expect(frame.getByTestId("audit-analytics-panel")).toBeVisible();
    if (kind !== "analytics") {
      const tab = tabs.getByTestId(`audit-center-tab-${kind}`);
      await tab.click();
      await expect(tab).toHaveAttribute("aria-selected", "true");
    }
    await expect(frame.getByTestId("audit-management")).toHaveAttribute("data-kind", kind);
  }
  return { frame, win };
}

function filtersFrom(query: URLSearchParams): DesktopAuditFilters {
  const result: DesktopAuditFilters = {};
  for (const key of [
    "actorId",
    "category",
    "from",
    "operation",
    "outcome",
    "sourceService",
    "targetId",
    "targetResource",
    "to",
  ] as const) {
    const value = query.get(key);
    if (value) Reflect.set(result, key, value);
  }
  return result;
}

function matches(record: DesktopAuditRecord, filters: DesktopAuditFilters): boolean {
  return (
    (!filters.from || Date.parse(record.occurredAtUtc ?? "") >= Date.parse(filters.from)) &&
    (!filters.to || Date.parse(record.occurredAtUtc ?? "") < Date.parse(filters.to)) &&
    (!filters.actorId || record.actorId === filters.actorId) &&
    (!filters.category || record.category === filters.category) &&
    (!filters.operation || (record.operation ?? "").includes(filters.operation)) &&
    (!filters.outcome || record.outcome === filters.outcome) &&
    (!filters.sourceService || (record.sourceService ?? "").includes(filters.sourceService)) &&
    (!filters.targetId || (record.targetId ?? "").includes(filters.targetId)) &&
    (!filters.targetResource || (record.targetResource ?? "").includes(filters.targetResource))
  );
}

function auditError(route: Route, status: number, message: string): Promise<void> {
  const code =
    status === 410
      ? "audit-export-expired"
      : status === 409
        ? "audit-export-permission-changed"
        : "permission_denied";
  return json(route, { code, message }, status);
}

function mockStats(
  records: DesktopAuditRecord[],
  query: DesktopAuditStatsQuery,
  readableFields: DesktopAuditFieldName[],
): DesktopAuditStats {
  const day = 86400000;
  const offset = 8 * 3600000;
  const duration = (query.windowDays ?? 30) * day;
  // The fixture's business clock is fixed on the same day as auditRecord.
  const now = Date.parse("2026-10-06T08:00:00Z");
  const end = query.to
    ? Date.parse(query.to)
    : query.from
      ? Math.min(Date.parse(query.from) + duration, now + day)
      : Math.floor((now + offset) / day) * day + day - offset;
  const start = query.from ? Date.parse(query.from) : end - duration;
  const from = new Date(start).toISOString();
  const to = new Date(end).toISOString();
  const rows = records.filter((row) => matches(row, { ...query, from, to }));
  const can = (field: DesktopAuditFieldName) => readableFields.includes(field);
  const counts = (items: DesktopAuditRecord[]) => ({
    succeeded: items.filter((item) => item.outcome === "Succeeded").length,
    failed: items.filter((item) => item.outcome === "Failed").length,
    denied: items.filter((item) => item.outcome === "Denied").length,
  });
  const rank = (
    field: "category" | "sourceService" | "operation" | "actorId" | "targetResource",
    limit: number,
  ) => {
    const groups = new Map<string, DesktopAuditDimensionCount>();
    for (const row of [...rows].sort(
      (a, b) => Date.parse(a.occurredAtUtc!) - Date.parse(b.occurredAtUtc!),
    )) {
      const key = row[field];
      if (!key?.trim()) continue;
      const item = groups.get(key) ?? { key, count: 0 };
      item.count++;
      if (field === "actorId" && can("actorName") && row.actorName?.trim())
        item.label = row.actorName;
      groups.set(key, item);
    }
    return [...groups.values()]
      .sort((a, b) => b.count - a.count || a.key.localeCompare(b.key))
      .slice(0, limit);
  };
  const stats: DesktopAuditStats = { from, to, total: rows.length, readableFields };
  if (can("outcome")) stats.outcomes = counts(rows);
  if (can("occurredAtUtc")) {
    stats.dailyTrend = [];
    for (let t = Math.floor((start + offset) / day) * day - offset; t < end; t += day) {
      const items = rows.filter(
        (row) => Date.parse(row.occurredAtUtc!) >= t && Date.parse(row.occurredAtUtc!) < t + day,
      );
      stats.dailyTrend.push({
        date: new Date(t + offset).toISOString().slice(0, 10),
        total: items.length,
        ...(can("outcome") ? counts(items) : {}),
      });
    }
  }
  if (can("category")) stats.categories = rank("category", 4);
  if (can("sourceService")) stats.topServices = rank("sourceService", 8);
  if (can("operation")) stats.topOperations = rank("operation", 10);
  if (can("targetResource")) stats.topResources = rank("targetResource", 8);
  if (can("actorId") && query.kind === "person") stats.topActors = rank("actorId", 8);
  return stats;
}
