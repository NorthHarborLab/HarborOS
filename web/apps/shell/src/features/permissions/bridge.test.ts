import { beforeEach, describe, expect, it, vi } from "vitest";
import type { AppManifest } from "@desktop/core";
import { request } from "../auth/api";
import { canUsePermissionManagement, createPermissionManagementBridge } from "./bridge";
vi.mock("../auth/api", () => ({ request: vi.fn() }));
const read = "identity.role/read",
  edit = "identity.role/edit";
const app: AppManifest = {
  id: "permission-management",
  packageName: "@harbor/permission-management",
  menuId: "identity.role",
  name: "角色权限",
  description: "统一管理后台角色、功能与数据列授权、权限目录中文展示及接口准入策略",
  icon: "harbor:permission-management",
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
};
const id = "a1234567-1111-4111-8111-123456789abc";
beforeEach(() => vi.resetAllMocks());
describe("permission management host authorization", () => {
  it("requires installed and running capability, read access and declared operation", () => {
    expect(canUsePermissionManagement(app, app, [read, edit], edit)).toBe(true);
    expect(canUsePermissionManagement(app, undefined, [read, edit], edit)).toBe(false);
    expect(
      canUsePermissionManagement(app, { ...app, permissionManagement: false }, [read, edit], edit),
    ).toBe(false);
    expect(
      canUsePermissionManagement({ ...app, permissionManagement: false }, app, [read, edit], edit),
    ).toBe(false);
    expect(canUsePermissionManagement(app, app, ["identity.permission/read", edit], edit)).toBe(
      false,
    );
    expect(canUsePermissionManagement(app, app, [edit], edit)).toBe(false);
    expect(
      canUsePermissionManagement(app, { ...app, optionalPermissions: [] }, [read, edit], edit),
    ).toBe(false);
    expect(
      canUsePermissionManagement({ ...app, optionalPermissions: [] }, app, [read, edit], edit),
    ).toBe(false);
    expect(canUsePermissionManagement(app, app, [read], edit)).toBe(false);
  });
  it("uses separate lookup permissions and correct server pagination contracts", async () => {
    const can = vi.fn(() => true),
      onChanged = vi.fn(async () => {});
    const signal = new AbortController().signal;
    const roles = createPermissionManagementBridge({ signal, active: () => true, can, onChanged });
    vi.mocked(request).mockResolvedValue({ items: [], total: 0 });
    await roles.modules({ page: 3, pageSize: 20, search: "用户" });
    expect(request).toHaveBeenLastCalledWith(
      "/api/packages/desktop-packages?offset=40&limit=20&query=%E7%94%A8%E6%88%B7",
      { method: "GET", signal },
    );
    expect(can).toHaveBeenLastCalledWith("desktop.package/read");
    await roles.catalog();
    expect(can).toHaveBeenLastCalledWith("identity.permission/read");
    expect(onChanged).not.toHaveBeenCalled();
    can.mockReturnValue(false);
    await expect(roles.modules({ page: 1, pageSize: 20 })).rejects.toMatchObject({ status: 403 });
    expect(request).toHaveBeenCalledTimes(2);
  });
  it("refreshes access after mutations and adapts delete's HTTP 204", async () => {
    const onChanged = vi.fn(async () => {}),
      signal = new AbortController().signal;
    const roles = createPermissionManagementBridge({
      signal,
      active: () => true,
      can: () => true,
      onChanged,
    });
    vi.mocked(request).mockResolvedValue(undefined);
    await expect(roles.remove(id)).resolves.toEqual({ id });
    expect(request).toHaveBeenCalledExactlyOnceWith(`/api/identity/admin/roles/${id}`, {
      method: "DELETE",
      signal,
    });
    expect(onChanged).toHaveBeenCalledOnce();
  });
  it("discards late responses after close, access revocation or host disposal", async () => {
    for (const mode of ["closed", "revoked", "aborted"]) {
      let active = true,
        can = true;
      const controller = new AbortController();
      const roles = createPermissionManagementBridge({
        signal: controller.signal,
        active: () => active,
        can: () => can,
        onChanged: async () => {},
      });
      let finish: (value: object) => void = () => {};
      vi.mocked(request).mockImplementation(
        () =>
          new Promise((resolve) => {
            finish = resolve;
          }),
      );
      const pending = roles.list({ page: 1, pageSize: 20 });
      if (mode === "closed") active = false;
      if (mode === "revoked") can = false;
      if (mode === "aborted") controller.abort();
      finish({ items: [{ id }], total: 1 });
      await expect(pending).rejects.toMatchObject({ status: 403 });
    }
  });
  it("serializes writes, preserves server 403/409, and rechecks permission after refresh", async () => {
    let can = true;
    const onChanged = vi.fn(async () => {
      can = false;
    });
    const roles = createPermissionManagementBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: () => can,
      onChanged,
    });
    let finish: (value: object) => void = () => {};
    vi.mocked(request).mockImplementation(
      () =>
        new Promise((resolve) => {
          finish = resolve;
        }),
    );
    const pending = roles.update(id, { name: "新名称" });
    await expect(roles.remove(id)).rejects.toMatchObject({ status: 409, code: "BUSY" });
    finish({ id });
    await expect(pending).rejects.toMatchObject({ status: 403 });
    can = true;
    for (const status of [403, 409]) {
      const error = Object.assign(new Error("服务端拒绝"), { status, code: "authority_denied" });
      vi.mocked(request).mockRejectedValue(error);
      await expect(roles.update(id, { name: "新名称" })).rejects.toBe(error);
    }
    expect(onChanged).toHaveBeenCalledOnce();
  });
});
