import JSONbig from "json-bigint";
import type { AppManifest } from "@desktop/core";
import type { DesktopConfigurationKind, DesktopResourceQuerySchema } from "@desktop/contracts";
import { expect, type Page, type Route } from "@playwright/test";
import { fixtureCatalog, installSession, json } from "./session";

const lossless = JSONbig({ strict: true, alwaysParseAsBig: true });
export const configurationId = "71000000-0000-0000-0000-000000000001";
export const configurationGroupId = "72000000-0000-0000-0000-000000000001";
export const preciseDecimal = "12345678901234567890.123456789";
export interface ConfigurationFixtureRow {
  id: string;
  version: string;
  updatedAt: string;
  editableFields: string[];
  isBuiltIn: boolean;
  key?: string;
  name?: string;
  group?: string;
  description?: string | null;
  valueType?: string;
  isSensitive?: boolean;
  hasValue?: boolean;
  valueJson?: string;
  validationJson?: string;
  effectMode?: string;
}
export interface ConfigurationFixtureGroup {
  id: string;
  version: string;
  key: string;
  name: string;
  count: number;
  parentId?: string | null;
}
function recordBody(row: ConfigurationFixtureRow): Record<string, unknown> {
  const { valueJson, validationJson, version } = row;
  const metadata: Record<string, unknown> = { ...row, editableFields: [] };
  delete metadata.valueJson;
  delete metadata.validationJson;
  delete metadata.version;
  return {
    ...metadata,
    version: lossless.parse(version) as unknown,
    ...(valueJson === undefined ? {} : { value: lossless.parse(valueJson) as unknown }),
    ...(validationJson === undefined
      ? {}
      : { validation: lossless.parse(validationJson) as unknown }),
  };
}
function groupBody(row: ConfigurationFixtureGroup) {
  return { ...row, version: lossless.parse(row.version) as unknown };
}
function fixturePatch(text: string): Partial<ConfigurationFixtureRow> {
  const parsed = lossless.parse(text) as Record<string, unknown>;
  const { value, validation, ...metadata } = parsed;
  const plain = JSON.parse(lossless.stringify(metadata)) as Partial<ConfigurationFixtureRow>;
  delete plain.version;
  return {
    ...plain,
    ...("value" in parsed ? { valueJson: lossless.stringify(value) } : {}),
    ...("validation" in parsed ? { validationJson: lossless.stringify(validation) } : {}),
  };
}
const rawJson = (route: Route, body: object) =>
  route.fulfill({ contentType: "application/json", body: lossless.stringify(body) });

export const configurationApp = (kind: DesktopConfigurationKind = "parameters"): AppManifest => ({
  id: "system-parameters",
  packageName: "@mistyberry/system-parameters",
  menuId: kind === "parameters" ? "config.parameter" : "config.parameter",
  name: "系统参数",
  description: "基础配置管理",
  icon: "Settings",
  version: "1.0.0",
  entryUrl: "http://127.0.0.1:5687/",
  protocolVersion: 1,
  permissions: ["config.parameter/read"],
  optionalPermissions: ["create", "edit", "delete", "history"].map(
    (action) => `config.parameter/${action}`,
  ),
  defaultSize: { width: 1120, height: 740 },
  minSize: { width: 800, height: 520 },
});

export async function configurationFixture(
  page: Page,
  kind: DesktopConfigurationKind = "parameters",
  actions = ["read", "create", "edit", "delete", "history"],
) {
  await installSession(page);
  const editableFields = ["group", "name", "description", "value", "validation", "effectMode"];
  const state = {
    actions,
    resourceVersion: "9007199254740993",
    listStatus: 200,
    writeStatus: 200,
    writes: [] as Array<{ method: string; path: string; text: string }>,
    queries: [] as Array<{
      path: string;
      page: number;
      pageSize: number;
      query: string;
      resourceQuery?: unknown;
    }>,
    querySchema: {
      resource: "config.parameter",
      action: "read",
      fields: [
        {
          name: "key",
          label: "标识",
          valueType: "text",
          operators: ["contains"],
          sortable: true,
        },
        {
          name: "name",
          label: "名称",
          valueType: "text" as const,
          operators: ["contains"],
          sortable: true,
        },
      ],
      view: {
        filters: [{ field: "key", label: "标识", control: "text", operator: "contains" }],
        sortableFields: ["key"],
        defaultSort: [{ field: "key", direction: "asc" }],
      },
    } as DesktopResourceQuerySchema | null,
    rows: [
      {
        id: configurationId,
        version: "9007199254740993",
        updatedAt: "2026-10-06T06:00:00Z",
        editableFields,
        isBuiltIn: false,
        key: "decimal_limit",
        name: "高精度参数",
        group: "general",
        description: "",
        valueType: "decimal",
        isSensitive: false,
        hasValue: true,
        valueJson: preciseDecimal,
        validationJson: "{}",
        effectMode: "immediate",
      },
    ] as ConfigurationFixtureRow[],
    groups: [
      {
        id: configurationGroupId,
        version: "1",
        key: "general",
        name: "通用分组",
        count: 1,
      },
    ] as ConfigurationFixtureGroup[],
    exportFields: ["key", "name", "valueType", "value", "effectMode", "version"],
  };
  await page.unroute("**/api/identity/auth/desktop-catalog");
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, {
      ...fixtureCatalog,
      apps: [...fixtureCatalog.apps, configurationApp(kind)],
    }),
  );
  await page.unroute("**/api/identity/admin/access**");
  await page.route("**/api/identity/admin/access**", (route) => {
    const url = new URL(route.request().url());
    return json(route, {
      isHighestAdministrator: false,
      permissions: [{ resource: "config.parameter", actions: state.actions }],
      ...(url.searchParams.has("queryResource") ? { querySchema: state.querySchema } : {}),
      ...(url.searchParams.has("exportResource") ? { exportableFields: state.exportFields } : {}),
    });
  });
  const base = `/api/configuration/${kind}`;
  await page.route(`**${base}**`, async (route) => {
    const request = route.request(),
      url = new URL(request.url()),
      path = url.pathname;
    const method = request.method(),
      text = request.postData() ?? "";
    const current = Number(url.searchParams.get("page") ?? 1),
      pageSize = Number(url.searchParams.get("pageSize") ?? 20);
    const query = url.searchParams.get("query") ?? "";
    const resourceQueryText = url.searchParams.get("resourceQuery");
    const resourceQuery = resourceQueryText
      ? (JSON.parse(resourceQueryText) as unknown)
      : undefined;
    if (method === "GET")
      state.queries.push({ path, page: current, pageSize, query, resourceQuery });
    else {
      state.writes.push({ method, path, text });
      if (state.writeStatus !== 200)
        return json(
          route,
          {
            code: "configuration_conflict",
            message: state.writeStatus === 409 ? "记录已被修改，请刷新后重试" : "操作权限已收回",
          },
          state.writeStatus,
        );
    }
    if (method === "GET" && state.listStatus !== 200)
      return json(
        route,
        { code: "permission_denied", message: "配置读取权限已收回" },
        state.listStatus,
      );
    const group = path.match(/\/groups(?:\/([^/]+))?$/);
    if (group) {
      if (method === "GET") {
        const rows = state.groups.filter((row) => `${row.name} ${row.key}`.includes(query));
        return rawJson(route, {
          items: rows.slice((current - 1) * pageSize, current * pageSize).map(groupBody),
          total: rows.length,
        });
      }
      const row = state.groups.find((item) => item.id === group[1]);
      if (method === "DELETE") {
        state.groups = state.groups.filter((item) => item !== row);
        return route.fulfill({ status: 204 });
      }
      const body = JSON.parse(text) as Partial<ConfigurationFixtureGroup>;
      if (row) Object.assign(row, body, { version: String(BigInt(row.version) + 1n) });
      const result = row ?? {
        id: `72000000-0000-0000-0000-${String(state.groups.length + 1).padStart(12, "0")}`,
        key: "new",
        name: "new",
        parentId: null,
        ...body,
        count: 0,
        version: "1",
      };
      if (!row) state.groups.push(result);
      return rawJson(route, {
        id: result.id,
        key: result.key,
        name: result.name,
        version: lossless.parse(result.version) as unknown,
      });
    }
    const target = path.match(new RegExp(`^${base}/([^/]+)(?:/(edit-access|history))?$`));
    const row = state.rows.find((item) => item.id === target?.[1]);
    if (method === "GET") {
      if (!target) {
        const dynamicKey = (
          resourceQuery as { filters?: Array<{ field: string; value: unknown }> } | undefined
        )?.filters?.find((filter) => filter.field === "key")?.value;
        const rows = state.rows.filter(
          (item) =>
            `${item.key} ${item.name ?? ""}`.includes(query) &&
            (typeof dynamicKey !== "string" || item.key?.includes(dynamicKey)) &&
            (!url.searchParams.get("group") || item.group === url.searchParams.get("group")),
        );
        return rawJson(route, {
          items: rows.slice((current - 1) * pageSize, current * pageSize).map(recordBody),
          total: rows.length,
          version: lossless.parse(state.resourceVersion) as unknown,
        });
      }
      if (!row) return json(route, { message: "配置不存在" }, 404);
      if (target[2] === "edit-access")
        return rawJson(route, {
          id: row.id,
          version: lossless.parse(row.version) as unknown,
          editableFields: row.editableFields,
        });
      if (target[2] === "history") {
        const items = Array.from({ length: 23 }, (_, index) => ({
          id: `73000000-0000-0000-0000-${String(index + 1).padStart(12, "0")}`,
          recordId: row.id,
          version: index + 1,
          resourceVersion: index + 1,
          operation: "edit",
          changedFields: ["name"],
          actor: { kind: 1, actorId: "admin", displayName: "配置管理员" },
          occurredAt: "2026-10-06T06:00:00Z",
        }));
        return rawJson(route, {
          items: items.slice((current - 1) * pageSize, current * pageSize),
          total: items.length,
        });
      }
      return rawJson(route, recordBody(row));
    }
    const expected =
      method === "DELETE"
        ? url.searchParams.get("version")
        : (lossless.parse(text) as { version?: { toString(): string } }).version?.toString();
    if (method !== "POST" && expected !== row?.version)
      return json(route, { message: "版本冲突" }, 409);
    if (method === "DELETE") {
      state.rows = state.rows.filter((item) => item !== row);
      return route.fulfill({ status: 204 });
    }
    const result = row ?? {
      id: `71000000-0000-0000-0000-${String(state.rows.length + 1).padStart(12, "0")}`,
      version: "0",
      updatedAt: "2026-10-06T06:00:00Z",
      isBuiltIn: false,
      editableFields,
      hasValue: true,
    };
    Object.assign(result, fixturePatch(text), { version: String(BigInt(result.version) + 1n) });
    if (!row) state.rows.push(result);
    return rawJson(route, {
      id: result.id,
      version: lossless.parse(result.version) as unknown,
      resourceVersion: lossless.parse("9007199254740994") as unknown,
    });
  });
  return state;
}

export async function openConfiguration(page: Page, kind: DesktopConfigurationKind = "parameters") {
  const name = kind === "parameters" ? "系统参数" : "系统参数";
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: name }).click();
  const win = page.locator(`.desktop-window[aria-label="${name}"]`);
  const frame = page.frameLocator(`iframe[aria-label="${name}"]`);
  await expect(frame.getByTestId("configuration-management")).toBeVisible({ timeout: 15_000 });
  return { win, frame };
}
