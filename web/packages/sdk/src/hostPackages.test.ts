import type { DesktopHostPackages } from "@desktop/contracts";
import { describe, expect, it, vi } from "vitest";
import { dispatchHostPackages } from "./hostPackages";
import { createHostPackagesClient } from "./hostPackagesClient";

function service(): DesktopHostPackages {
  return {
    sources: vi.fn(),
    changeSource: vi.fn(),
    overview: vi.fn(),
    installed: vi.fn(),
    upgradable: vi.fn(),
    search: vi.fn(),
    detail: vi.fn(),
    startJob: vi.fn(),
    getJob: vi.fn(),
  };
}

describe("hostPackages iframe protocol", () => {
  it("forwards typed package overview, query, search, detail and job operations", async () => {
    const capability = service();
    const client = createHostPackagesClient(
      async (method, params) => (await dispatchHostPackages(method, params, capability)) as never,
    );

    await client.sources();
    expect(capability.sources).toHaveBeenCalledOnce();
    const change = {
      action: "edit",
      id: "a".repeat(64),
      revision: "b".repeat(64),
      uri: "https://deb.debian.org/debian",
      suites: "stable",
      components: "main",
    } as const;
    await client.changeSource(change);
    expect(capability.changeSource).toHaveBeenCalledWith(change);
    await client.overview();
    expect(capability.overview).toHaveBeenCalledOnce();

    await client.installed();
    expect(capability.installed).toHaveBeenLastCalledWith();

    await client.installed({
      search: "openssl",
      sortBy: "size",
      sortOrder: "desc",
      page: 2,
      pageSize: 50,
    });
    expect(capability.installed).toHaveBeenLastCalledWith({
      search: "openssl",
      sortBy: "size",
      sortOrder: "desc",
      page: 2,
      pageSize: 50,
    });

    await client.upgradable("curl");
    expect(capability.upgradable).toHaveBeenCalledExactlyOnceWith("curl");

    await client.search("redis", 25);
    expect(capability.search).toHaveBeenCalledExactlyOnceWith("redis", 25);

    await client.detail("libssl3t64");
    expect(capability.detail).toHaveBeenCalledExactlyOnceWith("libssl3t64");

    await client.startJob({ action: "install", packages: ["htop", "jq"] });
    expect(capability.startJob).toHaveBeenLastCalledWith({
      action: "install",
      packages: ["htop", "jq"],
    });

    await client.startJob({ action: "update" });
    expect(capability.startJob).toHaveBeenLastCalledWith({ action: "update" });

    await client.getJob("job-101", 12);
    expect(capability.getJob).toHaveBeenCalledExactlyOnceWith("job-101", 12);
  });

  it("rejects shell injection package names, invalid actions and unexpected fields", async () => {
    const capability = service();
    for (const [method, params] of [
      ["hostPackages.sources", { path: "/etc" }],
      [
        "hostPackages.changeSource",
        { input: { action: "delete", id: "../bad", revision: "a".repeat(64) } },
      ],
      [
        "hostPackages.changeSource",
        { input: { action: "enable", id: "a".repeat(64), revision: "a".repeat(64), path: "/etc" } },
      ],
      ["hostPackages.detail", { name: "../etc/passwd" }],
      ["hostPackages.detail", { name: "nginx;rm -rf /" }],
      ["hostPackages.detail", { name: "-y" }],
      ["hostPackages.installed", { query: { sortBy: "arbitrary" } }],
      ["hostPackages.installed", { query: { page: 0 } }],
      ["hostPackages.search", { query: "   " }],
      ["hostPackages.search", { query: "nginx", limit: 500 }],
      ["hostPackages.startJob", { input: { action: "install" } }],
      ["hostPackages.startJob", { input: { action: "install", packages: ["bad pkg"] } }],
      ["hostPackages.startJob", { input: { action: "update", packages: ["htop"] } }],
      ["hostPackages.startJob", { input: { action: "purge", packages: ["htop"] } }],
      ["hostPackages.getJob", { jobId: "../escape" }],
      ["hostPackages.getJob", { jobId: "job-1", afterSeq: -1 }],
    ] as const) {
      await expect(dispatchHostPackages(method as never, params, capability)).rejects.toMatchObject(
        {
          code: "INVALID_ARGUMENT",
          status: 400,
        },
      );
    }
    for (const fn of Object.values(capability)) expect(fn).not.toHaveBeenCalled();
  });

  it("fails closed when hostPackages capability is not bound", async () => {
    await expect(
      dispatchHostPackages("hostPackages.overview", {}, undefined),
    ).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
  });
});
