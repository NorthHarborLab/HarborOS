import { describe, expect, it, vi } from "vitest";
import type { DesktopUsers } from "@desktop/contracts";
import { createUsersClient } from "./usersClient";
import { dispatchUsers } from "./users";
const id = "257324193587204101";
function service() {
  return {
    sessions: vi.fn(),
    devices: vi.fn(),
    revokeSession: vi.fn(),
    revokeDevice: vi.fn(),
    list: vi.fn(),
    get: vi.fn(),
    createAccess: vi.fn(),
    editAccess: vi.fn(),
    create: vi.fn(),
    update: vi.fn(),
    archive: vi.fn(),
    resetPassword: vi.fn(),
    resetMfa: vi.fn(),
    unlock: vi.fn(),
    roles: vi.fn(),
    syncLinuxUsers: vi.fn(),
  } satisfies DesktopUsers;
}
describe("user management iframe protocol", () => {
  it("accepts nullable contact details and rejects forged login records and invalid dates", async () => {
    const users = service();
    await dispatchUsers(
      "users.update",
      { id, input: { phoneNumber: null, birthday: "2000-02-29" } },
      users,
    );
    expect(users.update).toHaveBeenCalledWith(id, { phoneNumber: null, birthday: "2000-02-29" });
    for (const input of [
      { lastLoginAt: "2026-10-18T00:00:00Z" },
      { lastLoginIp: "192.0.2.99" },
      { birthday: "2026-02-30" },
      { birthday: "2000-02-29T00:00:00Z" },
    ])
      await expect(dispatchUsers("users.update", { id, input }, users)).rejects.toMatchObject({
        status: 400,
      });
  });
  it("rejects host identity, route overrides, privilege injection and invalid IDs before calling HTTP", async () => {
    const users = service();
    for (const [method, params] of [
      ["users.list", { page: 1, pageSize: 20, accountId: id }],
      ["users.list", { page: 1, pageSize: 20, endpoint: "/admin" }],
      ["users.get", { id: "../access" }],
      ["users.update", { id, input: { username: "changed" } }],
      ["users.update", { id, input: { isHighestAdministrator: true } }],
      ["users.create", { input: { username: "new", password: "injected" } }],
      ["users.createAccess", { accountId: id }],
      ["users.update", { id, input: { roleIds: ["../admin"] } }],
      ["users.list", { page: 1, pageSize: 1000 }],
      ["users.list", { page: 0, pageSize: 20 }],
      ["users.resetMfa", { id, input: { reason: "", verificationNote: "" } }],
      ["users.sessions", { page: 1, pageSize: 20 }],
      ["users.devices", { accountId: "../user", page: 1, pageSize: 20 }],
      ["users.sessions", { accountId: id, page: 0, pageSize: 20 }],
      ["users.devices", { accountId: id, page: 1, pageSize: 101 }],
      ["users.sessions", { accountId: id, page: 1, pageSize: 20, kind: "devices" }],
      ["users.revokeSession", { id: "../session" }],
      ["users.revokeDevice", { id, accountId: id }],
      ["users.destroy", {}],
    ] as const) {
      await expect(dispatchUsers(method, params, users)).rejects.toMatchObject({
        code: "INVALID_ARGUMENT",
      });
    }
    for (const method of Object.values(users)) expect(method).not.toHaveBeenCalled();
  });
  it("preserves partial updates without inventing hidden field defaults", async () => {
    const users = service();
    await dispatchUsers("users.update", { id, input: { email: null } }, users);
    expect(users.update).toHaveBeenCalledExactlyOnceWith(id, { email: null });
    await dispatchUsers("users.create", { input: { username: "new", displayName: "New" } }, users);
    expect(users.create).toHaveBeenCalledExactlyOnceWith({ username: "new", displayName: "New" });
    await dispatchUsers(
      "users.create",
      {
        input: {
          username: "ops",
          isSuperAdmin: false,
          allowSudo: true,
          loginShell: "/bin/bash",
          homeDirectory: "/home/ops",
        },
      },
      users,
    );
    expect(users.create).toHaveBeenLastCalledWith({
      username: "ops",
      isSuperAdmin: false,
      allowSudo: true,
      loginShell: "/bin/bash",
      homeDirectory: "/home/ops",
    });
    await dispatchUsers("users.syncLinuxUsers", {}, users);
    expect(users.syncLinuxUsers).toHaveBeenCalledOnce();
    await dispatchUsers("users.createAccess", {}, users);
    expect(users.createAccess).toHaveBeenCalledExactlyOnceWith();
  });
  it("passes paginated lookup parameters, archive filter and action evidence through typed methods", async () => {
    const users = service();
    await dispatchUsers(
      "users.list",
      { page: 3, pageSize: 20, archived: true, search: "陈" },
      users,
    );
    expect(users.list).toHaveBeenCalledWith({
      page: 3,
      pageSize: 20,
      archived: true,
      search: "陈",
    });
    await dispatchUsers("users.roles", { page: 2, pageSize: 100 }, users);
    expect(users.roles).toHaveBeenCalledWith({ page: 2, pageSize: 100 });
    const input = { reason: "工单申请", verificationNote: "已核验身份" };
    await dispatchUsers("users.resetMfa", { id, input }, users);
    expect(users.resetMfa).toHaveBeenCalledWith(id, input);
  });
  it("fails closed without a host capability and does not accept a generic request", async () => {
    await expect(dispatchUsers("users.list", { page: 1, pageSize: 20 })).rejects.toMatchObject({
      status: 403,
    });
    await expect(
      dispatchUsers("users.request", { url: "/api/identity/admin/access" }, service()),
    ).rejects.toMatchObject({ status: 400 });
  });
});

it("routes account-scoped queries and record revocations through the typed client", async () => {
  const users = service();
  const client = createUsersClient(
    async <T>(method: Parameters<typeof dispatchUsers>[0], params: object) =>
      (await dispatchUsers(method, params, users)) as T,
  );
  const query = { accountId: id, page: 2, pageSize: 50 };
  await client.sessions(query);
  await client.devices(query);
  await client.revokeSession(id);
  await client.revokeDevice(id);
  expect(users.sessions).toHaveBeenCalledExactlyOnceWith(query);
  expect(users.devices).toHaveBeenCalledExactlyOnceWith(query);
  expect(users.revokeSession).toHaveBeenCalledExactlyOnceWith(id);
  expect(users.revokeDevice).toHaveBeenCalledExactlyOnceWith(id);
});
