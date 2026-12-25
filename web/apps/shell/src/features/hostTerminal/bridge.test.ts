import { reply } from "../hostServices/nativeTest";
import type { AppManifest } from "@desktop/core";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type * as AuthApi from "../auth/api";
import { canUseHostTerminal, createHostTerminalBridge } from "./bridge";
import { resolveHostWebSocketUrl } from "./json";

vi.mock("../auth/api", async (importOriginal) => ({
  ...(await importOriginal<typeof AuthApi>()),
  request: vi.fn(),
}));

const read = "host.terminal/read";
const connect = "host.terminal/connect";
const manageRemote = "host.remote/manage";

const app: AppManifest = {
  id: "host-terminal",
  name: "终端与远程主机",
  description: "本机终端与远程 SSH 主机管理",
  icon: "Terminal",
  version: "1.0.0",
  entryUrl: "http://10.99.0.5:8081/packages/host-terminal/1.0.0/index.html",
  protocolVersion: 1,
  permissions: [read],
  optionalPermissions: [connect, manageRemote],
  hostTerminal: true,
  defaultSize: { width: 1200, height: 760 },
  minSize: { width: 840, height: 540 },
};

beforeEach(() => vi.resetAllMocks());

describe("hostTerminal shell bridge and WebSocket URL resolution", () => {
  it("resolves wsPath to ws:// or wss:// against Shell origin and blocks cross-origin or traversal paths", () => {
    expect(
      resolveHostWebSocketUrl(
        "/api/system/terminal/ws?ticket=v1_ticket_abc",
        "http://10.99.0.5:8080",
      ),
    ).toBe("ws://10.99.0.5:8080/api/system/terminal/ws?ticket=v1_ticket_abc");

    expect(
      resolveHostWebSocketUrl(
        "/api/system/terminal/ws?ticket=v1_ticket_tls",
        "https://workbench.harbor.internal:8443",
      ),
    ).toBe("wss://workbench.harbor.internal:8443/api/system/terminal/ws?ticket=v1_ticket_tls");

    for (const malicious of [
      "https://evil.example/api/system/terminal/ws?ticket=1",
      "//evil.example/api/system/terminal/ws?ticket=1",
      "/api/identity/auth/me",
      "/api/host/../identity/token",
      "/api/system/terminal/ws?ticket=bad ticket",
    ]) {
      expect(() => resolveHostWebSocketUrl(malicious, "http://10.99.0.5:8080")).toThrow();
    }
  });

  it("enforces hostTerminal capability and distinct read, connect, and remote manage permissions", async () => {
    expect(canUseHostTerminal(app, app, [read], read)).toBe(true);
    expect(canUseHostTerminal(app, app, [read], connect)).toBe(false);
    expect(canUseHostTerminal(app, app, [read, connect], connect)).toBe(true);
    expect(canUseHostTerminal(app, app, [read, manageRemote], manageRemote)).toBe(true);

    const signal = new AbortController().signal;
    const granted = new Set<string>([read]);
    const bridge = createHostTerminalBridge({
      signal,
      origin: () => "http://10.99.0.5:8080",
      active: () => true,
      can: (p) => granted.has(p),
    });

    await expect(
      bridge.createRemoteHost({
        name: "Node-2",
        host: "10.99.0.22",
        username: "ubuntu",
        authType: "private-key",
        secretReference: "vault:kv:key1",
      }),
    ).rejects.toMatchObject({ code: "FORBIDDEN", status: 403 });

    await expect(
      bridge.createTerminalTicket({ targetKind: "local", cols: 120, rows: 32 }),
    ).rejects.toMatchObject({ code: "FORBIDDEN", status: 403 });

    granted.add(manageRemote);
    granted.add(connect);
    const body = {
      name: "Node",
      host: "node.test",
      username: "dev",
      port: 22,
      authKind: "key",
      secretKeyRef: "key",
      defaultDirectory: "~",
    };
    const profile = { ...body, id: "123456789123456789", updatedAtMs: 1000 };
    const input = {
      name: "Node",
      host: "node.test",
      username: "dev",
      authType: "private-key" as const,
      secretReference: "key",
    };
    reply("terminal/profiles", { items: [profile] });
    expect((await bridge.remoteHosts()).items[0]).toMatchObject({
      id: profile.id,
      authType: "private-key",
      secretReference: "key",
    });
    reply("terminal/profiles", profile, "POST", body);
    await bridge.createRemoteHost(input);
    reply("terminal/profiles/" + profile.id, profile, "PUT", body);
    await bridge.updateRemoteHost(profile.id, input);
    reply(
      "terminal/ticket",
      { ticket: "a+b", wsPath: "/api/system/terminal/ws?ticket=a%2Bb", targetLabel: "Node" },
      "POST",
      { profileId: profile.id, cols: 120, rows: 32 },
    );
    expect(
      await bridge.createTerminalTicket({
        targetKind: "remote",
        remoteHostId: profile.id,
        cols: 120,
        rows: 32,
      }),
    ).toMatchObject({
      title: "Node",
      wsUrl: "ws://10.99.0.5:8080/api/system/terminal/ws?ticket=a%2Bb",
    });
    reply("terminal/profiles/" + profile.id, undefined, "DELETE");
    expect(await bridge.deleteRemoteHost(profile.id)).toEqual({ deleted: true });
  });
  it("rejects foreign WebSocket tickets", async () => {
    const bridge = createHostTerminalBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: () => true,
      origin: () => "https://nas",
    });
    reply(
      "terminal/ticket",
      { ticket: "a", wsPath: "https://evil.test/ws?ticket=a", targetLabel: "local" },
      "POST",
      { profileId: null, cols: 100, rows: 28 },
    );
    await expect(bridge.createTerminalTicket({ targetKind: "local" })).rejects.toThrow();
  });
});
