import { expect, it } from "vitest";
import type { DesktopUsers } from "@desktop/contracts";
import { check, http, manifest, options, reply } from "../identityAdministration/kernelTest";
import { canUseUserManagement, createUserManagementBridge } from "./bridge";

const base = {
  displayName: "Ada",
  linuxUid: 1000,
  isAdmin: false,
  allowSudo: true,
  grantedAppIds: ["tool"],
};
const row = {
  ...base,
  username: "ada",
  id: "9007199254740993",
  status: "active",
  totpEnabled: true,
  preferredLocale: "en-US",
  timeZoneId: "UTC",
};
const assignableApps = [{ id: "tool", name: "Tool", icon: "app", category: "system" }];
const directory = {
  users: [row, { ...row, id: "2", username: "bob", displayName: "Bob", status: "disabled" }],
  assignableApps,
};
const page = { page: 1, pageSize: 10 };
const reason = { reason: "test", verificationNote: "note" };
it("uses only app-level access for user operations", () => {
  const app = manifest({ userManagement: true });
  expect(canUseUserManagement(app, app, ["read"], "identity.person/edit")).toBe(true);
  expect(canUseUserManagement(app, manifest({}), ["read"], "identity.person/edit")).toBe(false);
  expect(canUseUserManagement(app, app, [], "identity.person/read")).toBe(false);
});
it("filters users, preserves string IDs and maps assignable applications to role options", async () => {
  reply(directory, directory, directory);
  const bridge = createUserManagementBridge(options());
  expect(await bridge.list({ ...page, search: "ADA" })).toMatchObject({
    total: 1,
    items: [
      {
        id: row.id,
        roleIds: [expect.stringMatching(/^\d+$/)],
        grantedAppIds: ["tool"],
        isActive: true,
      },
    ],
    assignableApps,
  });
  expect(await bridge.get("2")).toMatchObject({ isActive: false, isArchived: true });
  expect(await bridge.roles(page)).toMatchObject({
    items: [{ id: expect.stringMatching(/^\d+$/), name: "Tool", code: "tool" }],
  });
  for (let i = 0; i < 3; i++) check(i, "GET", "/api/system/users");
});
it("creates users and resets passwords through the original DesktopUsers contract", async () => {
  reply(row, undefined);
  const bridge: DesktopUsers = createUserManagementBridge(options());
  const created = await bridge.create({
    username: "ada",
    displayName: "Ada",
    roleIds: ["tool"],
    allowSudo: true,
  });
  expect(created.id).toBe(row.id);
  expect(created.temporaryPassword.length).toBeGreaterThanOrEqual(8);
  check(0, "POST", "/api/system/users", {
    ...base,
    linuxUid: null,
    homeDirectory: null,
    loginShell: null,
    username: "ada",
    password: created.temporaryPassword,
  });
  const reset = await bridge.resetPassword(row.id, reason);
  expect(reset.temporaryPassword).not.toBe(created.temporaryPassword);
  check(1, "POST", "/api/system/users/" + row.id + "/reset-password", {
    newPassword: reset.temporaryPassword,
  });
});
it("accepts explicit native credentials and grants", async () => {
  reply(row, undefined);
  const bridge = createUserManagementBridge(options());
  await bridge.create({ ...base, username: "ada", password: "password" });
  check(0, "POST", "/api/system/users", {
    ...base,
    homeDirectory: null,
    loginShell: null,
    username: "ada",
    password: "password",
  });
  await bridge.resetPassword(row.id, { newPassword: "changed" });
  check(1, "POST", "/api/system/users/" + row.id + "/reset-password", { newPassword: "changed" });
});
it("preserves UID and grants on patch, clears grants explicitly and disables on archive", async () => {
  const bridge = createUserManagementBridge(options());
  reply(directory, row, directory, row);
  await bridge.update(row.id, { roleIds: [], allowSudo: false });
  check(1, "PUT", "/api/system/users/" + row.id, {
    ...base,
    homeDirectory: null,
    loginShell: null,
    grantedAppIds: [],
    allowSudo: false,
    status: "active",
  });
  await bridge.archive(row.id, reason);
  check(3, "PUT", "/api/system/users/" + row.id, {
    ...base,
    homeDirectory: null,
    loginShell: null,
    status: "disabled",
  });
});
it("never attributes the caller's sessions to another user", async () => {
  const bridge = createUserManagementBridge(options());
  reply(
    row,
    row,
    [{ id: "4", isCurrent: true, clientIp: "::1", createdAtMs: 0, expiresAtMs: 100 }],
    undefined,
  );
  expect(await bridge.sessions({ ...page, accountId: "2" })).toEqual({ items: [], total: 0 });
  expect(http).toHaveBeenCalledOnce();
  expect(await bridge.sessions({ ...page, accountId: row.id })).toMatchObject({
    items: [{ id: "4", accountId: row.id, sourceIp: "::1" }],
  });
  expect(await bridge.revokeSession("4")).toEqual({ id: "4" });
  check(2, "GET", "/api/auth/sessions");
  check(3, "DELETE", "/api/auth/sessions/4");
});
it("round-trips numeric desktop role IDs as native app grants", async () => {
  const bridge = createUserManagementBridge(options());
  reply(directory, directory, directory, row);
  const { items } = await bridge.roles(page);
  const roleId = items[0]!.id;
  expect(roleId).toMatch(/^\d{1,20}$/);
  expect((await bridge.get(row.id)).roleIds).toEqual([roleId]);
  await bridge.update(row.id, { roleIds: [roleId] });
  check(3, "PUT", "/api/system/users/" + row.id, {
    ...base,
    homeDirectory: null,
    loginShell: null,
    status: "active",
  });
});

it("syncs host Linux users via kernel endpoint", async () => {
  const bridge = createUserManagementBridge(options());
  reply({ syncedCount: 2, createdCount: 1, updatedCount: 1 });
  expect(await bridge.syncLinuxUsers()).toEqual({
    syncedCount: 2,
    createdCount: 1,
    updatedCount: 1,
  });
  check(0, "POST", "/api/system/users/sync-linux");
});
