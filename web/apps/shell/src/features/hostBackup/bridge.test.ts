import { reply } from "../hostServices/nativeTest";
import type { DesktopHostBackupMethod } from "@desktop/contracts";
import { afterEach, beforeEach, it, expect, vi } from "vitest";
import { createHostBackupClient, dispatchHostBackup } from "@desktop/sdk";
import { canUseHostBackup, createHostBackupBridge } from "./bridge";
import { request, requestBlob } from "../auth/api";

vi.mock("../auth/api", () => ({ request: vi.fn(), requestBlob: vi.fn() }));

const read = "host.backup/read",
  manage = "host.backup/manage";
const granted = new Set<string>();
const controller = new AbortController();
const bridge = createHostBackupBridge({
  signal: controller.signal,
  active: () => true,
  can: (permission) => granted.has(permission),
});
const client = createHostBackupClient(
  async <T>(method: DesktopHostBackupMethod, params: object) =>
    (await dispatchHostBackup(method, params, bridge)) as T,
);

beforeEach(() => {
  granted.add(read);
  granted.add(manage);
  vi.resetAllMocks();
});

afterEach(() => {
  vi.unstubAllGlobals();
});

it("rechecks installed capability, entry permission and session before returning data", async () => {
  const app = {
    id: "host-backup",
    name: "app",
    description: "",
    icon: "Box",
    protocolVersion: 1 as const,
    version: "2.0.0",
    entryUrl: "https://apps.test",
    permissions: [read],
    hostBackup: true,
    defaultSize: { width: 900, height: 500 },
    minSize: { width: 400, height: 300 },
  };
  expect(canUseHostBackup(app, app, [read], read)).toBe(true);
  expect(canUseHostBackup(app, { ...app, hostBackup: false }, [read], read)).toBe(false);
  expect(canUseHostBackup(app, app, [], read)).toBe(false);
  await expect(dispatchHostBackup("hostBackup.list", {})).rejects.toMatchObject({
    code: "FORBIDDEN",
  });
  vi.mocked(request).mockResolvedValueOnce({});
  const pending = client.list();
  granted.delete(read);
  await expect(pending).rejects.toMatchObject({ code: "FORBIDDEN" });
  await expect(client.list()).rejects.toMatchObject({ code: "FORBIDDEN" });
  expect(request).toHaveBeenCalledTimes(2);
});

it("rejects malformed records", async () => {
  reply("backups", {});
  await expect(client.list()).rejects.toThrow();
});
const record = {
  id: "123",
  name: "test",
  includeDatabases: true,
  includeWorkspace: true,
  fileName: "test.hbk",
  sizeBytes: 5,
  sha256Hex: "hash",
  customPassphrase: true,
  createdAtMs: 1000,
  createdBy: "admin",
};
it("lists and creates backups with native passphrases", async () => {
  reply("backups", { items: [record], backupRootPath: "/srv/backups" });
  vi.mocked(request).mockResolvedValueOnce({
    available: true,
    devicePath: "/dev/tpmrm0",
    manufacturer: "INTC",
    firmwareVersion: "1.2",
  });
  expect(await client.list()).toMatchObject({
    totalSizeBytes: 5,
    backupRootPath: "/srv/backups",
    tpmAvailable: true,
    items: [{ sha256: "hash", encryptionMode: "password" }],
  });
  reply("backups", record, "POST", {
    name: "test",
    includeDatabases: true,
    includeWorkspace: true,
    passphrase: "passphrase",
    encryptionMode: "password",
  });
  await bridge.create({ name: "test", password: "passphrase", encryptionMode: "password" });
});
it("verifies entries, downloads authenticated bytes and handles empty DELETE responses", async () => {
  reply(
    "backups/123/verify",
    { id: "123", valid: true, sha256Hex: "hash", entries: ["a", "b"], detail: "ok" },
    "POST",
    { passphrase: "passphrase" },
  );
  expect(await bridge.verify("123", { password: "passphrase" })).toMatchObject({
    valid: true,
    actualSha256: "hash",
    entryCount: 2,
  });
  vi.mocked(requestBlob).mockResolvedValueOnce(new Blob(["12345"]));
  const t = await bridge.createDownloadTicket("123");
  expect(t.sizeBytes).toBe(5);
  expect(t.downloadUrl).toMatch(/^blob:/);
  expect(requestBlob).toHaveBeenCalledWith(
    "/api/system/backups/123/download",
    expect.objectContaining({ method: "GET" }),
    "application/octet-stream",
  );
  reply("backups/123", undefined, "DELETE");
  expect(await bridge.delete("123")).toEqual({ id: "123", deleted: true });
});
it("checks permissions before deletion", async () => {
  granted.delete(manage);
  await expect(bridge.delete("123")).rejects.toMatchObject({ code: "FORBIDDEN" });
  expect(request).not.toHaveBeenCalled();
});
