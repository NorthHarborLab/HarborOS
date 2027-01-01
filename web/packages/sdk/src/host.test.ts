import { isDesktopEnvelope } from "@desktop/contracts";
import type {
  DesktopPermissionCatalog,
  DesktopContext,
  DesktopRoles,
  StorageService,
} from "@desktop/contracts";
import { DESKTOP_CHANNEL } from "@desktop/contracts";
import { afterEach, describe, expect, it, vi } from "vitest";
import { createDesktopHost } from "./host";

const context: DesktopContext = {
  accountId: "account",
  environmentId: "environment",
  appId: "app",
  instanceId: "instance",
  sessionId: "session",
  generation: 2,
};

afterEach(() => vi.unstubAllGlobals());

describe("desktop host message boundary", () => {
  it.each(["users.sessions", "users.devices", "users.revokeSession", "users.revokeDevice"])(
    "denies %s without the user capability",
    async (method) => {
      const { bus, target, messages, host } = setup();
      bus.dispatchEvent(message("https://app.example", target, request(method, {})));
      await tick();
      expect(messages[0]).toMatchObject({ ok: false, error: { code: "FORBIDDEN" } });
      host.destroy();
    },
  );
  it("provides a default theme and keeps queries and handshakes current after a host update", async () => {
    const { bus, target, messages, host } = setup();
    bus.dispatchEvent(message("https://app.example", target, request("theme.get")));
    await tick();
    expect(messages[0]).toMatchObject({
      ok: true,
      result: { mode: "light", accentColor: "#2674df" },
    });
    host.emitTheme({ mode: "dark", accentColor: "#7856AB" });
    expect(messages[1]).toMatchObject({
      event: "theme-changed",
      payload: { mode: "dark", accentColor: "#7856AB" },
    });
    bus.dispatchEvent(message("https://app.example", target, request("theme.get")));
    bus.dispatchEvent(message("https://app.example", target, request("ready")));
    await tick();
    expect(messages).toContainEqual(
      expect.objectContaining({ ok: true, result: { mode: "dark", accentColor: "#7856AB" } }),
    );
    expect(messages).toContainEqual(
      expect.objectContaining({
        ok: true,
        result: expect.objectContaining({ theme: "dark", accentColor: "#7856AB" }),
      }),
    );
    host.destroy();
    const count = messages.length;
    host.emitTheme({ mode: "light", accentColor: "#123456" });
    bus.dispatchEvent(message("https://app.example", target, request("theme.get")));
    await tick();
    expect(messages).toHaveLength(count);
  });

  it("rejects malformed themes and does not expose theme writes to modules", async () => {
    const { bus, target, messages, host } = setup();
    expect(() => host.emitTheme({ mode: "dark", accentColor: "red" })).toThrow(
      "Invalid desktop theme",
    );
    expect(messages).toHaveLength(0);
    bus.dispatchEvent(
      message("https://app.example", target, request("theme.set", { mode: "dark" })),
    );
    bus.dispatchEvent(
      message("https://app.example", target, request("theme.get", { accountId: "other" })),
    );
    await tick();
    expect(messages).toHaveLength(2);
    expect(messages.every((value) => (value as { ok: boolean }).ok === false)).toBe(true);
    host.destroy();
  });

  it("allows only the display name through the profile write boundary", async () => {
    const { bus, target, messages, host, updateProfile } = setup();
    for (const params of [
      { displayName: "name", accountId: "victim" },
      { displayName: "name", email: "other@example.test" },
      { displayName: "name", roles: ["admin"] },
      { displayName: " " },
      { displayName: "a".repeat(101) },
    ])
      bus.dispatchEvent(message("https://app.example", target, request("profile.update", params)));
    bus.dispatchEvent(
      message("https://app.example", target, request("profile.get", { id: "other" })),
    );
    await tick();
    expect(messages).toHaveLength(6);
    expect(messages.every((value) => (value as { ok: boolean }).ok === false)).toBe(true);
    expect(updateProfile).not.toHaveBeenCalled();
    bus.dispatchEvent(
      message("https://app.example", target, request("profile.update", { displayName: " 姓名 " })),
    );
    await tick();
    expect(updateProfile).toHaveBeenCalledExactlyOnceWith("姓名");
    host.destroy();
  });
  it("routes notification capabilities through the bound host", async () => {
    const { bus, target, messages, host } = setup();
    bus.dispatchEvent(message("https://app.example", target, request("badge.get")));
    bus.dispatchEvent(
      message("https://app.example", target, request("notifications.markRead", { ids: ["n1"] })),
    );
    await tick();
    expect(messages).toContainEqual(
      expect.objectContaining({ ok: true, result: { cursor: "7", unreadCount: 2 } }),
    );
    expect(messages).toContainEqual(
      expect.objectContaining({
        ok: true,
        result: expect.objectContaining({ inboxUnreadCount: 0 }),
      }),
    );
    host.destroy();
  });
  it("ignores the wrong origin, source, and instance", async () => {
    const { bus, target, messages, host } = setup();
    bus.dispatchEvent(message("https://evil.example", target, request("ready")));
    bus.dispatchEvent(message("https://app.example", {} as Window, request("ready")));
    bus.dispatchEvent(
      message("https://app.example", target, { ...request("ready"), instanceId: "other" }),
    );
    bus.dispatchEvent(
      message("https://app.example", target, { ...request("theme.get"), sessionId: "old" }),
    );
    bus.dispatchEvent(
      message("https://app.example", target, { ...request("theme.get"), generation: 1 }),
    );
    await tick();
    expect(messages).toHaveLength(0);
    host.destroy();
  });

  it("rejects an unknown method and stops responding after destroy", async () => {
    const { bus, target, messages, host } = setup();
    bus.dispatchEvent(message("https://app.example", target, request("unknown.method")));
    await tick();
    expect(messages[0]).toMatchObject({ ok: false, error: { code: "INVALID_ARGUMENT" } });
    host.destroy();
    const count = messages.length;
    bus.dispatchEvent(message("https://app.example", target, request("ready")));
    await tick();
    expect(messages).toHaveLength(count);
  });
});

function setup(roles?: DesktopRoles, widget?: DesktopContext["widget"]) {
  const frame = {
    setToolbar: vi.fn(),
    setFrame: vi.fn(() => ({ header: false, compact: true, maximized: false })),
    moveBy: vi.fn(),
    drag: vi.fn(),
    minimize: vi.fn(),
    maximize: vi.fn(),
  };
  const bus = new EventTarget();
  vi.stubGlobal("window", bus);
  const messages: unknown[] = [];
  const target = { postMessage: (value: unknown) => messages.push(value) } as unknown as Window;
  const storage = {
    status: async () => ({ persistent: false, backend: "memory", usedBytes: 0, quotaBytes: 1 }),
  } as StorageService;
  const profile = {
    id: "account",
    username: "user",
    displayName: "姓名",
    email: null,
    hasAvatar: false,
  };
  const updateProfile = vi.fn(async () => profile);
  const host = createDesktopHost({
    targetWindow: target,
    targetOrigin: "https://app.example",
    context: { ...context, widget },
    storage,
    roles,
    permissions: { can: () => false },
    profile: { get: async () => profile, canEdit: () => true, update: updateProfile },
    badge: {
      get: () => ({ cursor: "7", unreadCount: 2 }),
      refresh: () => ({ cursor: "7", unreadCount: 2 }),
    },
    notifications: {
      list: () => ({
        items: [],
        nextCursor: null,
        summary: { cursor: "7", inboxUnreadCount: 0, modules: [] },
      }),
      markRead: () => ({ cursor: "8", inboxUnreadCount: 0, modules: [] }),
    },
    window: { setTitle() {}, setDirty() {}, focus() {}, close() {}, open() {}, ...frame },
  });
  return { bus, target, messages, host, updateProfile, frame };
}

function request(method: string, params?: unknown) {
  return {
    channel: DESKTOP_CHANNEL,
    kind: "request",
    instanceId: context.instanceId,
    sessionId: context.sessionId,
    generation: context.generation,
    requestId: crypto.randomUUID(),
    method,
    params,
  };
}
function message(origin: string, source: Window, data: unknown): MessageEvent {
  const event = new Event("message") as MessageEvent;
  Object.defineProperties(event, {
    origin: { value: origin },
    source: { value: source },
    data: { value: data },
  });
  return event;
}
async function tick(): Promise<void> {
  await new Promise((resolve) => setTimeout(resolve, 0));
}

it("keeps disposing subscriptions if one cleanup fails and immediately releases late registrations", () => {
  const logged = vi.spyOn(console, "error").mockImplementation(() => {});
  try {
    const { host } = setup();
    const badge = vi.fn(() => {
        throw new Error("cleanup failed");
      }),
      notification = vi.fn();
    host.bindNotifications(badge, notification);
    host.destroy();
    host.destroy();
    expect(badge).toHaveBeenCalledTimes(1);
    expect(notification).toHaveBeenCalledTimes(1);
    expect(logged).toHaveBeenCalledTimes(1);
    const late = vi.fn();
    host.bindNotifications(late, late);
    expect(late).toHaveBeenCalledTimes(2);
  } finally {
    logged.mockRestore();
  }
});

it("preserves HTTP authorization and conflict status across the iframe error envelope", async () => {
  const { bus, target, messages, host, updateProfile } = setup();
  try {
    for (const status of [403, 409]) {
      updateProfile.mockRejectedValueOnce(
        Object.assign(new Error("拒绝或冲突"), { status, code: "server_error" }),
      );
      bus.dispatchEvent(
        message("https://app.example", target, request("profile.update", { displayName: "姓名" })),
      );
      await tick();
      expect(messages.at(-1)).toMatchObject({
        ok: false,
        error: { status, code: "server_error", message: "拒绝或冲突" },
      });
    }
  } finally {
    host.destroy();
  }
});

it("routes role calls through the whitelist and drops a completed query after host disposal", async () => {
  let finish: (value: DesktopPermissionCatalog) => void = () => {};
  const roles: DesktopRoles = {
    list: vi.fn(),
    get: vi.fn(),
    createAccess: vi.fn(),
    editAccess: vi.fn(),
    create: vi.fn(),
    update: vi.fn(),
    remove: vi.fn(),
    catalog: vi.fn(
      () =>
        new Promise<DesktopPermissionCatalog>((resolve) => {
          finish = resolve;
        }),
    ),
    modules: vi.fn(),
  };
  const { bus, target, messages, host } = setup(roles);
  bus.dispatchEvent(
    message("https://app.example", target, request("roles.get", { id: "../access" })),
  );
  await tick();
  expect(roles.get).not.toHaveBeenCalled();
  expect(messages.at(-1)).toMatchObject({
    ok: false,
    error: { status: 400, code: "INVALID_ARGUMENT" },
  });
  bus.dispatchEvent(message("https://app.example", target, request("roles.catalog", {})));
  expect(roles.catalog).toHaveBeenCalledOnce();
  host.destroy();
  const count = messages.length;
  finish({ items: [], total: 0, isHighestAdministrator: false, delegableGrants: [] });
  await tick();
  expect(messages).toHaveLength(count);
});

it("routes incremental AI events to the bound instance and stops them after disposal", () => {
  const { host, messages } = setup();
  const event = { requestId: crypto.randomUUID(), event: "delta", data: "partial", done: false };
  host.emitAiStream(event);
  expect(isDesktopEnvelope(messages[0])).toBe(true);
  expect(messages).toEqual([
    expect.objectContaining({
      kind: "event",
      event: "ai-stream",
      payload: event,
      instanceId: context.instanceId,
      sessionId: context.sessionId,
      generation: context.generation,
    }),
  ]);
  host.destroy();
  const count = messages.length;
  host.emitAiStream({ ...event, data: "late" });
  expect(messages).toHaveLength(count);
});

it("does not expose service status when the installed package has no handler", async () => {
  const { bus, target, host, messages } = setup();
  bus.dispatchEvent(message("https://app.example", target, request("systemStatus.get", {})));
  await tick();
  expect(messages).toEqual([
    expect.objectContaining({
      ok: false,
      error: expect.objectContaining({ code: "NOT_SUPPORTED" }),
    }),
  ]);
  host.destroy();
});

it("validates bounded window parameters and delivers updated context only while alive", async () => {
  const { bus, target, messages, host } = setup();
  host.emitWindowOpened({ orderId: "order-2" });
  expect(messages[0]).toMatchObject({ event: "window-opened", payload: { orderId: "order-2" } });
  expect(isDesktopEnvelope(messages[0])).toBe(true);
  bus.dispatchEvent(message("https://app.example", target, request("ready")));
  bus.dispatchEvent(
    message(
      "https://app.example",
      target,
      request("window.open", { appId: "target", params: { nested: {} } }),
    ),
  );
  await tick();
  expect(messages).toContainEqual(
    expect.objectContaining({
      ok: true,
      result: expect.objectContaining({ params: { orderId: "order-2" } }),
    }),
  );
  expect(messages).toContainEqual(expect.objectContaining({ ok: false }));
  host.destroy();
  const count = messages.length;
  host.emitWindowOpened({ orderId: "late" });
  expect(messages).toHaveLength(count);
});

it("limits widget frames to read-only methods and rejects full snapshots", async () => {
  const { bus, target, messages, host } = setup(undefined, {
    id: "resource",
    mode: "widget",
    columns: 3,
    rows: 2,
    width: 280,
    height: 165,
  });
  for (const method of [
    "window.open",
    "storage.set",
    "profile.update",
    "widgets.add",
    "hostMonitor.terminateProcess",
    "sudo.requestElevation",
    "aiAdmin.settings.update",
    "aiAdmin.cli.changeExtension",
  ]) {
    bus.dispatchEvent(message("https://app.example", target, request(method, {})));
    await tick();
    expect(messages.at(-1)).toMatchObject({ ok: false, error: { code: "FORBIDDEN" } });
  }
  bus.dispatchEvent(
    message(
      "https://app.example",
      target,
      request("monitor.start", { id: "one", interval: 2000, query: { limit: 5 } }),
    ),
  );
  await tick();
  expect(messages.at(-1)).toMatchObject({ ok: false, error: { message: "订阅范围无效" } });
  host.destroy();
});

it("validates window.setSettings, emits window-settings events, and blocks widget frames", async () => {
  const { bus, target, messages, host } = setup();
  const setSettings = vi.fn();
  host.destroy();
  const localBus = new EventTarget();
  vi.stubGlobal("window", localBus);
  const localMessages: unknown[] = [];
  const localTarget = {
    postMessage: (value: unknown) => localMessages.push(value),
  } as unknown as Window;
  const storage = {
    status: async () => ({ persistent: false, backend: "memory", usedBytes: 0, quotaBytes: 1 }),
  } as StorageService;
  const localHost = createDesktopHost({
    targetWindow: localTarget,
    targetOrigin: "https://app.example",
    context: { ...context },
    storage,
    permissions: { can: () => false },
    window: { setTitle() {}, setDirty() {}, setSettings, focus() {}, close() {}, open() {} },
  });
  localBus.dispatchEvent(
    message(
      "https://app.example",
      localTarget,
      request("window.setSettings", { enabled: true, active: true, label: "  系统设置  " }),
    ),
  );
  await tick();
  expect(setSettings).toHaveBeenCalledWith({ enabled: true, active: true, label: "系统设置" });
  expect(localMessages.at(-1)).toMatchObject({ ok: true });
  localBus.dispatchEvent(
    message(
      "https://app.example",
      localTarget,
      request("window.setSettings", { enabled: false, active: true, label: "忽略" }),
    ),
  );
  await tick();
  expect(setSettings).toHaveBeenLastCalledWith({ enabled: false, active: false });
  for (const invalidParams of [
    { enabled: "yes" },
    { enabled: true, label: "   " },
    { enabled: true, label: "a".repeat(41) },
    { enabled: true, extra: 1 },
  ]) {
    localBus.dispatchEvent(
      message("https://app.example", localTarget, request("window.setSettings", invalidParams)),
    );
    await tick();
    expect(localMessages.at(-1)).toMatchObject({ ok: false });
  }
  localHost.emitWindowSettings();
  expect(localMessages.at(-1)).toMatchObject({ event: "window-settings" });
  expect(isDesktopEnvelope(localMessages.at(-1))).toBe(true);
  localHost.destroy();

  const widgetSetup = setup(undefined, {
    id: "resource",
    mode: "widget",
    columns: 2,
    rows: 2,
    width: 200,
    height: 160,
  });
  widgetSetup.bus.dispatchEvent(
    message(
      "https://app.example",
      widgetSetup.target,
      request("window.setSettings", { enabled: true }),
    ),
  );
  await tick();
  expect(widgetSetup.messages.at(-1)).toMatchObject({ ok: false, error: { code: "FORBIDDEN" } });
  widgetSetup.host.destroy();
  void bus;
  void target;
  void messages;
});

it("limits frame requests to the calling window and validates dimensions and motion", async () => {
  const { bus, target, messages, host, frame } = setup();
  const compactSize = { width: 612, height: 54 };
  const send = async (method: string, params?: unknown) => {
    bus.dispatchEvent(message("https://app.example", target, request(method, params)));
    await tick();
    return messages.at(-1);
  };
  for (const params of [
    {},
    { header: 0 },
    { header: true, compactSize },
    { header: false, windowId: "other" },
    { header: false, compactSize: { ...compactSize, x: 42 } },
    { header: false, compactSize: { width: 614.5, height: 56 } },
    { header: false, compactSize: { width: 240, height: 39 } },
    { header: false, compactSize: { width: 10000, height: 50 } },
  ])
    expect(await send("window.setFrame", params)).toMatchObject({
      ok: false,
      error: { code: "INVALID_ARGUMENT" },
    });
  expect(await send("window.setFrame", { header: false, compactSize })).toMatchObject({
    ok: true,
    result: { compact: true },
  });
  expect(frame.setFrame).toHaveBeenCalledExactlyOnceWith({ header: false, compactSize });
  const button = { id: "main", title: "Menu", icon: "menu", menu: [{ id: "open", title: "Open" }] };
  for (const items of [
    [button, button],
    [{ ...button, icon: "https://outside" }],
    Array(9).fill(button),
    [{ ...button, windowId: "other" }],
    [{ ...button, menu: [{ id: "main", title: "Same" }] }],
  ]) {
    expect(await send("window.setToolbar", { items })).toMatchObject({
      ok: false,
      error: { code: "INVALID_ARGUMENT" },
    });
  }
  expect(await send("window.setToolbar", { items: [button] })).toMatchObject({ ok: true });
  expect(frame.setToolbar).toHaveBeenCalledExactlyOnceWith([button]);
  expect(await send("window.setToolbar", { items: [] })).toMatchObject({ ok: true });
  expect(await send("window.moveBy", { dx: NaN, dy: 2 })).toMatchObject({ ok: false });
  expect(await send("window.moveBy", { dx: -30, dy: 2 })).toMatchObject({ ok: true });
  expect(frame.moveBy).toHaveBeenCalledExactlyOnceWith(-30, 2);
  const drag = { phase: "prepare", pointerId: 1, screenX: -201, screenY: 73, x: 70, y: 6 };
  for (const extra of [{ id: "other" }, { pointerId: -1 }, { phase: "send" }, { screenY: 0.5 }])
    expect(await send("window.drag", { ...drag, ...extra })).toMatchObject({ ok: false });
  expect(await send("window.drag", drag)).toMatchObject({ ok: true });
  expect(frame.drag).toHaveBeenCalledExactlyOnceWith(drag);
  for (const name of ["minimize", "maximize"]) {
    expect(await send("window." + name, { id: "other" })).toMatchObject({ ok: false });
    expect(await send("window." + name)).toMatchObject({ ok: true });
  }
  expect(frame.minimize).toHaveBeenCalledOnce();
  expect(frame.maximize).toHaveBeenCalledOnce();
  host.destroy();
  const widget = setup(undefined, {
    id: "test",
    mode: "widget",
    columns: 2,
    rows: 2,
    width: 200,
    height: 160,
  });
  widget.bus.dispatchEvent(
    message("https://app.example", widget.target, request("window.setFrame", { header: false })),
  );
  await tick();
  expect(widget.messages.at(-1)).toMatchObject({ ok: false, error: { code: "FORBIDDEN" } });
  expect(widget.frame.setFrame).not.toHaveBeenCalled();
  widget.host.destroy();
});

it("validates window.snap, desktop.getTopology, desktop.choreograph, and companion.setState on host", async () => {
  const localBus = new EventTarget();
  vi.stubGlobal("window", localBus);
  const localMessages: unknown[] = [];
  const localTarget = {
    postMessage: (value: unknown) => localMessages.push(value),
  } as unknown as Window;
  const storage = {
    status: async () => ({ persistent: false, backend: "memory", usedBytes: 0, quotaBytes: 1 }),
  } as StorageService;
  const snap = vi.fn();
  const getTopology = vi.fn(() => []);
  const choreograph = vi.fn(() => ({
    ok: true,
    rolledBack: false,
    usedStackFallback: false,
    outcomes: [],
    rejectedAppIds: [],
    topology: [],
  }));
  const setState = vi.fn();
  const localHost = createDesktopHost({
    targetWindow: localTarget,
    targetOrigin: "https://app.example",
    context: { ...context },
    storage,
    permissions: { can: () => false },
    window: { setTitle() {}, setDirty() {}, focus() {}, close() {}, snap, open() {} },
    desktop: { getTopology, choreograph },
    companion: { setState },
  });

  const cases: Array<{ req: ReturnType<typeof request>; ok: boolean }> = [
    { req: request("window.snap", { side: "right" }), ok: true },
    { req: request("window.snap", { side: "bad" }), ok: false },
    { req: request("desktop.getTopology", {}), ok: true },
    { req: request("desktop.getTopology", { appId: "other" }), ok: false },
    { req: request("desktop.getTopology", new Map()), ok: false },
    { req: request("window.snap", { side: "restore", windowId: "other" }), ok: false },
    {
      req: request("desktop.choreograph", {
        plan: {
          steps: [{ appId: "editor", slot: "center", intent: { intent: "focus-port", port: 0 } }],
        },
      }),
      ok: false,
    },
    {
      req: request("companion.setState", {
        state: { status: "working", appId: "other", updatedAt: "2026-12-26T10:00:00.000Z" },
      }),
      ok: false,
    },
    {
      req: request("desktop.choreograph", {
        plan: { steps: [{ appId: "editor", slot: "center" }] },
      }),
      ok: true,
    },
    {
      req: request("companion.setState", {
        state: {
          status: "working",
          summary: "Running task",
          updatedAt: "2026-12-26T10:00:00.000Z",
        },
      }),
      ok: true,
    },
    {
      req: request("companion.setState", { state: { status: "bad", updatedAt: "invalid" } }),
      ok: false,
    },
  ];
  for (const entry of cases) {
    localBus.dispatchEvent(message("https://app.example", localTarget, entry.req));
  }
  await tick();

  expect(snap).toHaveBeenCalledExactlyOnceWith("right");
  expect(getTopology).toHaveBeenCalledOnce();
  expect(choreograph).toHaveBeenCalledOnce();
  expect(setState).toHaveBeenCalledExactlyOnceWith(
    expect.objectContaining({ appId: context.appId }),
  );
  const byId = new Map(
    (localMessages as Array<{ requestId: string; ok: boolean }>).map((m) => [m.requestId, m.ok]),
  );
  for (const entry of cases) {
    expect(byId.get(entry.req.requestId)).toBe(entry.ok);
  }

  localHost.destroy();
});

it("emits validated navigation events to active module windows", () => {
  const { messages, host } = setup();
  host.emitNavigation("back");
  host.emitNavigation("forward");
  expect(messages).toHaveLength(2);
  expect(messages[0]).toMatchObject({ event: "navigation", payload: { direction: "back" } });
  expect(messages[1]).toMatchObject({ event: "navigation", payload: { direction: "forward" } });
  expect(isDesktopEnvelope(messages[0])).toBe(true);
  expect(() => host.emitNavigation("sideways" as never)).toThrow("Invalid navigation direction");
  host.destroy();
  const countAfterDestroy = messages.length;
  host.emitNavigation("back");
  expect(messages).toHaveLength(countAfterDestroy);
});
