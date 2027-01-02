import type * as DesktopSdkModule from "@mistyberry/desktop-sdk";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { createBackupClient } from "./backupBackendClient";
import { setBackupLocale } from "./backupMessages";

const { request, createStreamTicket } = vi.hoisted(() => ({
  request: vi.fn(),
  createStreamTicket: vi.fn(),
}));

vi.mock("@mistyberry/desktop-sdk", async (importOriginal) => {
  const actual = await importOriginal<typeof DesktopSdkModule>();
  return {
    ...actual,
    createDesktopClient: () => ({
      appBackend: { request, createStreamTicket },
      permissions: { can: () => Promise.resolve(false) },
    }),
  };
});

const record = {
  id: "x/y",
  encryptionMode: "host-key",
  fileName: "backup.hbk",
  sizeBytes: 1234,
};

function respond(value: unknown, status = 200) {
  request.mockResolvedValueOnce({ status, bodyText: JSON.stringify(value) });
}

describe("backup UDS bridge", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    setBackupLocale("zh-CN");
  });

  it("maps the SDK default to host encryption and issues a direct ciphertext ticket", async () => {
    const { hostBackup, permissions } = createBackupClient();
    expect(await permissions.can("host.backup", "manage")).toBe(true);
    respond(record);
    const item = await hostBackup.create({ encryptionMode: "none" });
    expect(request).toHaveBeenCalledWith({
      headers: { "Accept-Language": "zh-CN" },
      method: "POST",
      path: "/backups",
      body: { encryptionMode: "host-key" },
    });
    createStreamTicket.mockResolvedValueOnce({
      ticket: "token",
      directUrl: "/stream",
      expiresAtMs: 1000,
    });
    expect(await hostBackup.createDownloadTicket(item.id)).toEqual({
      ticket: "token",
      downloadUrl: "/stream",
      fileName: record.fileName,
      sizeBytes: 1234,
      decrypted: false,
      expiresAt: "1970-01-01T00:00:01.000Z",
    });
    expect(createStreamTicket).toHaveBeenCalledWith({ path: "/backups/x%2Fy/download" });
    expect(request).toHaveBeenCalledTimes(1);
  });

  it("passes the password only in the verification body, forwards locale header, and preserves errors", async () => {
    setBackupLocale("en-US");
    const { hostBackup } = createBackupClient();
    respond({ code: "not_found", message: "Missing archive" }, 404);
    await expect(hostBackup.verify("x/y", { password: "example" })).rejects.toMatchObject({
      code: "not_found",
      status: 404,
      message: "Missing archive",
    });
    expect(request).toHaveBeenCalledWith({
      headers: { "Accept-Language": "en-US" },
      method: "POST",
      path: "/backups/x%2Fy/verify",
      body: { password: "example" },
    });
  });

  it("uses the package routes for plans, browsing and target discovery", async () => {
    const { hostBackup } = createBackupClient();
    respond([record]);
    respond(record);
    respond(record);
    respond(record);
    respond({ deleted: true });
    respond({ entries: [] });
    respond({ secretOptions: [] });
    const [plan] = await hostBackup.listPlans();
    expect(plan?.encryptionMode).toBe("none");
    await hostBackup.createPlan({ name: "daily" });
    await hostBackup.updatePlan("x/y", { name: "weekly" });
    await hostBackup.runPlan("x/y");
    await hostBackup.deletePlan("x/y");
    await hostBackup.browseFs("/srv/a b");
    await hostBackup.listTargets();
    expect(request.mock.calls.map(([input]) => [input.method, input.path])).toEqual([
      ["GET", "/plans"],
      ["POST", "/plans"],
      ["PUT", "/plans/x%2Fy"],
      ["POST", "/plans/x%2Fy/run"],
      ["DELETE", "/plans/x%2Fy"],
      ["GET", "/browse"],
      ["GET", "/targets"],
    ]);
    expect(request.mock.calls[5]?.[0].query).toEqual({ path: "/srv/a b" });
  });
});
