import { reply } from "../hostServices/nativeTest";
import type { AppManifest } from "@desktop/core";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type * as AuthApi from "../auth/api";
import { request } from "../auth/api";
import { canUseHostPackages, createHostPackagesBridge } from "./bridge";

vi.mock("../auth/api", async (importOriginal) => ({
  ...(await importOriginal<typeof AuthApi>()),
  request: vi.fn(),
}));

const read = "host.package/read";
const manage = "host.package/manage";

const app: AppManifest = {
  id: "host-packages",
  name: "软件包管理",
  description: "管理宿主机 Linux 软件包",
  icon: "Package",
  version: "1.0.0",
  entryUrl: "https://host-packages.example/",
  protocolVersion: 1,
  permissions: [read],
  optionalPermissions: [manage],
  hostPackages: true,
  defaultSize: { width: 1180, height: 740 },
  minSize: { width: 820, height: 520 },
};

beforeEach(() => vi.resetAllMocks());

describe("hostPackages shell bridge", () => {
  it("enforces hostPackages capability and read/manage permissions", () => {
    expect(canUseHostPackages(app, app, [read, manage], manage)).toBe(true);
    expect(canUseHostPackages(app, app, [read], read)).toBe(true);
    expect(canUseHostPackages(app, app, [read], manage)).toBe(false);
    expect(canUseHostPackages(app, { ...app, hostPackages: false }, [read, manage], read)).toBe(
      false,
    );
  });

  const granted = new Set([read, manage]);
  const bridge = createHostPackagesBridge({
    signal: new AbortController().signal,
    active: () => true,
    can: (p) => granted.has(p),
  });
  it("reads filtered APT packages and candidate versions", async () => {
    const items = [
      {
        name: "libc",
        version: "1",
        candidateVersion: "2",
        architecture: "amd64",
        summary: "library",
        upgradable: true,
        status: "installed",
      },
    ];
    reply("host/apt/packages?filter=installed&search=lib&limit=500", { items });
    expect((await bridge.installed({ search: "lib" })).total).toBe(1);
    reply("host/apt/packages?filter=upgradable&limit=500", { items });
    expect((await bridge.upgradable()).items[0]).toMatchObject({
      currentVersion: "1",
      candidateVersion: "2",
    });
  });
  it("requires the separate source grant", async () => {
    await expect(bridge.sources()).rejects.toMatchObject({ code: "FORBIDDEN" });
    granted.add("host.package.source/read");
    reply("host/apt/sources", {
      items: [{ filePath: "sources.list", entry: "deb https://p stable main" }],
    });
    expect((await bridge.sources())[0]).toMatchObject({
      file: "sources.list",
      uri: "https://p",
      editable: false,
    });
  });
  it("maps synchronous actions and journal entries without broadening a named upgrade", async () => {
    reply("host/apt/action", { ok: true, exitCode: 0, output: "done" }, "POST", {
      action: "install",
      packageName: "curl",
    });
    const job = await bridge.startJob({ action: "upgrade", packages: ["curl"] });
    expect(job.status).toBe("succeeded");
    expect((await bridge.getJob(job.jobId, 1)).logs).toEqual([]);
    reply("host/apt/history", {
      items: [
        {
          id: "42",
          action: "install",
          packageName: "curl",
          createdAtMs: 200,
          durationMs: 50,
          status: "failed",
          exitCode: 1,
          outputText: "error",
        },
      ],
    });
    expect((await bridge.getJob("42")).status).toBe("failed");
  });
  it("checks management access before APT changes", async () => {
    const readOnly = createHostPackagesBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => p === read,
    });
    await expect(readOnly.startJob({ action: "update" })).rejects.toMatchObject({
      code: "FORBIDDEN",
    });
    expect(request).not.toHaveBeenCalled();
  });
});
