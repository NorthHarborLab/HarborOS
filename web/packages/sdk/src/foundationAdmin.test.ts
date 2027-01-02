import type { DesktopFoundationAdmin } from "@desktop/contracts";
import { expect, it, vi } from "vitest";
import { dispatchFoundationAdmin } from "./foundationAdmin";
import { createFoundationAdminClient } from "./foundationAdminClient";

function service(): DesktopFoundationAdmin {
  return {
    listPermissions: vi.fn(),
    permissionMaintenanceSettings: vi.fn(),
    updatePermissionMaintenanceSettings: vi.fn(),
    permissionDisplayAccess: vi.fn(),
    updatePermissionDisplay: vi.fn(),
    resetPermissionDisplay: vi.fn(),
    endpointAccess: vi.fn(),
    updateEndpointAccess: vi.fn(),
    resetEndpointAccess: vi.fn(),
    getAuditSettings: vi.fn(),
    updateAuditSettings: vi.fn(),
    cleanupAudit: vi.fn(),
  };
}

it("dispatches audit retention settings and rejects unknown routes or invalid retention", async () => {
  const handler = service();
  const client = createFoundationAdminClient(
    async (method, params) => (await dispatchFoundationAdmin(method, params, handler)) as never,
  );
  await client.getAuditSettings();
  expect(handler.getAuditSettings).toHaveBeenCalledTimes(1);
  await client.updateAuditSettings(180);
  expect(handler.updateAuditSettings).toHaveBeenCalledWith(180);
  await client.cleanupAudit();
  expect(handler.cleanupAudit).toHaveBeenCalledTimes(1);
  await expect(
    dispatchFoundationAdmin(
      "foundationAdmin.request",
      { url: "/internal/audit/snapshot" },
      handler,
    ),
  ).rejects.toMatchObject({ status: 403 });
  await expect(
    dispatchFoundationAdmin("foundationAdmin.updateAuditSettings", { retentionDays: 0 }, handler),
  ).rejects.toMatchObject({ status: 400 });
  expect(handler.updateAuditSettings).toHaveBeenCalledTimes(1);
});

it("keeps export limits independent from retention settings and rejects malformed patches", async () => {
  const handler = service();
  const dispatch = (input: object) =>
    dispatchFoundationAdmin("foundationAdmin.updateAuditSettings", input, handler);
  for (const input of [{ exportMaxRows: 1 }, { retentionDays: 90, exportMaxRows: 10000 }]) {
    await dispatch(input);
    expect(handler.updateAuditSettings).toHaveBeenLastCalledWith(input);
  }
  for (const input of [
    {},
    { exportMaxRows: 0 },
    { exportMaxRows: 10001 },
    { exportMaxRows: 1.5 },
    { exportMaxRows: 1, partitionsEnabled: true },
  ]) {
    await expect(dispatch(input)).rejects.toMatchObject({ status: 400 });
  }
  expect(handler.updateAuditSettings).toHaveBeenCalledTimes(2);
});

it("preserves permission display overrides and string versions", async () => {
  const handler = service();
  const client = createFoundationAdminClient(
    async (method, params) => (await dispatchFoundationAdmin(method, params, handler)) as never,
  );
  const input = {
    name: "配置",
    description: "配置读取权限",
    sort: 20,
    expectedVersion: "9007199254740993",
  };
  const target = {
    kind: "action" as const,
    serviceId: "mistyberry-packages",
    parentKey: "desktop.package",
    key: "read",
  };
  await client.updatePermissionDisplay(target, input);
  expect(handler.updatePermissionDisplay).toHaveBeenCalledWith(target, input);
  await client.resetPermissionDisplay(target, "9007199254740994");
  expect(handler.resetPermissionDisplay).toHaveBeenCalledWith(target, "9007199254740994");
});

it("validates endpoint access policy writes before dispatch", async () => {
  const handler = service();
  const client = createFoundationAdminClient(
    async (method, params) => (await dispatchFoundationAdmin(method, params, handler)) as never,
  );
  const input = {
    isEnabled: true,
    permissionMode: "all" as const,
    permissions: [{ resource: "desktop.package", action: "read" }],
    expectedVersion: "v2",
  };
  await client.updateEndpointAccess("mistyberry-packages", "package-get", input);
  expect(handler.updateEndpointAccess).toHaveBeenCalledWith(
    "mistyberry-packages",
    "package-get",
    input,
  );
  await expect(
    dispatchFoundationAdmin(
      "foundationAdmin.updateEndpointAccess",
      {
        serviceId: "mistyberry-packages",
        endpointId: "package-get",
        input: { ...input, extra: 1 },
      },
      handler,
    ),
  ).rejects.toMatchObject({ status: 400 });
});

it("rejects malformed permission display targets before invoking handlers", async () => {
  const handler = service();
  await expect(
    dispatchFoundationAdmin(
      "foundationAdmin.permissionDisplayAccess",
      {
        target: {
          kind: "action",
          serviceId: "mistyberry-packages",
          key: "read",
        },
      },
      handler,
    ),
  ).rejects.toMatchObject({ status: 400 });
  await expect(
    dispatchFoundationAdmin(
      "foundationAdmin.permissionDisplayAccess",
      {
        target: {
          kind: "endpoint",
          serviceId: "mistyberry-packages",
          key: "package.list",
          parentKey: "desktop.package",
        },
      },
      handler,
    ),
  ).rejects.toMatchObject({ status: 400 });
  expect(handler.permissionDisplayAccess).not.toHaveBeenCalled();
});
