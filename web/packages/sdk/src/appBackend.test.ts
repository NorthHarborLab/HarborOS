import type {
  DesktopAppIntentEnvelope,
  DesktopContext,
  DesktopIntents,
  StorageService,
} from "@desktop/contracts";
import { afterEach, describe, expect, it, vi } from "vitest";
import { createDesktopClient } from "./client";
import { createDesktopHost, type DesktopHostOptions } from "./host";

const hostOrigin = "https://desktop.example";
const appOrigin = "https://app.example";
const context: DesktopContext = {
  accountId: "account",
  environmentId: "environment",
  appId: "editor",
  instanceId: "instance",
  sessionId: "session",
  generation: 1,
};

function connect(
  services: Pick<DesktopHostOptions, "appBackend" | "dialogs" | "clipboard" | "intents">,
  widget?: DesktopContext["widget"],
) {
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
    ...services,
    targetWindow,
    targetOrigin: appOrigin,
    context: { ...context, widget },
    storage: {} as StorageService,
    permissions: { can: () => false },
    window: { setTitle() {}, setDirty() {}, focus() {}, close() {}, open() {} },
  });
  const client = createDesktopClient({ bootstrap: { ...context, hostOrigin }, hostWindow });
  return { client, host };
}

afterEach(() => vi.unstubAllGlobals());

const request = async () => ({ status: 200, headers: {}, bodyText: '{"ok":true}' });
const ticket = {
  ticket: "token",
  directUrl: hostOrigin + "/stream?ticket=token",
  wsUrl: "wss://desktop.example/stream?ticket=token",
  expiresAtMs: 123456,
};

describe("desktop app portals", () => {
  it("uses a fresh ticket per connection and keeps WebSocket protocols local", async () => {
    const createStreamTicket = vi.fn(async () => ticket);
    const { client, host } = connect({ appBackend: { request, createStreamTicket } });
    const socket = vi.fn(class {});
    const events = vi.fn(class {});
    vi.stubGlobal("WebSocket", socket);
    vi.stubGlobal("EventSource", events);
    const query = { count: 2, all: false, search: "a & b", empty: null, ignored: undefined };
    const input = { path: "/events", query };
    const backend = client.appBackend;
    expect((await backend.request(input)).json()).toEqual({ ok: true });
    await expect(backend.createStreamTicket(input)).resolves.toEqual(ticket);
    await expect(backend.resolveDirectUrl(input)).resolves.toBe(ticket.directUrl);
    await expect(
      backend.openWebSocket(input.path, { query, protocols: ["v1"] }),
    ).resolves.toBeInstanceOf(socket);
    await expect(backend.openEventStream(input.path, { query })).resolves.toBeInstanceOf(events);
    expect(createStreamTicket.mock.calls).toEqual([[input], [input], [input], [input]]);
    expect(socket).toHaveBeenCalledExactlyOnceWith(ticket.wsUrl, ["v1"]);
    expect(events).toHaveBeenCalledExactlyOnceWith(ticket.directUrl);
    host.destroy();
  });

  it("round-trips picker grants, cancellation and empty clipboard text", async () => {
    const item = {
      path: "/notes/a.txt",
      name: "a.txt",
      isDirectory: false,
      sizeBytes: 0,
      grantToken: "grant",
    };
    const dialogs = {
      openFile: vi.fn(async () => item),
      openFiles: vi.fn(async () => [item]),
      selectDirectory: vi.fn(async () => null),
      saveFile: vi.fn(async () => null),
    };
    const clipboard = { readText: async () => "text", writeText: vi.fn(async () => {}) };
    const { client, host } = connect({ dialogs, clipboard });
    const options = { title: "Notes", initialPath: "/notes", accept: [".txt"] };
    const save = { ...options, suggestedName: "b.txt" };
    await expect(client.dialogs.openFile(options)).resolves.toEqual(item);
    expect(dialogs.openFile).toHaveBeenCalledWith(options);
    await expect(client.dialogs.openFiles()).resolves.toEqual([item]);
    await expect(client.dialogs.selectDirectory()).resolves.toBeNull();
    expect(dialogs.selectDirectory).toHaveBeenCalledOnce();
    await expect(client.dialogs.saveFile(save)).resolves.toBeNull();
    expect(dialogs.saveFile).toHaveBeenCalledWith(save);
    await expect(client.clipboard.readText()).resolves.toBe("text");
    await client.clipboard.writeText("");
    expect(clipboard.writeText).toHaveBeenCalledExactlyOnceWith("");
    host.destroy();
  });

  it("routes intents only to their target and releases both subscriptions", async () => {
    const stop = vi.fn();
    const onReceive = vi.fn<DesktopIntents["onReceive"]>(() => stop);
    const list = vi.fn(async () => []);
    const send = vi.fn(async () => {});
    const { client, host } = connect({ intents: { list, send, onReceive } });
    await expect(client.intents.list("open-proxy-port")).resolves.toEqual([]);
    expect(list).toHaveBeenCalledExactlyOnceWith("open-proxy-port");
    const listener = vi.fn();
    const unsubscribe = client.intents.onReceive(listener);
    const envelope: DesktopAppIntentEnvelope = {
      appId: "editor",
      intent: "open",
      payload: { line: 3 },
    };
    await client.intents.send(envelope);
    expect(send).toHaveBeenCalledExactlyOnceWith(envelope);
    const deliver = onReceive.mock.calls[0]![0];
    deliver({ ...envelope, appId: "viewer" });
    deliver(envelope);
    unsubscribe();
    deliver(envelope);
    expect(listener).toHaveBeenCalledExactlyOnceWith(envelope);
    host.destroy();
    expect(stop).toHaveBeenCalledOnce();
  });

  it("rejects malformed input before invoking host capabilities", async () => {
    const createStreamTicket = vi.fn(async () => ticket);
    const send = vi.fn(async () => {});
    const openFile = vi.fn(async () => null);
    const { client, host } = connect({
      appBackend: { request, createStreamTicket },
      dialogs: {
        openFile,
        openFiles: async () => [],
        selectDirectory: openFile,
        saveFile: openFile,
      },
      intents: { list: async () => [], send, onReceive: () => () => {} },
    });
    const invalid = { code: "INVALID_ARGUMENT" };
    const forged = { path: "/events", appId: "other" };
    await expect(client.appBackend.createStreamTicket(forged)).rejects.toMatchObject(invalid);
    await expect(
      client.appBackend.createStreamTicket({ path: "/", query: { n: NaN } }),
    ).rejects.toMatchObject(invalid);
    await expect(client.intents.send({ appId: "viewer", intent: "" })).rejects.toMatchObject(
      invalid,
    );
    const saveOnly = { title: "Notes", suggestedName: "notes.txt" };
    await expect(client.dialogs.openFile(saveOnly)).rejects.toMatchObject(invalid);
    expect(openFile).not.toHaveBeenCalled();
    expect(createStreamTicket).not.toHaveBeenCalled();
    expect(send).not.toHaveBeenCalled();
    host.destroy();
  });

  it("keeps request-only hosts working and reports missing capabilities", async () => {
    const { client, host } = connect({ appBackend: { request } });
    const unsupported = { code: "NOT_SUPPORTED" };
    await expect(client.appBackend.request({ path: "/" })).resolves.toMatchObject({ status: 200 });
    await expect(client.appBackend.openWebSocket("/")).rejects.toMatchObject(unsupported);
    await expect(client.appBackend.openEventStream("/")).rejects.toMatchObject(unsupported);
    await expect(client.dialogs.openFile()).rejects.toMatchObject(unsupported);
    await expect(client.clipboard.readText()).rejects.toMatchObject(unsupported);
    await expect(client.intents.send({ appId: "viewer", intent: "open" })).rejects.toMatchObject(
      unsupported,
    );
    host.destroy();
  });

  it.each(["widget", "widget-popover"] as const)("preserves the %s allowlist", async (mode) => {
    const onReceive = vi.fn(() => () => {});
    const { client, host } = connect(
      {
        appBackend: { request, createStreamTicket: async () => ticket },
        intents: { list: async () => [], send: async () => {}, onReceive },
      },
      { id: "clock", mode, width: 100, height: 100, columns: 1, rows: 1 },
    );
    const forbidden = { code: "FORBIDDEN" };
    await expect(client.appBackend.request({ path: "/" })).resolves.toMatchObject({ status: 200 });
    await expect(client.appBackend.createStreamTicket({ path: "/" })).rejects.toMatchObject(
      forbidden,
    );
    await expect(client.dialogs.openFile()).rejects.toMatchObject(forbidden);
    await expect(client.clipboard.readText()).rejects.toMatchObject(forbidden);
    await expect(client.intents.send({ appId: "viewer", intent: "open" })).rejects.toMatchObject(
      forbidden,
    );
    expect(onReceive).not.toHaveBeenCalled();
    host.destroy();
  });
});
