import { DESKTOP_CHANNEL, type DesktopOpenParams, type DesktopRequest } from "@desktop/contracts";
import { afterEach, describe, expect, it, vi } from "vitest";
import { createDesktopClient } from "./client";
import { createDesktopHost } from "./host";
import { encodeAppIntent, openAppIntent, parseAppIntent } from "./intents";

const bootstrap = {
  hostOrigin: "https://desktop.example",
  instanceId: "instance-intent",
  sessionId: "session-intent",
  generation: 1,
};

afterEach(() => vi.unstubAllGlobals());

describe("cross-app intent SDK helpers and window bridge", () => {
  it("dispatches openAppIntent through client.window.open and delivers window-opened to client.onWindowOpened", async () => {
    const bus = Object.assign(new EventTarget(), { setTimeout });
    vi.stubGlobal("window", bus);

    const openedCalls: Array<{ appId: string; params?: DesktopOpenParams }> = [];

    const moduleWindow = {
      postMessage(data: unknown, targetOrigin: string) {
        if (targetOrigin !== "https://module.example") return;
        const event = new Event("message");
        Object.assign(event, {
          data,
          origin: bootstrap.hostOrigin,
          source: hostWindow,
        });
        bus.dispatchEvent(event);
      },
    } as unknown as Window;

    const hostWindow = {
      postMessage(data: unknown, targetOrigin: string) {
        if (targetOrigin !== bootstrap.hostOrigin) return;
        const event = new Event("message");
        Object.assign(event, {
          data,
          origin: "https://module.example",
          source: moduleWindow,
        });
        bus.dispatchEvent(event);
      },
    } as unknown as Window;

    const hostRef = createDesktopHost({
      targetWindow: moduleWindow,
      targetOrigin: "https://module.example",
      context: {
        accountId: "188000000000000001",
        environmentId: "dev",
        appId: "code-studio",
        instanceId: bootstrap.instanceId,
        sessionId: bootstrap.sessionId,
        generation: bootstrap.generation,
      },
      storage: {
        get: vi.fn(),
        set: vi.fn(),
        remove: vi.fn(),
        list: vi.fn(),
        batch: vi.fn(),
        clear: vi.fn(),
        status: vi.fn(),
      },
      permissions: { can: () => true },
      window: {
        setTitle: vi.fn(),
        setDirty: vi.fn(),
        focus: vi.fn(),
        close: vi.fn(),
        open(appId, params) {
          openedCalls.push({ appId, params });
        },
      },
    });

    const client = createDesktopClient({
      bootstrap,
      hostOrigin: bootstrap.hostOrigin,
      hostWindow,
    });

    const receivedViaTopLevel: DesktopOpenParams[] = [];
    const receivedViaWindow: DesktopOpenParams[] = [];
    const unsubTop = client.onWindowOpened((params) => receivedViaTopLevel.push(params));
    const unsubWin = client.window.subscribeOpened((params) => receivedViaWindow.push(params));

    await openAppIntent(client, "code-studio", {
      intent: "open-workspace",
      rootPath: "/srv/mistyberry",
      filePath: "src/index.ts",
      line: 18,
      column: 4,
    });

    expect(openedCalls).toEqual([
      {
        appId: "code-studio",
        params: {
          intent: "open-workspace",
          rootPath: "/srv/mistyberry",
          filePath: "src/index.ts",
          line: 18,
          column: 4,
        },
      },
    ]);

    const focusPortParams = encodeAppIntent({ intent: "focus-port", port: 5173, pid: 2210 });
    hostRef.emitWindowOpened(focusPortParams);

    expect(receivedViaTopLevel).toEqual([focusPortParams]);
    expect(receivedViaWindow).toEqual([focusPortParams]);
    expect(parseAppIntent(receivedViaTopLevel[0])).toEqual({
      intent: "focus-port",
      port: 5173,
      pid: 2210,
    });

    unsubTop();
    unsubWin();
    hostRef.emitWindowOpened(encodeAppIntent({ intent: "reveal-path", path: "/var/log" }));
    expect(receivedViaTopLevel).toHaveLength(1);
    expect(receivedViaWindow).toHaveLength(1);

    client.destroy();
    hostRef.destroy();
  });

  it("supports client.window.open directly with encoded intent params", async () => {
    const bus = Object.assign(new EventTarget(), { setTimeout });
    vi.stubGlobal("window", bus);
    const requests: DesktopRequest[] = [];
    const hostWindow = {
      postMessage(data: DesktopRequest) {
        requests.push(data);
        const event = new Event("message");
        Object.assign(event, {
          data: {
            channel: DESKTOP_CHANNEL,
            kind: "response",
            instanceId: bootstrap.instanceId,
            sessionId: bootstrap.sessionId,
            generation: bootstrap.generation,
            requestId: data.requestId,
            ok: true,
          },
          origin: bootstrap.hostOrigin,
          source: hostWindow,
        });
        bus.dispatchEvent(event);
      },
    } as unknown as Window;

    const client = createDesktopClient({
      bootstrap,
      hostOrigin: bootstrap.hostOrigin,
      hostWindow,
    });

    await client.window.open(
      "host-firewall",
      encodeAppIntent({ intent: "prefill-firewall-port", port: 8082, protocol: "tcp" }),
    );

    expect(requests[0]).toMatchObject({
      method: "window.open",
      params: {
        appId: "host-firewall",
        params: {
          intent: "prefill-firewall-port",
          port: 8082,
          protocol: "tcp",
        },
      },
    });
    client.destroy();
  });
});
