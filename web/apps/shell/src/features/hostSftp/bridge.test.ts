import { reply } from "../hostServices/nativeTest";
import { parseCatalog, type AppManifest } from "@desktop/core";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type * as AuthApi from "../auth/api";
import { request, requestBlob } from "../auth/api";
import { canUseHostSftp, createHostSftpBridge } from "./bridge";
import { resolveSftpDownloadUrl } from "./json";

vi.mock("../auth/api", async (importOriginal) => ({
  ...(await importOriginal<typeof AuthApi>()),
  request: vi.fn(),
  requestBlob: vi.fn(),
}));

const read = "host.sftp/read";
const write = "host.sftp/write";
const transfer = "host.sftp/transfer";

const app: AppManifest = {
  id: "remote-files",
  name: "远程文件",
  description: "基于 SSH.NET 的本机与远程主机双栏 SFTP 文件管理与断点续传",
  icon: "FolderSync",
  version: "1.0.0",
  entryUrl: "http://10.99.0.5:8081/packages/remote-files/1.0.0/index.html",
  protocolVersion: 1,
  permissions: [read],
  optionalPermissions: [write, transfer],
  hostSftp: true,
  defaultSize: { width: 1320, height: 820 },
  minSize: { width: 920, height: 580 },
};

beforeEach(() => vi.resetAllMocks());

describe("hostSftp shell bridge and download ticket URL validation", () => {
  it("resolves SFTP download ticket paths against the desktop origin and rejects external URLs", () => {
    expect(
      resolveSftpDownloadUrl("/api/host/sftp/download/tok_sftp_1", "http://10.99.0.5:8080"),
    ).toBe("http://10.99.0.5:8080/api/host/sftp/download/tok_sftp_1");
    expect(() =>
      resolveSftpDownloadUrl(
        "https://evil.example/api/host/sftp/download/tok",
        "http://10.99.0.5:8080",
      ),
    ).toThrow(/无效/);
    expect(() =>
      resolveSftpDownloadUrl("/api/host/sftp/download/../secret", "http://10.99.0.5:8080"),
    ).toThrow(/无效/);
  });

  it("checks the hostSftp capability and app grant", async () => {
    expect(canUseHostSftp(app, app, [read], read)).toBe(true);
    expect(canUseHostSftp(app, app, [read], write)).toBe(true);
    expect(canUseHostSftp(app, app, [read, transfer], transfer)).toBe(true);
    expect(canUseHostSftp(app, { ...app, hostSftp: false }, [read, write, transfer], read)).toBe(
      false,
    );

    const terminalApp: AppManifest = {
      ...app,
      id: "host-terminal",
      name: "MistyBerry Terminal",
      entryUrl: "http://10.99.0.5:8081/packages/host-terminal/1.2.0/index.html",
      permissions: ["host.terminal/read"],
      optionalPermissions: ["host.terminal/connect", read, write, transfer],
      hostTerminal: true,
      hostSftp: true,
    };
    expect(canUseHostSftp(terminalApp, terminalApp, ["host.terminal/read", read], read)).toBe(true);
    expect(canUseHostSftp(terminalApp, terminalApp, ["host.terminal/read"], read)).toBe(true);

    const parsedCatalog = parseCatalog(
      { apps: [app] },
      {
        environment: "dev",
        catalogUrl: "http://10.99.0.5:8080/api/identity/auth/desktop-catalog",
        allowedAppOrigins: ["http://10.99.0.5:8081"],
      },
      "http://10.99.0.5:8080",
    );
    expect(parsedCatalog[0]?.hostSftp).toBe(true);

    const hostId = "188000000000000101";

    const granted = new Set<string>([read]);
    const bridge = createHostSftpBridge({
      signal: new AbortController().signal,
      origin: () => "http://10.99.0.5:8080",
      active: () => true,
      can: (p) => granted.has(p),
    });

    await expect(bridge.createDirectory(hostId, "/srv/releases")).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
    await expect(
      bridge.startTransfer({
        hostId,
        direction: "upload",
        localPath: "/home/hope/a.tgz",
        remotePath: "/srv/a.tgz",
      }),
    ).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });

    reply("terminal/profiles", {
      items: [
        {
          id: hostId,
          name: "node",
          host: "node.test",
          port: 22,
          username: "root",
          authKind: "key",
          defaultDirectory: "~",
        },
      ],
    });
    vi.mocked(request).mockResolvedValueOnce({ username: "dev", homeDirectory: "/home/dev" });
    const [local, remote] = (await bridge.hosts()).items;
    expect(local?.defaultCwd).toBe("/home/dev");
    expect(remote?.id).toBe(hostId);
    granted.add(write);
    granted.add(transfer);
    await expect(bridge.createDirectory(hostId, "/shared")).rejects.toMatchObject({
      code: "UNSUPPORTED",
    });
    expect(request).toHaveBeenCalledTimes(2);
    const id = local!.id;
    const item = {
      name: "x",
      relativePath: "a/x",
      isDirectory: false,
      modifiedAtMs: 12,
      sizeBytes: 2,
      extension: "",
    };
    reply("files/list?path=a", { currentPath: "a", items: [item] });
    expect((await bridge.listEntries(id, "/a")).items[0]?.fullPath).toBe("/a/x");
    reply("files/text?path=a%2Fx", { ...item, content: "hi" });
    expect((await bridge.readText(id, "/a/x")).etag).toBe("12");
    reply("files/text", item, "PUT", { relativePath: "a/x", content: "hi" });
    await bridge.writeText(id, { path: "/a/x", content: "hi" });
    reply("files/mkdir", { relativePath: "b" }, "POST", { relativePath: "b" });
    await bridge.createDirectory(id, "/b");
    reply("files/rename", { relativePath: "a/y" }, "POST", { sourcePath: "a/x", targetName: "y" });
    await bridge.rename(id, { fromPath: "/a/x", toPath: "/a/y" });
    reply("files?path=a%2Fy", undefined, "DELETE");
    await bridge.remove(id, { path: "/a/y", recursive: true });
  });
  it("copies local binary transfers through authenticated download and Base64 upload", async () => {
    const bridge = createHostSftpBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: () => true,
    });
    vi.mocked(requestBlob).mockResolvedValueOnce(new Blob(["hi"]));
    reply("files/upload", { sizeBytes: 2 }, "POST", {
      directoryPath: "b",
      fileName: "x",
      contentBase64: "aGk=",
    });
    const job = await bridge.startTransfer({
      hostId: "local",
      direction: "upload",
      localPath: "/a/x",
      remotePath: "/b/x",
      overwrite: true,
    });
    expect(requestBlob).toHaveBeenCalledWith(
      "/api/system/files/download?path=a%2Fx",
      expect.objectContaining({ method: "GET" }),
      "application/octet-stream",
    );
    expect(job.status).toBe("completed");
  });
});
