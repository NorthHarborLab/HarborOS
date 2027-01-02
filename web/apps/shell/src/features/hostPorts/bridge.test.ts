import { reply } from "../hostServices/nativeTest";
import { parseCatalog, type AppManifest } from "@desktop/core";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type * as AuthApi from "../auth/api";
import { canUseHostPorts, createHostPortsBridge } from "./bridge";
import { parsePortPreviewTicket } from "./json";

vi.mock("../auth/api", async (importOriginal) => ({
  ...(await importOriginal<typeof AuthApi>()),
  request: vi.fn(),
}));

const read = "host.ports/read";
const preview = "host.ports/preview";
const manage = "host.ports/manage";

const app: AppManifest = {
  id: "host-ports",
  name: "端口与本地预览",
  description: "监听端口雷达与跨源本地 Web 预览中心",
  icon: "GlobeLock",
  version: "1.0.0",
  entryUrl: "http://10.99.0.5:8081/packages/host-ports/1.0.0/index.html",
  protocolVersion: 1,
  permissions: [read],
  optionalPermissions: [preview, manage],
  hostPorts: true,
  defaultSize: { width: 1280, height: 800 },
  minSize: { width: 920, height: 580 },
};

beforeEach(() => vi.resetAllMocks());

describe("hostPorts shell bridge and preview URL validation", () => {
  it("checks the hostPorts capability and app grant", async () => {
    expect(canUseHostPorts(app, app, [read], read)).toBe(true);
    expect(canUseHostPorts(app, app, [read], preview)).toBe(true);
    expect(canUseHostPorts(app, app, [read, preview], preview)).toBe(true);
    expect(canUseHostPorts(app, app, [read, manage], manage)).toBe(true);
    expect(canUseHostPorts(app, { ...app, hostPorts: false }, [read, preview, manage], read)).toBe(
      false,
    );

    expect(
      parseCatalog(
        { apps: [app] },
        {
          environment: "dev",
          catalogUrl: "http://10.99.0.5:8080/api/identity/auth/desktop-catalog",
          allowedAppOrigins: ["http://10.99.0.5:8081"],
        },
        "http://10.99.0.5:8080",
      )[0]?.hostPorts,
    ).toBe(true);

    const signal = new AbortController().signal;
    const granted = new Set<string>([read]);
    const bridge = createHostPortsBridge({
      signal,
      active: () => true,
      can: (p) => granted.has(p),
    });

    await expect(bridge.createPreviewTicket(5173, { path: "/" })).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
    await expect(bridge.terminateProcess(4321, { force: false })).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });

    granted.add(preview);
    granted.add(manage);
    const previewOrigin = "http://nas.lan:83",
      bootstrapUrl = previewOrigin + "/_mistyberry/preview/bootstrap?ticket=abc&redirect=%2Fdev";
    reply("host/network", {
      devPreviewOrigin: previewOrigin,
      listeningPorts: [
        {
          protocol: "tcp6",
          localAddress: "::1",
          port: 5173,
          state: "LISTEN",
          pid: 4321,
          processName: "node",
          cwd: "/srv/dev",
          isLoopback: true,
        },
      ],
    });
    expect(await bridge.list({ protocol: "tcp" })).toMatchObject({
      previewOrigin,
      summary: { loopbackCount: 1 },
      items: [{ ipFamily: "ipv6", canPreviewPort: true, workingDirectory: "/srv/dev" }],
    });
    reply(
      "host/network/preview-ticket",
      { port: 5173, ticket: "abc", bootstrapUrl, previewOrigin, expiresInSeconds: 60 },
      "POST",
      { port: 5173, redirectPath: "/dev" },
    );
    expect(await bridge.createPreviewTicket(5173, { path: "/dev" })).toMatchObject({
      bootstrapUrl,
      previewOrigin,
      targetPath: "/dev",
    });
    reply("host/processes/4321/signal", { ok: true }, "POST", { signal: "SIGTERM" });
    expect((await bridge.terminateProcess(4321)).terminated).toBe(true);
  });
  it("rejects a bootstrap URL outside the ticket origin", async () => {
    const bridge = createHostPortsBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: () => true,
    });
    reply(
      "host/network/preview-ticket",
      {
        port: 5173,
        ticket: "abc",
        bootstrapUrl: "https://other.test/",
        previewOrigin: "https://nas:83",
        expiresInSeconds: 60,
      },
      "POST",
      { port: 5173, redirectPath: "/" },
    );
    await expect(bridge.createPreviewTicket(5173)).rejects.toThrow();
  });
  it("rejects untrusted non-http preview bootstrap URLs", () => {
    expect(() =>
      parsePortPreviewTicket({
        port: 5173,
        ticket: "bad",
        bootstrapUrl: "javascript:alert(1)",
        previewOrigin: "http://10.99.0.5:8082",
        targetPath: "/",
        expiresAt: "2026-12-20T01:00:00Z",
      }),
    ).toThrow();
  });
});
