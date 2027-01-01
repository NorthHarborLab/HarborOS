import { reactive } from "vue";
import { DESKTOP_CHANNEL, type DesktopRequest } from "@desktop/contracts";
import { afterEach, describe, expect, it, vi } from "vitest";
import { createDesktopClient } from "./client";
import { desktopFrameworkStorage } from "./frameworkStorage";

const bootstrap = {
  hostOrigin: "https://desktop.example",
  instanceId: "instance",
  sessionId: "session",
  generation: 2,
};

afterEach(() => vi.unstubAllGlobals());

describe("desktop client theme capability", () => {
  it("accepts push state and exact-grid refresh events only from the current host", () => {
    const { client, receive, target } = setup();
    const refresh = vi.fn();
    const connection = vi.fn();
    client.dataLinks.onRefreshRequested(refresh);
    client.dataLinks.subscribeConnection(connection);
    const push = {
      kind: "event",
      event: "push-state",
      payload: { connected: true, resources: ["config.dictionary"] },
    };
    receive(push, "https://evil.example", target);
    expect(client.dataLinks.connection().connected).toBe(false);
    receive(push);
    expect(client.dataLinks.connection()).toEqual(push.payload);
    expect(connection).toHaveBeenCalledExactlyOnceWith(push.payload);
    const request = {
      kind: "event",
      event: "data-refresh-requested",
      payload: { gridId: "table-one" },
    };
    receive({ ...request, instanceId: "another-window" });
    expect(refresh).not.toHaveBeenCalled();
    receive(request);
    expect(refresh).toHaveBeenCalledExactlyOnceWith({ gridId: "table-one" });
    client.destroy();
  });
  it("restores framework storage after a delayed iframe host attaches", async () => {
    vi.useFakeTimers();
    const { client, requests, receive } = setup();
    try {
      const settings = client.storage.get("framework:grid-settings:v1:resources");
      const context = client.ready();
      expect(requests.map((request) => request.method)).toEqual(["ready"]);
      await vi.advanceTimersByTimeAsync(1_000);
      expect(requests.map((request) => request.method)).toEqual(["ready", "ready"]);
      receive({ kind: "response", requestId: requests[1]?.requestId, ok: true, result: bootstrap });
      await context;
      await vi.advanceTimersByTimeAsync(0);
      expect(requests[2]).toMatchObject({
        method: "storage.get",
        params: { key: "framework:grid-settings:v1:resources" },
      });
      const stored = {
        value: { data: { resizableData: { name: 360 } } },
        revision: 1,
        expiresAt: null,
      };
      receive({ kind: "response", requestId: requests[2]?.requestId, ok: true, result: stored });
      await expect(settings).resolves.toEqual(stored);
      await client.ready();
      expect(requests).toHaveLength(3);
    } finally {
      client.destroy();
      vi.useRealTimers();
    }
  });

  it("backs off before retrying when ready receives an immediate error envelope", async () => {
    vi.useFakeTimers();
    const { client, requests, receive } = setup();
    try {
      const context = client.ready();
      expect(requests).toHaveLength(1);
      receive({
        kind: "response",
        requestId: requests[0]?.requestId,
        ok: false,
        error: { code: "host-initializing", status: 503, message: "Host not ready" },
      });
      await vi.advanceTimersByTimeAsync(10);
      expect(requests).toHaveLength(1);
      await vi.advanceTimersByTimeAsync(45);
      expect(requests).toHaveLength(2);
      receive({ kind: "response", requestId: requests[1]?.requestId, ok: true, result: bootstrap });
      await expect(context).resolves.toEqual(bootstrap);
    } finally {
      client.destroy();
      vi.useRealTimers();
    }
  });

  it("binds framework capabilities to the module storage for the client lifetime", () => {
    const { client } = setup();
    expect(desktopFrameworkStorage()).toBe(client.storage);
    client.destroy();
    expect(desktopFrameworkStorage()).toBeUndefined();
  });

  it("queries the current host theme and rejects malformed response data", async () => {
    const { client, requests, receive } = setup();
    const result = client.theme.get();
    expect(requests[0]?.method).toBe("theme.get");
    receive({
      kind: "response",
      requestId: requests[0]?.requestId,
      ok: true,
      result: { mode: "dark", accentColor: "#123ABC" },
    });
    await expect(result).resolves.toEqual({ mode: "dark", accentColor: "#123ABC" });
    const invalid = client.theme.get();
    const rejected = expect(invalid).rejects.toThrow("Invalid desktop theme");
    receive({
      kind: "response",
      requestId: requests[1]?.requestId,
      ok: true,
      result: { mode: "dark", accentColor: "red" },
    });
    await rejected;
    client.destroy();
  });

  it("only delivers valid theme changes from the current host and session", () => {
    const { client, target, receive } = setup();
    const listener = vi.fn();
    const unsubscribe = client.theme.subscribe(listener);
    const update = {
      kind: "event",
      event: "theme-changed",
      payload: { mode: "dark", accentColor: "#7856ab" },
    };
    receive(update, "https://evil.example", target);
    receive(update, bootstrap.hostOrigin, {} as Window);
    receive({ ...update, instanceId: "other" });
    receive({ ...update, sessionId: "old" });
    receive({ ...update, generation: 1 });
    for (const payload of [
      null,
      { mode: "system", accentColor: "#123456" },
      { mode: "dark", accentColor: "#abc" },
      { mode: "light", accentColor: "url(evil)" },
    ])
      receive({ ...update, payload });
    expect(listener).not.toHaveBeenCalled();
    receive(update);
    expect(listener).toHaveBeenCalledExactlyOnceWith(update.payload);
    unsubscribe();
    receive(update);
    expect(listener).toHaveBeenCalledTimes(1);
    client.destroy();
  });

  it("ignores spoofed query responses until the matching host response arrives", async () => {
    const { client, requests, target, receive } = setup();
    const promise = client.theme.get();
    const response = {
      kind: "response",
      requestId: requests[0]?.requestId,
      ok: true,
      result: { mode: "light", accentColor: "#2674df" },
    };
    receive(response, "https://evil.example", target);
    receive(response, bootstrap.hostOrigin, {} as Window);
    receive({ ...response, sessionId: "old" });
    receive({ ...response, generation: 1 });
    receive({ ...response, result: { mode: "dark", accentColor: "#123456" } });
    await expect(promise).resolves.toEqual({ mode: "dark", accentColor: "#123456" });
    client.destroy();
  });

  it("rejects pending queries and removes subscriptions when the session ends", async () => {
    const { client, requests, receive } = setup();
    const listener = vi.fn();
    client.theme.subscribe(listener);
    const pending = client.theme.get();
    const rejected = expect(pending).rejects.toThrow("Desktop session ended");
    receive({ kind: "event", event: "session-ended" });
    await rejected;
    receive({
      kind: "event",
      event: "theme-changed",
      payload: { mode: "dark", accentColor: "#123456" },
    });
    expect(listener).not.toHaveBeenCalled();
    await expect(client.theme.get()).rejects.toThrow("Desktop client is destroyed");
    expect(requests).toHaveLength(1);
  });

  it("queries and validates desktop timezone updates from the current host and session", async () => {
    const { client, requests, target, receive } = setup();
    const listener = vi.fn();
    const unsubscribe = client.timeZone.subscribe(listener);

    const query = client.timeZone.get();
    expect(requests[0]?.method).toBe("timezone.get");
    receive({
      kind: "response",
      requestId: requests[0]?.requestId,
      ok: true,
      result: "UTC",
    });
    await expect(query).resolves.toBe("UTC");

    const invalidQuery = client.timeZone.get();
    const rejected = expect(invalidQuery).rejects.toThrow("Invalid desktop timezone");
    receive({
      kind: "response",
      requestId: requests[1]?.requestId,
      ok: true,
      result: "   ",
    });
    await rejected;

    const update = {
      kind: "event",
      event: "timezone-changed",
      payload: { timeZone: "America/New_York" },
    };
    receive(update, "https://evil.example", target);
    receive(update, bootstrap.hostOrigin, {} as Window);
    receive({ ...update, instanceId: "other" });
    receive({ ...update, sessionId: "old" });
    receive({ ...update, payload: { timeZone: "" } });
    expect(listener).not.toHaveBeenCalled();

    receive(update);
    expect(listener).toHaveBeenCalledExactlyOnceWith("America/New_York");
    unsubscribe();
    receive(update);
    expect(listener).toHaveBeenCalledTimes(1);
    client.destroy();
  });
});

function setup() {
  const bus = Object.assign(new EventTarget(), { setTimeout });
  vi.stubGlobal("window", bus);
  const requests: DesktopRequest[] = [];
  const target = {
    postMessage: (value: DesktopRequest) => requests.push(value),
  } as unknown as Window;
  const client = createDesktopClient({ bootstrap, hostWindow: target });
  function receive(data: Record<string, unknown>, origin = bootstrap.hostOrigin, source = target) {
    const event = new Event("message");
    Object.defineProperties(event, {
      origin: { value: origin },
      source: { value: source },
      data: {
        value: {
          channel: DESKTOP_CHANNEL,
          instanceId: bootstrap.instanceId,
          sessionId: bootstrap.sessionId,
          generation: bootstrap.generation,
          ...data,
        },
      },
    });
    bus.dispatchEvent(event);
  }
  return { client, target, requests, receive };
}

it("disposes registered resources and cancels pending calls when the iframe page leaves", async () => {
  const { client } = setup();
  const cleanup = vi.fn();
  client.resources.onDispose(cleanup);
  const pending = client.profile.get();
  const rejected = expect(pending).rejects.toThrow("Module page closed");
  window.dispatchEvent(new Event("pagehide"));
  await rejected;
  expect(cleanup).toHaveBeenCalledTimes(1);
  expect(client.resources.signal.aborted).toBe(true);
  client.destroy();
  expect(cleanup).toHaveBeenCalledTimes(1);
});

it("clears protected edit state when a granted permission is revoked", () => {
  const { client, receive } = setup();
  const revoked = vi.fn();
  receive({
    kind: "event",
    event: "permissions-changed",
    payload: {
      entries: [
        { resource: "identity.person", action: "edit", visibleFields: [], editableFields: [] },
      ],
    },
  });
  const stop = client.permissions.onRevoked("identity.person", "edit", revoked);

  receive({ kind: "event", event: "permissions-changed", payload: { entries: [] } });
  receive({ kind: "event", event: "permissions-changed", payload: { entries: [] } });

  expect(revoked).toHaveBeenCalledTimes(1);
  stop();
  client.destroy();
});

it("bounds unanswered calls and frees every pending timeout on close", async () => {
  vi.useFakeTimers();
  try {
    const { client, requests } = setup();
    const pending = Array.from({ length: 128 }, () => client.theme.get().catch((error) => error));
    await expect(client.theme.get()).rejects.toMatchObject({ code: "BUSY" });
    expect(requests).toHaveLength(128);
    client.destroy();
    expect(
      (await Promise.all(pending)).every((error) => error.message === "Desktop client destroyed"),
    ).toBe(true);
    expect(vi.getTimerCount()).toBe(0);
  } finally {
    vi.useRealTimers();
  }
});

it("exposes user operations without credentials and preserves server conflict status", async () => {
  const { client, requests, receive } = setup();
  const pending = client.users.update("account-id", { displayName: "Draft" });
  expect(requests[0]).toMatchObject({
    method: "users.update",
    params: { id: "account-id", input: { displayName: "Draft" } },
  });
  receive({
    kind: "response",
    requestId: requests[0]?.requestId,
    ok: false,
    error: { code: "conflict", status: 409, message: "请刷新后重试" },
  });
  await expect(pending).rejects.toMatchObject({
    status: 409,
    code: "conflict",
    message: "请刷新后重试",
  });
  const reading = client.users.list({ page: 1, pageSize: 20 });
  const rejected = expect(reading).rejects.toThrow("Desktop session ended");
  receive({ kind: "event", event: "session-ended" });
  await rejected;
  expect(client.resources.signal.aborted).toBe(true);
});

it("serializes reactive user forms and role arrays into plain iframe messages", async () => {
  const { client, requests } = setup();
  const roles = reactive(["30000000-0000-0000-0000-000000000001"]);
  const input = reactive({
    username: "operator",
    displayName: "操作员",
    roleIds: roles,
  });
  const pending = [
    client.users.createAccess(),
    client.users.create(input),
    client.users.update("10000000-0000-0000-0000-000000000001", input),
    client.users.list(reactive({ page: 1, pageSize: 20 })),
    client.users.unlock(
      "10000000-0000-0000-0000-000000000001",
      reactive({ reason: "核验通过", verificationNote: "" }),
    ),
  ].map((promise) => promise.catch(() => undefined));
  expect(() => structuredClone(requests)).not.toThrow();
  expect(requests[0]?.params).toEqual({});
  expect(requests[1]?.params).toEqual({
    input: { username: "operator", displayName: "操作员", roleIds: [...roles] },
  });
  client.destroy();
  await Promise.all(pending);
});

it("cancels permission queries and all timers when the permission module closes", async () => {
  vi.useFakeTimers();
  try {
    const { client, requests, receive } = setup();
    const pending = client.roles.catalog();
    const rejected = expect(pending).rejects.toThrow("Desktop client destroyed");
    expect(requests[0]?.method).toBe("roles.catalog");
    client.destroy();
    receive({
      kind: "response",
      requestId: requests[0]?.requestId,
      ok: true,
      result: { items: [{ resource: "secret" }], total: 1 },
    });
    await rejected;
    expect(client.resources.signal.aborted).toBe(true);
    expect(vi.getTimerCount()).toBe(0);
    await expect(client.roles.list({ page: 1, pageSize: 20 })).rejects.toThrow(
      "Desktop client is destroyed",
    );
    expect(requests).toHaveLength(1);
  } finally {
    vi.useRealTimers();
  }
});

it("blocks automatic refresh for an active business mutation and releases it on conflict", async () => {
  vi.stubGlobal("document", { querySelector: () => null });
  const { client, requests, receive } = setup();
  const id = "a1234567-1111-4111-8111-123456789abc";
  expect(client.dataLinks.isBlocked?.()).toBe(false);
  const saving = client.users.update(id, { displayName: "整体展示" });
  expect(client.dataLinks.isBlocked?.()).toBe(true);
  const rejected = expect(saving).rejects.toMatchObject({ status: 409 });
  receive({
    kind: "response",
    requestId: requests[0]?.requestId,
    ok: false,
    error: { code: "user-conflict", status: 409, message: "用户资料已修改" },
  });
  await rejected;
  expect(client.dataLinks.isBlocked?.()).toBe(false);
  client.destroy();
});

it("unwraps nested Proxy objects and arrays while preserving binary views for structuredClone", async () => {
  const bus = Object.assign(new EventTarget(), { setTimeout });
  vi.stubGlobal("window", bus);
  const posted: unknown[] = [];
  const target = {
    postMessage: (value: unknown) => {
      posted.push(structuredClone(value));
    },
  } as unknown as Window;
  const client = createDesktopClient({ bootstrap, hostWindow: target });
  const bytes = new Uint8Array([1, 2, 3]);
  const proxyInput = new Proxy(
    {
      name: "计划",
      selectedDatabases: new Proxy(["host.db", "tasks.db"], {}),
      nested: new Proxy({ customPaths: new Proxy(["/etc"], {}) }, {}),
    },
    {},
  );
  const calls = [
    client.hostBackup.createPlan(
      proxyInput as unknown as Parameters<typeof client.hostBackup.createPlan>[0],
    ),
    client.selfService.updateAvatar(bytes, "image/png"),
  ].map((promise) => promise.catch(() => undefined));

  expect(posted).toHaveLength(2);
  expect((posted[0] as { params: unknown }).params).toEqual({
    input: {
      name: "计划",
      selectedDatabases: ["host.db", "tasks.db"],
      nested: { customPaths: ["/etc"] },
    },
  });
  expect((posted[1] as { params: { bytes: Uint8Array } }).params.bytes).toEqual(bytes);
  client.destroy();
  await Promise.all(calls);
});

it("configures titlebar settings after handshake and triggers handler only while enabled", async () => {
  const { client, requests, receive } = setup();
  const onOpen = vi.fn();
  const controller = client.window.configureSettings({
    enabled: true,
    active: false,
    label: "工作区设置",
    onOpen,
  });
  expect(requests.map((r) => r.method)).toEqual(["ready"]);
  receive({ kind: "response", requestId: requests[0]?.requestId, ok: true, result: bootstrap });
  await vi.waitFor(() => expect(requests).toHaveLength(2));
  expect(requests[1]).toMatchObject({
    method: "window.setSettings",
    params: { enabled: true, active: false, label: "工作区设置" },
  });
  receive({ kind: "response", requestId: requests[1]?.requestId, ok: true });
  receive({ kind: "event", event: "window-settings" });
  expect(onOpen).toHaveBeenCalledTimes(1);

  const disablePromise = controller.setEnabled(false);
  await vi.waitFor(() => expect(requests).toHaveLength(3));
  expect(requests[2]).toMatchObject({
    method: "window.setSettings",
    params: { enabled: false, active: false },
  });
  receive({ kind: "response", requestId: requests[2]?.requestId, ok: true });
  await disablePromise;
  receive({ kind: "event", event: "window-settings" });
  expect(onOpen).toHaveBeenCalledTimes(1);

  controller.dispose();
  client.destroy();
});

it("requests a frame after ready and delivers valid frame changes until disposal", async () => {
  const { client, requests, receive } = setup();
  const changed = vi.fn();
  const stop = client.window.onFrameChanged(changed);
  const frame = { header: false, compact: true, maximized: false };
  const options = { header: false, compactSize: { width: 612, height: 54 } };
  const result = client.window.setFrame(options);
  expect(requests[0]?.method).toBe("ready");
  receive({ kind: "response", requestId: requests[0]?.requestId, ok: true, result: bootstrap });
  await vi.waitFor(() =>
    expect(requests[1]).toMatchObject({ method: "window.setFrame", params: options }),
  );
  receive({ kind: "response", requestId: requests[1]?.requestId, ok: true, result: frame });
  await expect(result).resolves.toEqual(frame);
  receive({ kind: "event", event: "window-frame", payload: { ...frame, header: true } });
  receive({ kind: "event", event: "window-frame", payload: frame });
  stop();
  receive({ kind: "event", event: "window-frame", payload: frame });
  expect(changed).toHaveBeenCalledExactlyOnceWith(frame);
  client.destroy();
});

it("exposes window.snap, desktop choreography, and companion state with strict validation", async () => {
  const { client, requests, receive } = setup();
  await expect(client.window.snap("invalid" as "left")).rejects.toMatchObject({
    code: "INVALID_ARGUMENT",
  });
  await expect(
    client.companion.setState({
      status: "invalid" as "idle",
      updatedAt: "2026-12-26T10:00:00.000Z",
    }),
  ).rejects.toMatchObject({ code: "INVALID_ARGUMENT" });
  expect(requests).toHaveLength(0);

  const step = { appId: "editor", slot: "center" } as const;
  const intent = { intent: "preview-port", port: 80 } as const;
  for (const steps of [
    Array(1),
    [step, step],
    [{ ...step, appId: "../editor" }],
    [{ ...step, intent: { ...intent, extra: {} } }],
    [{ ...step, params: { intent: "unknown" } }],
    [{ ...step, intent, params: Object.fromEntries(Array.from({ length: 15 }, (_, i) => [i, i])) }],
  ]) {
    await expect(client.desktop.choreograph({ steps })).rejects.toMatchObject({
      code: "INVALID_ARGUMENT",
    });
  }
  expect(requests).toHaveLength(0);

  const snapCall = client.window.snap("top-left");
  expect(requests[0]).toMatchObject({ method: "window.snap", params: { side: "top-left" } });
  receive({ kind: "response", requestId: requests[0]?.requestId, ok: true });
  await snapCall;

  const topoCall = client.desktop.getTopology();
  expect(requests[1]).toMatchObject({ method: "desktop.getTopology" });
  receive({ kind: "response", requestId: requests[1]?.requestId, ok: true, result: [] });
  await expect(topoCall).resolves.toEqual([]);

  const choreoCall = client.desktop.choreograph({
    steps: [{ appId: "editor", slot: "left" }],
  });
  expect(requests[2]).toMatchObject({
    method: "desktop.choreograph",
    params: { plan: { steps: [{ appId: "editor", slot: "left" }] } },
  });
  receive({
    kind: "response",
    requestId: requests[2]?.requestId,
    ok: true,
    result: {
      ok: true,
      rolledBack: false,
      usedStackFallback: false,
      outcomes: [],
      rejectedAppIds: [],
      topology: [],
    },
  });
  await expect(choreoCall).resolves.toMatchObject({ ok: true });

  const companionCall = client.companion.setState({
    status: "thinking",
    summary: "Planning layout",
    badgeText: "1",
    appId: "assistant",
    updatedAt: "2026-12-26T10:00:00.000Z",
  });
  expect(requests[3]).toMatchObject({
    method: "companion.setState",
    params: {
      state: {
        status: "thinking",
        summary: "Planning layout",
        badgeText: "1",
        appId: "assistant",
        updatedAt: "2026-12-26T10:00:00.000Z",
      },
    },
  });
  receive({ kind: "response", requestId: requests[3]?.requestId, ok: true });
  await companionCall;

  client.destroy();
});

it("delivers validated navigation events and handles Alt+Arrow shortcuts safely", () => {
  const { client, receive } = setup();
  const seen: string[] = [];
  const stop = client.navigation.onNavigate((event) => seen.push(event.direction));

  receive({ kind: "event", event: "navigation", payload: { direction: "invalid" } });
  receive({ kind: "event", event: "navigation", payload: { direction: "back" } });
  receive({ kind: "event", event: "navigation", payload: { direction: "forward" } });
  expect(seen).toEqual(["back", "forward"]);

  const altLeft = Object.assign(new Event("keydown", { cancelable: true }), {
    altKey: true,
    ctrlKey: false,
    metaKey: false,
    shiftKey: false,
    repeat: false,
    key: "ArrowLeft",
  });
  window.dispatchEvent(altLeft);
  expect(altLeft.defaultPrevented).toBe(true);
  expect(seen).toEqual(["back", "forward", "back"]);

  const altRight = Object.assign(new Event("keydown", { cancelable: true }), {
    altKey: true,
    ctrlKey: false,
    metaKey: false,
    shiftKey: false,
    repeat: false,
    key: "ArrowRight",
  });
  window.dispatchEvent(altRight);
  expect(altRight.defaultPrevented).toBe(true);
  expect(seen).toEqual(["back", "forward", "back", "forward"]);

  stop();
  client.destroy();
});
