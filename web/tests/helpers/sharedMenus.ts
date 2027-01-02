import { expect, type Page } from "@playwright/test";
import { fixtureCatalog, installSession, json } from "./session";

export interface MenuRow {
  key: string;
  name: string;
  type: string;
  parentKey: string | null;
  icon: string;
  iconBackground?: string | null;
  sort: number;
  resourceKey: string | null;
  isEnabled: boolean;
  isHidden: boolean;
  editableFields: string[];
}
export interface MenuBinding {
  appId: string;
  name: string;
  installed: boolean;
  enabled: boolean;
  defaultMenuId: string | null;
  effectiveMenuId: string | null;
  overrideMenuId: string | null;
  revision: number;
  status: string;
  editableFields: string[];
}

export const sharedFields = [
  "name",
  "icon",
  "iconBackground",
  "parentKey",
  "sort",
  "isEnabled",
  "isHidden",
];
export async function prepareMenus(
  page: Page,
  actions = ["read", "create", "edit", "delete"],
  fields = sharedFields,
) {
  await installSession(page);
  const state = {
    rows: [
      { key: "work", name: "工作管理", type: "catalog", parentKey: null, icon: "lucide:folder" },
      {
        key: "laboratory",
        name: "实验入口",
        type: "menu",
        parentKey: "work",
        icon: "lucide:microscope",
      },
      {
        key: "reports",
        name: "报表入口",
        type: "menu",
        parentKey: "work",
        icon: "lucide:chart-column",
      },
      ...Array.from({ length: 22 }, (_, index) => ({
        key: `category-${index}`,
        name: `分类 ${index + 1}`,
        type: "catalog",
        parentKey: null,
        icon: "lucide:folder",
      })),
    ].map((row, sort): MenuRow => ({
      ...row,
      sort,
      resourceKey: null,
      isEnabled: true,
      isHidden: false,
      editableFields: actions.includes("edit") ? fields : [],
    })),
    bindings: [
      {
        appId: "desktop-example",
        name: "桌面实验室",
        installed: true,
        enabled: true,
        defaultMenuId: "laboratory",
        effectiveMenuId: "laboratory",
        overrideMenuId: null,
        revision: 0,
        status: "bound",
        editableFields: actions.includes("edit") ? ["menuBinding"] : [],
      },
    ] as MenuBinding[],
    version: 1,
    writes: [] as Array<{
      path: string;
      method: string;
      body: Record<string, string | number | boolean | null>;
    }>,
    queries: [] as string[],
    failure: undefined as { status: number; message: string } | undefined,
  };
  await page.route("**/api/identity/auth/desktop-catalog", (route) => {
    const entry = state.rows.find((row) => row.key === state.bindings[0]?.effectiveMenuId);
    return json(route, {
      apps: [
        {
          ...fixtureCatalog.apps[0]!,
          navigation: {
            visible: Boolean(entry?.isEnabled && !entry.isHidden),
            menuKey: entry?.key,
            name: entry?.name,
            icon: entry?.icon,
            iconBackground: entry?.iconBackground,
            sort: entry?.sort ?? 0,
            categories: [],
          },
        },
      ],
    });
  });
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [
        { resource: "desktop.package", actions: ["read"] },
        { resource: "identity.menu", actions },
      ],
    }),
  );
  await page.route("**/api/packages/desktop-packages**", (route) =>
    json(route, {
      items: [
        {
          appId: "desktop-example",
          name: "桌面实验室",
          description: "测试包",
          icon: "FlaskConical",
          packageName: "@mistyberry/example",
          version: "1.0.0",
          permissions: [],
          optionalPermissions: [],
          enabled: true,
          installed: true,
          revision: 1,
          installedAt: "2026-10-06T00:00:00Z",
          updatedAt: "2026-10-06T00:00:00Z",
          availableVersions: ["1.0.0"],
        },
      ],
      total: 1,
    }),
  );
  await page.route("**/api/packages/desktop-packages/*/versions", (route) =>
    json(route, {
      items: [
        {
          version: "1.0.0",
          sha256: "a".repeat(64),
          sizeBytes: 1024,
          installedAt: "2026-10-06T00:00:00Z",
          active: true,
        },
      ],
      total: 1,
    }),
  );
  await page.route("**/api/identity/admin/desktop-menu**", (route) => {
    const request = route.request();
    const url = new URL(request.url());
    const path = url.pathname;
    if (request.method() === "GET") {
      if (path.endsWith("/create-access") || path.endsWith("/edit-access"))
        return json(route, { editableFields: fields });
      if (path.includes("desktop-menu-bindings"))
        return json(route, { items: state.bindings, total: state.bindings.length });
      const search = url.searchParams.get("search") ?? "";
      const rows = state.rows.filter((row) => `${row.name} ${row.key}`.includes(search));
      const current = Number(url.searchParams.get("page") ?? 1);
      const size = Number(url.searchParams.get("pageSize") ?? 20);
      state.queries.push(url.search);
      return json(route, {
        items: path.endsWith("/options")
          ? state.rows
          : rows.slice((current - 1) * size, current * size),
        total: path.endsWith("/options") ? state.rows.length : rows.length,
        snapshotVersion: `snapshot-${state.version}`,
      });
    }
    const body = request.postDataJSON() as Record<string, string | number | boolean | null> | null;
    state.writes.push({ path, method: request.method(), body: body ?? {} });
    if (state.failure)
      return json(
        route,
        {
          code: state.failure.status === 409 ? "conflict" : "permission_denied",
          message: state.failure.message,
        },
        state.failure.status,
      );
    if (path.includes("desktop-menu-bindings")) {
      const binding = state.bindings[0]!;
      expect(body?.revision).toBe(binding.revision);
      if (path.endsWith("/entry")) {
        expect(body?.expectedVersion).toBe(`snapshot-${state.version}`);
        const key = "created-entry";
        state.rows.push({
          key,
          type: "menu",
          resourceKey: null,
          editableFields: fields,
          ...body,
        } as MenuRow);
        binding.overrideMenuId = key;
        binding.effectiveMenuId = key;
        binding.revision++;
        state.version++;
        return json(route, {
          key,
          revision: binding.revision,
          snapshotVersion: `snapshot-${state.version}`,
        });
      }
      binding.overrideMenuId = body?.menuKey as string | null;
      binding.effectiveMenuId = binding.overrideMenuId ?? binding.defaultMenuId;
      binding.revision++;
      return json(route, binding);
    }
    expect(body?.expectedVersion ?? url.searchParams.get("expectedVersion")).toBe(
      `snapshot-${state.version}`,
    );
    const key = path.split("/").at(-1)!;
    if (request.method() === "PUT")
      Object.assign(
        state.rows.find((row) => row.key === key)!,
        body,
      );
    else if (request.method() === "DELETE")
      state.rows = state.rows.filter((row) => row.key !== key);
    else
      state.rows.push({
        key: "created-category",
        type: "catalog",
        resourceKey: null,
        editableFields: fields,
        ...body,
      } as MenuRow);
    state.version++;
    return json(route, {
      key: request.method() === "POST" ? "created-category" : key,
      snapshotVersion: `snapshot-${state.version}`,
    });
  });
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "模块管理" }).click();
  await expect(page.getByTestId("package-manager")).toBeVisible();
  return state;
}
