import type { DesktopHostSftp } from "@desktop/contracts";
import { describe, expect, it, vi } from "vitest";
import { createHostSftpClient, dispatchHostSftp } from "./hostSftp";

function service(): DesktopHostSftp {
  return {
    hosts: vi.fn(),
    listEntries: vi.fn(),
    createDirectory: vi.fn(),
    rename: vi.fn(),
    remove: vi.fn(),
    setPermissions: vi.fn(),
    readText: vi.fn(),
    writeText: vi.fn(),
    createDownloadTicket: vi.fn(),
    listTransfers: vi.fn(),
    startTransfer: vi.fn(),
    cancelTransfer: vi.fn(),
  };
}

describe("hostSftp iframe protocol", () => {
  it("forwards all 12 SFTP directory, text, download ticket and transfer operations", async () => {
    const capability = service();
    const client = createHostSftpClient(
      async (method, params) => (await dispatchHostSftp(method, params, capability)) as never,
    );
    const hostId = "188000000000000101";

    await client.hosts();
    expect(capability.hosts).toHaveBeenCalledOnce();

    await client.listEntries(hostId);
    expect(capability.listEntries).toHaveBeenCalledWith(hostId);
    await client.listEntries(hostId, "/var/log");
    expect(capability.listEntries).toHaveBeenLastCalledWith(hostId, "/var/log");

    await client.createDirectory(hostId, "/srv/releases");
    await client.rename(hostId, { fromPath: "/srv/a", toPath: "/srv/b", overwrite: true });
    await client.remove(hostId, { path: "/srv/b", recursive: true });
    await client.setPermissions(hostId, { path: "/srv/releases", permissionsOctal: "0755" });
    await client.readText(hostId, "/etc/hostname");
    await client.writeText(hostId, {
      path: "/srv/releases/note.txt",
      content: "hello\n",
      expectedEtag: "sha256_abc",
    });
    await client.createDownloadTicket(hostId, "/srv/releases/app.tar.gz");
    await client.listTransfers();
    await client.startTransfer({
      hostId,
      direction: "upload",
      localPath: "/home/hope/app.tar.gz",
      remotePath: "/srv/releases/app.tar.gz",
      overwrite: true,
      resume: true,
    });
    await client.cancelTransfer("188000000000000999");
    expect(capability.cancelTransfer).toHaveBeenCalledWith("188000000000000999");
  });

  it("rejects root deletion, relative paths and invalid octal modes before reaching the bridge", async () => {
    const capability = service();
    const hostId = "188000000000000101";
    for (const [method, params] of [
      ["hostSftp.remove", { hostId, input: { path: "/" } }],
      ["hostSftp.listEntries", { hostId, path: "relative/dir" }],
      ["hostSftp.setPermissions", { hostId, input: { path: "/tmp/a", permissionsOctal: "999" } }],
      [
        "hostSftp.startTransfer",
        {
          input: {
            hostId,
            direction: "sync",
            localPath: "/home/hope/a",
            remotePath: "/tmp/a",
          },
        },
      ],
    ] as const) {
      await expect(dispatchHostSftp(method as never, params, capability)).rejects.toMatchObject({
        code: "INVALID_ARGUMENT",
        status: 400,
      });
    }
  });

  it("fails closed when hostSftp capability is not bound", async () => {
    await expect(dispatchHostSftp("hostSftp.hosts", {}, undefined)).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
  });
});
