import type { DesktopIdentityAdministration } from "@desktop/contracts";
import { expect, it, vi } from "vitest";
import { dispatchIdentityAdministration } from "./identityAdministration";
import { createIdentityAdministrationClient } from "./identityAdministrationClient";

function service(): DesktopIdentityAdministration {
  return {
    security: vi.fn(),
    securityEditAccess: vi.fn(),
    updateSecurity: vi.fn(),
  };
}

it("rejects arbitrary routes, identifiers, pagination and security fields at the host boundary", async () => {
  const capability = service();
  for (const [method, params] of [
    ["identityAdministration.request", { path: "/api/identity/admin/sessions" }],
    ["identityAdministration.list", { page: 0, pageSize: 20 }],
    ["identityAdministration.list", { page: 1, pageSize: 101 }],
    ["identityAdministration.list", { page: 1, pageSize: 20, kind: "devices" }],
    ["identityAdministration.list", { page: 1, pageSize: 20, accountId: "../account" }],
    ["identityAdministration.revoke", { id: "../devices" }],
    ["identityAdministration.updateSecurity", { patch: {} }],
    ["identityAdministration.updateSecurity", { patch: { version: 1 } }],
    ["identityAdministration.updateSecurity", { patch: { passwordMinLength: 0 } }],
    [
      "identityAdministration.updateSecurity",
      { patch: { passwordMinLength: 100, passwordMaxLength: 99 } },
    ],
  ] as const)
    await expect(
      dispatchIdentityAdministration(method as never, params, capability),
    ).rejects.toMatchObject({ status: 400 });
  for (const method of Object.values(capability)) expect(method).not.toHaveBeenCalled();
});

it("preserves fixed security and merge-patch calls through the typed client", async () => {
  const capability = service();
  const client = createIdentityAdministrationClient(
    async (method, params) =>
      (await dispatchIdentityAdministration(method, params, capability)) as never,
  );
  await client.security();
  expect(capability.security).toHaveBeenCalledOnce();
  await client.securityEditAccess();
  expect(capability.securityEditAccess).toHaveBeenCalledOnce();
  await client.updateSecurity({ sessionDurationHours: 12, trustedDeviceDays: undefined });
  expect(capability.updateSecurity).toHaveBeenCalledExactlyOnceWith({ sessionDurationHours: 12 });
});

it("fails closed when the host did not bind identity administration", async () => {
  await expect(
    dispatchIdentityAdministration("identityAdministration.security", {}, undefined),
  ).rejects.toMatchObject({ code: "FORBIDDEN", status: 403 });
});
