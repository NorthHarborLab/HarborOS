import type { AppManifest } from "@desktop/core";
import { beforeEach, expect, it, vi } from "vitest";
import type * as AuthApi from "../auth/api";
import { request } from "../auth/api";
import { canUseFoundationManagement, createFoundationManagementBridge } from "./bridge";

vi.mock("../auth/api", async (importOriginal) => ({
  ...(await importOriginal<typeof AuthApi>()),
  request: vi.fn(),
}));
const permissionsApp = {
  id: "permission-management",
  packageName: "@mistyberry/permission-management",
  menuId: "identity.role",
  name: "角色权限",
  description: "统一管理后台角色、功能与数据列授权、权限目录中文展示及接口准入策略",
  icon: "mistyberry:permission-management",
  version: "1.1.0",
  protocolVersion: 1,
  permissions: ["identity.role/read", "identity.permission/read"],
  optionalPermissions: [
    "identity.role/create",
    "identity.role/edit",
    "identity.role/delete",
    "identity.permission/edit",
    "desktop.package/read",
  ],
  permissionManagement: true,
  defaultSize: {
    width: 1220,
    height: 740,
  },
  minSize: {
    width: 840,
    height: 520,
  },
  permissionMode: "any",
  foundationManagement: "permissions",
  entryUrl: "http://127.0.0.1:5685/",
} satisfies AppManifest;

const auditApp = {
  id: "system-audit",
  name: "系统审计",
  description: "",
  icon: "ClipboardCheck",
  version: "1.0.0",
  entryUrl: "https://audit.example/",
  protocolVersion: 1,
  auditManagement: "person",
  permissionMode: "any",
  permissions: ["audit.event/read", "audit.system/read", "audit.settings/read"],
  optionalPermissions: ["audit.settings/edit", "audit.settings/cleanup"],
  defaultSize: { width: 1100, height: 720 },
  minSize: { width: 720, height: 480 },
} satisfies AppManifest;

beforeEach(() => vi.resetAllMocks());

it("uses display-only permission catalog endpoints with string concurrency versions", async () => {
  const onChanged = vi.fn(async () => undefined);
  const bridge = createFoundationManagementBridge({
    kind: "permissions",
    signal: new AbortController().signal,
    active: () => true,
    can: () => true,
    onChanged,
  });
  const target = {
    kind: "action" as const,
    serviceId: "mistyberry-packages",
    parentKey: "desktop.package",
    key: "read",
  };
  vi.mocked(request).mockImplementation(async (path, options, parser) => {
    if (options?.method === "PUT") {
      expect(path).toBe(
        "/api/identity/admin/permission-catalog/action/mistyberry-packages/read/display?parentKey=desktop.package",
      );
      expect(options.body).toBe(
        '{"name":"应用包","description":null,"sort":20,"expectedVersion":"9007199254740993"}',
      );
    } else if (options?.method === "DELETE") {
      expect(path).toBe(
        "/api/identity/admin/permission-catalog/action/mistyberry-packages/read/display?parentKey=desktop.package&expectedVersion=9007199254740994",
      );
    } else {
      expect(path).toBe(
        "/api/identity/admin/permission-catalog/action/mistyberry-packages/read/edit-access?parentKey=desktop.package",
      );
    }
    return parser!(
      '{"kind":"action","serviceId":"mistyberry-packages","parentKey":"desktop.package","key":"read","name":"查询","description":null,"sort":20,"lifecycle":"active","isOverridden":true,"version":"9007199254740994"}',
    );
  });
  await bridge.permissionDisplayAccess(target);
  await bridge.updatePermissionDisplay(target, {
    name: "应用包",
    description: null,
    sort: 20,
    expectedVersion: "9007199254740993",
  });
  await bridge.resetPermissionDisplay(target, "9007199254740994");
  expect(onChanged).toHaveBeenCalledTimes(2);
});

it("uses the controlled bridge for administrator endpoint access overrides", async () => {
  const onChanged = vi.fn(async () => undefined);
  const bridge = createFoundationManagementBridge({
    kind: "permissions",
    signal: new AbortController().signal,
    active: () => true,
    can: () => true,
    onChanged,
  });
  vi.mocked(request).mockImplementation(async (path, options, parser) => {
    if (options?.method === "PUT")
      expect(options.body).toBe(
        '{"isEnabled":false,"permissionMode":"any","permissions":[{"resource":"desktop.package","action":"read"}],"expectedVersion":"v2"}',
      );
    expect(path).toBe(
      options?.method === "DELETE"
        ? "/api/identity/admin/permission-catalog/endpoints/mistyberry-packages/package-get/access?expectedVersion=v3"
        : "/api/identity/admin/permission-catalog/endpoints/mistyberry-packages/package-get/access",
    );
    return parser!(
      '{"serviceId":"mistyberry-packages","endpointId":"package-get","kind":"admin","policy":"admin","allowedCallers":[],"editableFields":["isEnabled","permissionMode","permissions"],"default":{"permissionMode":"all","permissions":[{"resource":"desktop.package","action":"read"}]},"effective":{"isEnabled":true,"permissionMode":"all","permissions":[{"resource":"desktop.package","action":"read"}]},"isOverridden":false,"isValid":true,"validationError":null,"version":"v3"}',
    );
  });
  await bridge.endpointAccess("mistyberry-packages", "package-get");
  await bridge.updateEndpointAccess("mistyberry-packages", "package-get", {
    isEnabled: false,
    permissionMode: "any",
    permissions: [{ resource: "desktop.package", action: "read" }],
    expectedVersion: "v2",
  });
  await bridge.resetEndpointAccess("mistyberry-packages", "package-get", "v3");
  expect(onChanged).toHaveBeenCalledTimes(2);
});

it("requires matching installed capability and app access for permissions and audit settings", () => {
  expect(
    canUseFoundationManagement(
      permissionsApp,
      permissionsApp,
      ["identity.role/read", "identity.permission/edit"],
      "permissions",
      "identity.permission/edit",
    ),
  ).toBe(true);
  expect(
    canUseFoundationManagement(
      permissionsApp,
      permissionsApp,
      ["identity.permission/read", "identity.permission/edit"],
      "permissions",
      "identity.permission/edit",
    ),
  ).toBe(true);
  expect(
    canUseFoundationManagement(
      permissionsApp,
      { ...permissionsApp, foundationManagement: undefined },
      ["identity.permission/read", "identity.permission/edit"],
      "permissions",
      "identity.permission/edit",
    ),
  ).toBe(false);
  expect(
    canUseFoundationManagement(
      auditApp,
      auditApp,
      ["audit.settings/read", "audit.settings/edit"],
      "audit-settings",
      "audit.settings/edit",
    ),
  ).toBe(true);
  expect(
    canUseFoundationManagement(
      auditApp,
      auditApp,
      ["audit.event/read", "audit.settings/cleanup"],
      "audit-settings",
      "audit.settings/cleanup",
    ),
  ).toBe(true);
});

it("denies methods belonging to another foundation kind", async () => {
  const bridge = createFoundationManagementBridge({
    kind: "audit-settings",
    signal: new AbortController().signal,
    active: () => true,
    can: () => true,
    onChanged: vi.fn(async () => undefined),
  });
  await expect(bridge.listPermissions()).rejects.toMatchObject({ status: 403 });
  expect(request).not.toHaveBeenCalled();
});

it("uses edit-access when audit settings are editable but not readable", async () => {
  vi.mocked(request).mockImplementation(async (path, _options, parser) => {
    expect(path).toBe("/api/audit/settings/edit-access");
    return parser!('{"editableFields":["retentionDays"],"canCleanup":false}');
  });
  const bridge = createFoundationManagementBridge({
    kind: "audit-settings",
    signal: new AbortController().signal,
    active: () => true,
    can: (permission) => permission === "audit.settings/edit",
    onChanged: vi.fn(async () => undefined),
  });
  await expect(bridge.getAuditSettings()).resolves.toMatchObject({
    editableFields: ["retentionDays"],
  });
});
