import type { AppManifest } from "@desktop/core";
import type { DesktopFoundationAdminKind, DesktopResourceQueryView } from "@desktop/contracts";
import { expect, type Page, type Route } from "@playwright/test";
import { fixtureCatalog, installSession, json } from "./session";

import { permissionApp } from "./permissionManagement";
export function foundationApp(kind: DesktopFoundationAdminKind = "permissions"): AppManifest {
  return { ...permissionApp, foundationManagement: kind };
}
export async function foundationFixture(
  page: Page,
  kind: DesktopFoundationAdminKind = "permissions",
) {
  await installSession(page);
  const app = foundationApp(kind);
  const resource = "identity.permission";
  await page.unroute("**/api/identity/auth/desktop-catalog");
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, { ...fixtureCatalog, apps: [...fixtureCatalog.apps, app] }),
  );
  await page.unroute("**/api/identity/admin/access**");
  const permissions = [{ resource, actions: ["read", "edit"] }];
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions,
    }),
  );
  const state = {
    writes: [] as Array<{ path: string; body: string | null }>,
    permissionReadStatus: 200,
    permissionWriteStatus: 200,
    endpointAccessValid: true,
    endpointEditableFields: ["isEnabled", "permissionMode", "permissions"],
    permissionQueryView: {
      filters: [],
      sortableFields: [],
      defaultSort: [],
    } as DesktopResourceQueryView,
  };
  const permission = {
    resource: "fixture.resource",
    name: "示例资源",
    isOverridden: false,
    description: "示例权限说明",
    version: "0",
    targetService: "mistyberry-identity",
    type: "resource",
    group: null,
    parentResource: null,
    sort: 10,
    actions: ["read"],
    actionDefinitions: [
      {
        name: "read",
        label: "查询",
        description: "读取夹具数据",
        sort: 10,
        isOverridden: false,
        version: "0",
        endpoints: ["GET /api/fixture"],
        endpointIds: [],
        isMutation: false,
        isExport: true,
      },
    ],
    fields: [
      {
        name: "key",
        label: "标识",
        description: null,
        sort: 10,
        isOverridden: false,
        version: "0",
        canEdit: false,
        supportsMaskedView: false,
        supportsExport: false,
      },
      {
        name: "secret",
        label: "秘密",
        description: null,
        sort: 20,
        isOverridden: false,
        version: "0",
        canEdit: false,
        supportsMaskedView: true,
        supportsExport: false,
      },
    ],
    queryDefinition: {
      action: "read",
      fields: [
        {
          name: "key",
          label: "标识",
          valueType: "text",
          operators: ["contains"],
          sortable: true,
        },
      ],
    },
    get queryView() {
      return state.permissionQueryView;
    },
    mutationActions: [],
    exportActions: ["read"],
    origin: "registered",
    lifecycle: "active",
  };
  const original = {
    name: permission.name,
    description: permission.description,
    sort: permission.sort,
  };
  const displayNode = (route: Route) => {
    const url = new URL(route.request().url());
    const parts = url.pathname.split("/");
    const catalogIndex = parts.indexOf("permission-catalog");
    const nodeKind = parts[catalogIndex + 1] ?? "resource";
    const serviceId = decodeURIComponent(parts[catalogIndex + 2] ?? permission.targetService);
    const key = decodeURIComponent(parts[catalogIndex + 3] ?? permission.resource);
    const parentKey = url.searchParams.get("parentKey");
    const node =
      nodeKind === "action"
        ? permission.actionDefinitions.find((item) => item.name === key)
        : nodeKind === "field"
          ? permission.fields.find((item) => item.name === key)
          : permission;
    return {
      kind: nodeKind,
      serviceId,
      parentKey,
      key,
      name: node && "label" in node ? node.label : permission.name,
      description: node?.description ?? null,
      sort: node?.sort ?? permission.sort,
      lifecycle: permission.lifecycle,
      isOverridden: node?.isOverridden ?? false,
      version: node?.version ?? permission.version,
    };
  };
  await page.route("**/api/identity/admin/permissions", (route) =>
    state.permissionReadStatus === 200
      ? json(route, {
          items: [
            {
              ...permission,
              isOverridden: false,
              type: "module",
              name: "示例模块",
              resource: "fixture.module",
              actions: [],
              actionDefinitions: [],
              fields: [],
            },
            permission,
          ],
          endpoints: [
            {
              serviceId: "mistyberry-identity",
              id: "fixture-admin-get",
              moduleKey: "fixture.module",
              name: "示例管理接口",
              description:
                "读取管理接口的操作与字段配置，并返回完整的模块信息和资源明细以供业务人员核对",
              handler: "FixtureController.Get",
              exposure: "admin",
              httpMethod: "GET",
              routePattern: "/api/fixture",
              access: {
                kind: "admin",
                policy: "admin",
                permissionMode: "all",
                allowedCallers: [],
                permissions: [{ resource: "fixture.resource", action: "read" }],
              },
              request: null,
              responses: [{ status: 200, kind: "json", contract: "FixtureResponse" }],
              lifecycle: "active",
              sort: 10,
              isOverridden: false,
              version: "endpoint-v1",
            },
          ],
          total: 2,
          isHighestAdministrator: true,
          delegableGrants: [],
        })
      : json(route, { code: "forbidden", message: "权限已撤回" }, 403),
  );
  await page.route("**/api/identity/admin/permission-catalog/*/*/*/edit-access**", (route) =>
    json(route, {
      editableFields: ["name", "description", "sort"],
      item: displayNode(route),
    }),
  );
  await page.route("**/api/identity/admin/permission-catalog/*/*/*/display**", (route) => {
    if (route.request().method() !== "GET")
      state.writes.push({
        path: new URL(route.request().url()).pathname,
        body: route.request().postData(),
      });
    const body = JSON.parse(route.request().postData() ?? "{}") as {
      name?: string;
      description?: string | null;
      sort?: number;
    };
    const item = displayNode(route);
    if (state.permissionWriteStatus !== 200)
      return json(route, { code: "version-conflict", message: "目录已更新" }, 409);
    const reset = route.request().method() === "DELETE";
    const changes = {
      ...(reset ? original : { name: body.name, description: body.description, sort: body.sort }),
      isOverridden: !reset,
      version: String(Number(item.version) + 1),
    };
    if (item.kind === "resource") Object.assign(permission, changes);
    return json(route, { ...item, ...changes });
  });
  await page.route("**/api/identity/admin/permission-catalog/maintenance-settings", (route) => {
    if (route.request().method() === "PUT")
      state.writes.push({
        path: new URL(route.request().url()).pathname,
        body: route.request().postData(),
      });
    return json(route, {
      catalogRetirementEnabled: true,
      catalogRetentionDays: 30,
      catalogScheduleKind: "interval",
      catalogIntervalSeconds: 86400,
      partitionsEnabled: true,
      deliveryHistoryRetentionDays: 90,
      partitionScheduleKind: "interval",
      partitionIntervalSeconds: 21600,
      timeZoneId: "Asia/Shanghai",
      revision: "1",
      retirementLastStatus: "succeeded",
      partitionLastStatus: "running",
      retirementNextRunAt: null,
      partitionNextRunAt: null,
    });
  });
  await page.route("**/api/identity/admin/permission-catalog/endpoints/*/*/access**", (route) => {
    if (route.request().method() !== "GET")
      state.writes.push({
        path: new URL(route.request().url()).pathname,
        body: route.request().postData(),
      });
    return json(route, {
      serviceId: "mistyberry-identity",
      endpointId: "fixture-admin-get",
      kind: "admin",
      policy: "admin",
      allowedCallers: [],
      editableFields: state.endpointEditableFields,
      default: {
        permissionMode: "all",
        permissions: [{ resource: "fixture.resource", action: "read" }],
      },
      effective: {
        isEnabled: route.request().method() === "PUT" ? false : true,
        permissionMode: "all",
        permissions: [
          {
            resource: "fixture.resource",
            action: state.endpointAccessValid ? "read" : "retired",
          },
        ],
      },
      isOverridden: true,
      isValid: state.endpointAccessValid,
      validationError: state.endpointAccessValid ? null : "引用的权限动作已退役",
      version: "endpoint-v2",
    });
  });
  return state;
}

export async function openFoundation(page: Page, kind: DesktopFoundationAdminKind = "permissions") {
  const name = foundationApp(kind).name;
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: name }).click();
  const frame = page.frameLocator(`iframe[aria-label="${name}"]`);
  await expect(frame.getByTestId("foundation-management")).toBeVisible({ timeout: 15_000 });
  return frame;
}
