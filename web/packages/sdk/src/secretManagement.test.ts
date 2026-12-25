import type { DesktopSecretManagement } from "@desktop/contracts";
import { expect, it, vi } from "vitest";
import { dispatchSecretManagement } from "./secretManagement";

function service(): DesktopSecretManagement {
  return {
    startSsh: vi.fn(),
    checkSsh: vi.fn(),
    issueSsh: vi.fn(),
    certificates: vi.fn(),
    revokeSsh: vi.fn(),
    renameFolder: vi.fn(),
    deleteFolder: vi.fn(),
    exportRecovery: vi.fn(),
    restoreRecovery: vi.fn(),
    detectUsbKey: vi.fn(),
    initAndBindUsbKey: vi.fn(),
    unlockUsbKey: vi.fn(),
    lockUsbKey: vi.fn(),
    unbindUsbKey: vi.fn(),
    upgradeProtection: vi.fn(),
    getSshSettings: vi.fn(),
    updateSshSettings: vi.fn(),
    access: vi.fn(),
    list: vi.fn(),
    reveal: vi.fn(),
    create: vi.fn(),
    update: vi.fn(),
    remove: vi.fn(),
  };
}

it("only dispatches fixed secret methods with bounded logical paths and pagination", async () => {
  const capability = service();
  await dispatchSecretManagement(
    "secretManagement.list",
    { query: { prefix: "notification", offset: 50, limit: 50 } },
    capability,
  );
  expect(capability.list).toHaveBeenCalledWith({ prefix: "notification", offset: 50, limit: 50 });
  for (const query of [
    { prefix: "/absolute", offset: 0, limit: 50 },
    { prefix: "a/../b", offset: 0, limit: 50 },
    { offset: -1, limit: 50 },
    { offset: 0, limit: 101 },
    { offset: 0, limit: 50, url: "/admin" },
  ])
    await expect(
      dispatchSecretManagement("secretManagement.list", { query }, capability),
    ).rejects.toThrow();
  expect(capability.list).toHaveBeenCalledTimes(1);
});

it("preserves JSON types and rejects non-JSON or unknown mutation fields", async () => {
  const capability = service();
  const data = { text: "x", count: 2, enabled: true, empty: null, nested: { values: [1, false] } };
  await dispatchSecretManagement(
    "secretManagement.update",
    { path: "notification", version: 3, data, mfaCode: "123456" },
    capability,
  );
  expect(capability.update).toHaveBeenCalledWith(
    "notification",
    3,
    data,
    "123456",
    undefined,
    undefined,
  );
  for (const input of [
    { path: "notification", version: 3, data, token: "secret" },
    { path: "notification", version: 0, data },
    { path: "notification", version: 3, data: { invalid: Number.NaN } },
    { path: "notification", version: 3, data, mfaCode: "abc" },
  ])
    await expect(
      dispatchSecretManagement("secretManagement.update", input, capability),
    ).rejects.toThrow();
  expect(capability.update).toHaveBeenCalledTimes(1);
});

it("fails closed without the dedicated capability", async () => {
  await expect(
    dispatchSecretManagement("secretManagement.reveal", { path: "notification" }),
  ).rejects.toMatchObject({ status: 403 });
});
