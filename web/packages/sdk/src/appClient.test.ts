import type {
  DesktopAppBackendResponse,
  DesktopAppBackendWireRequest,
  DesktopContext,
  StorageService,
} from "@desktop/contracts";
import { afterEach, describe, expect, it, vi } from "vitest";
import { MistyBerryBackendError, isMistyBerryBackendError } from "./appBackend";
import { createAppClient } from "./appClient";
import { createDesktopClient } from "./client";
import { createDesktopHost, type DesktopHostOptions } from "./host";

const hostOrigin = "https://desktop.example";
const appOrigin = "https://app.example";
const baseContext: DesktopContext = {
  accountId: "account",
  environmentId: "environment",
  appId: "notes-pro",
  instanceId: "instance-1",
  sessionId: "session-1",
  generation: 1,
};

function setupBridge(appBackend: DesktopHostOptions["appBackend"]) {
  const bus = Object.assign(new EventTarget(), { setTimeout });
  vi.stubGlobal("window", bus);
  function deliver(source: Window, origin: string, data: unknown) {
    bus.dispatchEvent(
      Object.assign(new Event("message"), { source, origin, data: structuredClone(data) }),
    );
  }
  const hostWindow = {
    postMessage: (data: unknown) => deliver(targetWindow, appOrigin, data),
  } as Window;
  const targetWindow = {
    postMessage: (data: unknown) => deliver(hostWindow, hostOrigin, data),
  } as Window;
  const host = createDesktopHost({
    appBackend,
    targetWindow,
    targetOrigin: appOrigin,
    context: { ...baseContext },
    storage: {} as StorageService,
    permissions: { can: () => false },
    window: { setTitle() {}, setDirty() {}, focus() {}, close() {}, open() {} },
  });
  const appClient = createAppClient({ bootstrap: { ...baseContext, hostOrigin }, hostWindow });
  const fullClient = createDesktopClient({ bootstrap: { ...baseContext, hostOrigin }, hostWindow });
  return { appClient, fullClient, host };
}

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("createAppClient & enhanced appBackend", () => {
  it("exposes public app capabilities on createAppClient while hiding 20+ system-private admin APIs", () => {
    const { appClient, fullClient, host } = setupBridge({
      request: async () => ({ status: 200, headers: {}, bodyText: "{}" }),
    });

    expect(typeof appClient.ready).toBe("function");
    expect(typeof appClient.appBackend.getJson).toBe("function");
    expect(typeof appClient.storage.get).toBe("function");
    expect(typeof appClient.dialogs.openFile).toBe("function");
    expect(typeof appClient.clipboard.writeText).toBe("function");
    expect(typeof appClient.tip.success).toBe("function");
    expect(typeof appClient.message.question).toBe("function");

    const systemPrivateKeys = [
      "foundationAdmin",
      "aiAdmin",
      "selfService",
      "systemStatus",
      "sudo",
      "hostServices",
      "hostPackages",
      "hostFirewall",
      "hostLadder",
      "hostTerminal",
      "hostDocker",
      "hostMonitor",
      "hostPorts",
      "hostGateway",
      "hostLogs",
      "hostBackup",
      "hostDisks",
      "devWorkbench",
      "devEditor",
      "devDatabase",
      "devApiClient",
      "hostSftp",
      "audit",
      "configuration",
      "identityAdministration",
      "notificationsAdmin",
      "storageAdmin",
      "secretManagement",
      "scheduledTasks",
      "users",
      "roles",
      "desktop",
      "companion",
    ];

    for (const key of systemPrivateKeys) {
      expect(key in appClient, `${key} should be hidden on createAppClient`).toBe(false);
      expect(key in fullClient, `${key} must remain on createDesktopClient`).toBe(true);
    }

    appClient.destroy();
    fullClient.destroy();
    host.destroy();
  });

  it("supports typed getJson/postJson/putJson/deleteJson and structured MistyBerryBackendError", async () => {
    const received: DesktopAppBackendWireRequest[] = [];
    const { appClient, host } = setupBridge({
      async request(input): Promise<DesktopAppBackendResponse> {
        received.push(input);
        if (input.path === "/not-found") {
          return {
            status: 404,
            headers: { "content-type": "application/json" },
            bodyText: JSON.stringify({ code: "NOTE_NOT_FOUND", message: "笔记不存在" }),
          };
        }
        if (input.method === "DELETE") {
          return { status: 204, headers: {}, bodyText: "" };
        }
        return {
          status: 200,
          headers: { "content-type": "application/json" },
          bodyText: JSON.stringify({ method: input.method, body: input.body }),
        };
      },
    });

    await expect(appClient.appBackend.getJson("/items", { query: { page: 1 } })).resolves.toEqual({
      method: "GET",
      body: undefined,
    });
    await expect(appClient.appBackend.postJson("/items", { title: "Hello" })).resolves.toEqual({
      method: "POST",
      body: { title: "Hello" },
    });
    await expect(appClient.appBackend.putJson("/items/1", { title: "Updated" })).resolves.toEqual({
      method: "PUT",
      body: { title: "Updated" },
    });
    await expect(appClient.appBackend.deleteJson("/items/1")).resolves.toBeUndefined();

    let caught: unknown;
    try {
      await appClient.appBackend.getJson("/not-found");
    } catch (err) {
      caught = err;
    }
    expect(isMistyBerryBackendError(caught)).toBe(true);
    expect(caught).toBeInstanceOf(MistyBerryBackendError);
    expect((caught as MistyBerryBackendError).status).toBe(404);
    expect((caught as MistyBerryBackendError).code).toBe("NOTE_NOT_FOUND");
    expect((caught as MistyBerryBackendError).message).toBe("笔记不存在");
    expect(received).toHaveLength(5);

    appClient.destroy();
    host.destroy();
  });

  it("supports Uint8Array binary request bodies, requestBytes, timeoutMs and AbortSignal", async () => {
    let lastRequest: DesktopAppBackendWireRequest | undefined;
    const { appClient, host } = setupBridge({
      async request(input): Promise<DesktopAppBackendResponse> {
        lastRequest = input;
        if (input.path === "/slow") {
          await new Promise((resolve) => setTimeout(resolve, 200));
        }
        const incoming = input.body instanceof Uint8Array ? input.body : new Uint8Array([1, 2, 3]);
        const echoed = new Uint8Array(incoming.map((b) => b + 1));
        return {
          status: 200,
          headers: { "content-type": "application/octet-stream" },
          bodyText: "",
          bodyBytes: echoed,
        };
      },
    });

    const payload = new Uint8Array([10, 20, 30]);
    const bytes = await appClient.appBackend.requestBytes("/binary", {
      method: "POST",
      body: payload,
      timeoutMs: 5000,
    });
    expect(Array.from(bytes)).toEqual([11, 21, 31]);
    expect(lastRequest?.timeoutMs).toBe(5000);
    expect(lastRequest?.responseType).toBe("bytes");

    const preAborted = new AbortController();
    preAborted.abort(new Error("Cancelled before send"));
    await expect(
      appClient.appBackend.getJson("/items", { signal: preAborted.signal }),
    ).rejects.toThrow("Cancelled before send");

    const inFlight = new AbortController();
    const pending = appClient.appBackend.getJson("/slow", { signal: inFlight.signal });
    setTimeout(() => inFlight.abort(new Error("Aborted mid-flight")), 10);
    await expect(pending).rejects.toThrow("Aborted mid-flight");

    appClient.destroy();
    host.destroy();
  });

  it("streams GET and POST SSE frames via createStreamTicket + fetch and cleans up on break", async () => {
    const createStreamTicket = vi.fn(async () => ({
      ticket: "sse-ticket",
      directUrl: "https://desktop.example/api/apps/notes-pro/chat/stream?__mistyberry_ticket=sse-ticket",
      wsUrl: "wss://desktop.example/api/apps/notes-pro/chat/stream?__mistyberry_ticket=sse-ticket",
      expiresAtMs: Date.now() + 60_000,
    }));

    const encoder = new TextEncoder();
    let cancelled = false;
    const fetchMock = vi.fn(async (_url: string, init?: RequestInit) => {
      expect(init?.method).toBe("POST");
      expect(init?.body).toBe(JSON.stringify({ prompt: "hello" }));
      const chunks = [
        ": heartbeat\r\n",
        "id: 1\r\nevent: token\r\ndata: {\"delta\":\"Hel\"}\r",
        "\n\r\nid: 2\nevent: token\ndata: {\"delta\":\"lo\"}\n\n",
        "event: done\ndata: {\"done\":true}\n\n",
      ];
      let index = 0;
      const body = new ReadableStream<Uint8Array>({
        pull(controller) {
          if (index < chunks.length) {
            controller.enqueue(encoder.encode(chunks[index++]!));
          } else {
            controller.close();
          }
        },
        cancel() {
          cancelled = true;
        },
      });
      return new Response(body, {
        status: 200,
        headers: { "content-type": "text/event-stream" },
      });
    });
    vi.stubGlobal("fetch", fetchMock);

    const { appClient, host } = setupBridge({
      request: async () => ({ status: 200, headers: {}, bodyText: "{}" }),
      createStreamTicket,
    });

    const events: Array<{ event: string; id?: string; data: { delta?: string; done?: boolean } }> =
      [];
    for await (const frame of appClient.appBackend.streamSse<{ delta?: string; done?: boolean }>(
      "/chat/stream",
      {
        method: "POST",
        body: { prompt: "hello" },
        parseJson: true,
      },
    )) {
      events.push({ event: frame.event, id: frame.id, data: frame.data });
      if (events.length === 2) break;
    }

    expect(createStreamTicket).toHaveBeenCalledOnce();
    expect(events).toEqual([
      { event: "token", id: "1", data: { delta: "Hel" } },
      { event: "token", id: "2", data: { delta: "lo" } },
    ]);
    expect(cancelled).toBe(true);

    appClient.destroy();
    host.destroy();
  });
});
