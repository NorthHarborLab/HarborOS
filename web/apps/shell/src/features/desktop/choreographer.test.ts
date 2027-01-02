import { describe, expect, it, vi } from "vitest";
import { createWindow, type AppManifest, type DesktopWindow, type Size } from "@desktop/core";
import { executeChoreography, getDesktopTopology } from "./choreographer";

function makeApp(id: string, overrides: Partial<AppManifest> = {}): AppManifest {
  return {
    id,
    name: `App ${id}`,
    description: "",
    icon: "mistyberry:app",
    version: "1.0.0",
    entryUrl: `http://127.0.0.1:82/packages/${id}/1.0.0/index.html`,
    protocolVersion: 1,
    permissions: [`${id}/read`],
    defaultSize: { width: 800, height: 600 },
    minSize: { width: 420, height: 300 },
    ...overrides,
  };
}

function makeHarness(options: {
  viewport?: Size;
  apps?: AppManifest[];
  allowed?: string[];
  initialWindows?: DesktopWindow[];
}) {
  const viewport = options.viewport ?? { width: 1600, height: 1000 };
  const apps = options.apps ?? [
    makeApp("editor"),
    makeApp("terminal"),
    makeApp("files"),
    makeApp("logs"),
    makeApp("metrics"),
    makeApp("browser"),
  ];
  const allowed = new Set(options.allowed ?? apps.map((a) => a.id));
  const windows: DesktopWindow[] = [...(options.initialWindows ?? [])];
  const deliverIntent = vi.fn(() => true);
  const persistBounds = vi.fn();
  const focusWindow = vi.fn((item: DesktopWindow) => {
    const maxZ = windows.reduce((m, w) => Math.max(m, w.zIndex), 10);
    item.minimized = false;
    item.zIndex = maxZ + 1;
  });
  const openApp = vi.fn(async (app: AppManifest) => {
    const existing = windows.find((w) => w.app.id === app.id);
    if (existing) return existing;
    const win = createWindow(app, viewport, windows.length);
    windows.push(win);
    return win;
  });
  const closeWindow = vi.fn(async (item: DesktopWindow) => {
    const idx = windows.indexOf(item);
    if (idx >= 0) windows.splice(idx, 1);
    return true;
  });

  return {
    windows,
    apps,
    deliverIntent,
    persistBounds,
    focusWindow,
    openApp,
    closeWindow,
    deps: {
      viewport: () => viewport,
      windows,
      availableApps: () => apps,
      canOpen: (app: AppManifest) => allowed.has(app.id),
      openApp,
      closeWindow,
      focusWindow,
      deliverIntent,
      persistBounds,
    },
  };
}

describe("desktop choreographer", () => {
  it("snaps apps into all 6 SnapSide slots plus center and delivers intents simultaneously", async () => {
    const apps = [
      makeApp("a"),
      makeApp("b"),
      makeApp("c"),
      makeApp("d"),
      makeApp("e"),
      makeApp("f"),
      makeApp("g"),
    ];
    const harness = makeHarness({ viewport: { width: 1600, height: 1000 }, apps });

    const result = await executeChoreography(
      {
        steps: [
          { appId: "a", slot: "left", intent: { intent: "open-workspace", rootPath: "/srv/app" } },
          { appId: "b", slot: "right" },
          { appId: "c", slot: "top-left" },
          { appId: "d", slot: "top-right" },
          { appId: "e", slot: "bottom-left" },
          { appId: "f", slot: "bottom-right" },
          { appId: "g", slot: "center", title: "Center Console" },
        ],
      },
      harness.deps,
    );

    expect(result.ok).toBe(true);
    expect(result.rolledBack).toBe(false);
    expect(result.usedStackFallback).toBe(false);
    expect(result.rejectedAppIds).toEqual([]);
    expect(result.outcomes.every((o) => o.status === "placed")).toBe(true);
    expect(harness.deliverIntent).toHaveBeenCalledTimes(1);
    expect(harness.deliverIntent).toHaveBeenCalledWith(expect.any(String), {
      intent: "open-workspace",
      rootPath: "/srv/app",
    });

    const topology = getDesktopTopology(harness.windows);
    expect(topology.find((w) => w.appId === "a")?.snapped).toBe("left");
    expect(topology.find((w) => w.appId === "b")?.snapped).toBe("right");
    expect(topology.find((w) => w.appId === "c")?.snapped).toBe("top-left");
    expect(topology.find((w) => w.appId === "d")?.snapped).toBe("top-right");
    expect(topology.find((w) => w.appId === "e")?.snapped).toBe("bottom-left");
    expect(topology.find((w) => w.appId === "f")?.snapped).toBe("bottom-right");
    expect(topology.find((w) => w.appId === "g")?.snapped).toBeUndefined();
    expect(topology.find((w) => w.appId === "g")?.title).toBe("Center Console");
  });

  it("checks strict access before opening and rolls back if access changes", async () => {
    const plan = {
      rollbackOnFailure: true,
      steps: [
        { appId: "editor", slot: "left" },
        { appId: "terminal", slot: "right" },
      ],
    } as const;
    const denied = makeHarness({ allowed: ["editor"] });
    expect(
      await executeChoreography({ ...plan, steps: [...plan.steps] }, denied.deps),
    ).toMatchObject({
      ok: false,
      rejectedAppIds: ["terminal"],
    });
    expect(denied.openApp).not.toHaveBeenCalled();
    const batch = makeHarness({});
    batch.deps.canOpen = (app) => app.id !== "terminal" || !batch.windows.length;
    expect(
      await executeChoreography({ ...plan, steps: [...plan.steps] }, batch.deps),
    ).toMatchObject({
      ok: false,
      rolledBack: true,
    });
    expect(batch.windows).toHaveLength(0);
    expect(batch.deliverIntent).not.toHaveBeenCalled();
  });

  it("restores a review layout when access changes during the final preview delivery", async () => {
    const batch = makeHarness({
      apps: [makeApp("mistyberry-code"), makeApp("mistyberry-agent"), makeApp("host-ports")],
    });
    batch.deliverIntent.mockImplementation(() => {
      batch.deps.canOpen = (app) => app.id !== "mistyberry-agent";
      return true;
    });
    const result = await executeChoreography(
      {
        rollbackOnFailure: true,
        steps: [
          { appId: "mistyberry-code", slot: "left", params: { mindWorkspace: "ws" } },
          { appId: "mistyberry-agent", slot: "top-right", params: { mindTask: "dsp_abc" } },
          {
            appId: "host-ports",
            slot: "bottom-right",
            intent: { intent: "preview-port", port: 5173 },
          },
        ],
      },
      batch.deps,
    );
    expect(batch.deliverIntent).toHaveBeenCalledOnce();
    expect(result).toMatchObject({
      ok: false,
      rolledBack: true,
      rejectedAppIds: ["mistyberry-agent"],
    });
    expect(batch.windows).toHaveLength(0);
  });

  it("rejects unauthorized or unavailable apps cleanly without crashing the batch", async () => {
    const harness = makeHarness({ allowed: ["editor"] });

    const result = await executeChoreography(
      {
        steps: [
          { appId: "editor", slot: "left" },
          { appId: "terminal", slot: "right" },
          { appId: "missing-app", slot: "center" },
        ],
      },
      harness.deps,
    );

    expect(result.ok).toBe(true);
    expect(result.rolledBack).toBe(false);
    expect(result.rejectedAppIds).toEqual(["terminal", "missing-app"]);
    expect(result.outcomes.map((o) => [o.appId, o.status, o.reason])).toEqual([
      ["editor", "placed", undefined],
      ["terminal", "rejected", "permission_denied"],
      ["missing-app", "rejected", "app_unavailable"],
    ]);
    expect(harness.windows).toHaveLength(1);
    expect(harness.windows[0]?.app.id).toBe("editor");
  });

  it("falls back to stacked layout when viewport is too small for minSize", async () => {
    const apps = [
      makeApp("wide-a", {
        minSize: { width: 700, height: 500 },
        defaultSize: { width: 760, height: 520 },
      }),
      makeApp("wide-b", {
        minSize: { width: 700, height: 500 },
        defaultSize: { width: 760, height: 520 },
      }),
    ];
    const harness = makeHarness({ viewport: { width: 1024, height: 720 }, apps });

    const result = await executeChoreography(
      {
        steps: [
          { appId: "wide-a", slot: "top-left" },
          { appId: "wide-b", slot: "bottom-right" },
        ],
      },
      harness.deps,
    );

    expect(result.ok).toBe(true);
    expect(result.usedStackFallback).toBe(true);
    expect(result.outcomes.map((o) => [o.status, o.appliedSlot])).toEqual([
      ["stacked", "stack"],
      ["stacked", "stack"],
    ]);
    expect(harness.windows[0]?.snapped).toBeUndefined();
    expect(harness.windows[1]?.snapped).toBeUndefined();
    expect(harness.windows[1]?.bounds.x).toBeGreaterThanOrEqual(harness.windows[0]!.bounds.x);
  });

  it("rolls back modified windows and closes newly opened windows on batch failure", async () => {
    const editor = makeApp("editor");
    const terminal = makeApp("terminal");
    const logs = makeApp("logs");
    const existing = createWindow(editor, { width: 1600, height: 1000 }, 0, {
      x: 120,
      y: 80,
      width: 640,
      height: 480,
    });
    const originalBounds = { ...existing.bounds };
    const originalTitle = existing.title;
    const originalZ = existing.zIndex;

    const harness = makeHarness({
      viewport: { width: 1600, height: 1000 },
      apps: [editor, terminal, logs],
      initialWindows: [existing],
    });

    harness.openApp.mockImplementationOnce(async () => existing);
    harness.openApp.mockImplementationOnce(async (app) => {
      const win = createWindow(app, { width: 1600, height: 1000 }, harness.windows.length);
      harness.windows.push(win);
      return win;
    });
    harness.openApp.mockRejectedValueOnce(new Error("boom"));

    const result = await executeChoreography(
      {
        rollbackOnFailure: true,
        steps: [
          { appId: "editor", slot: "left", title: "Changed Title" },
          { appId: "terminal", slot: "right" },
          { appId: "logs", slot: "bottom-right" },
        ],
      },
      harness.deps,
    );

    expect(result.ok).toBe(false);
    expect(result.rolledBack).toBe(true);
    expect(result.error).toBe("boom");
    expect(harness.windows).toHaveLength(1);
    expect(harness.windows[0]?.id).toBe(existing.id);
    expect(harness.windows[0]?.bounds).toEqual(originalBounds);
    expect(harness.windows[0]?.title).toBe(originalTitle);
    expect(harness.windows[0]?.zIndex).toBe(originalZ);
    expect(harness.windows[0]?.snapped).toBeUndefined();
    expect(harness.closeWindow).toHaveBeenCalledTimes(1);
  });

  it.each(["false", "throw"])(
    "restores the full batch when delivery fails (%s)",
    async (failure) => {
      const viewport = { width: 1600, height: 1000 };
      const windows = ["editor", "files"].map((id, i) => createWindow(makeApp(id), viewport, i));
      Object.assign(windows[0]!, {
        title: "Original",
        minimized: true,
        snapped: "right",
        zIndex: 30,
      });
      Object.assign(windows[1]!, { maximized: true, alwaysOnTop: true, zIndex: 40 });
      const initial = structuredClone(windows);
      const harness = makeHarness({ initialWindows: windows });
      harness.deliverIntent.mockImplementation(() => {
        if (failure === "throw") throw new Error("delivery failed");
        return false;
      });
      const result = await executeChoreography(
        {
          steps: [
            { appId: "editor", slot: "center", title: "Changed" },
            { appId: "files", slot: "left" },
            { appId: "terminal", slot: "right", intent: { intent: "open-local-cwd", cwd: "/tmp" } },
          ],
        },
        harness.deps,
      );
      expect(result).toMatchObject({ ok: false, rolledBack: true });
      expect(result.outcomes.at(-1)).toMatchObject({ status: "failed", intentDelivered: false });
      expect(harness.closeWindow).toHaveBeenCalledExactlyOnceWith(
        expect.objectContaining({ app: expect.objectContaining({ id: "terminal" }) }),
        true,
      );
      expect(harness.windows).toEqual(initial);
    },
  );

  it("rejects repeated app IDs before opening or delivering anything", async () => {
    const harness = makeHarness({});
    const result = await executeChoreography(
      {
        steps: [
          { appId: "editor", slot: "left" },
          { appId: "editor", slot: "right" },
        ],
      },
      harness.deps,
    );
    expect(result.ok).toBe(false);
    expect(harness.openApp).not.toHaveBeenCalled();
  });

  it("fails and rolls back when fallbackToStack is disabled and viewport is too small", async () => {
    const apps = [makeApp("wide", { minSize: { width: 700, height: 500 } })];
    const harness = makeHarness({ viewport: { width: 1024, height: 700 }, apps });

    const result = await executeChoreography(
      {
        fallbackToStack: false,
        rollbackOnFailure: true,
        steps: [{ appId: "wide", slot: "top-left" }],
      },
      harness.deps,
    );

    expect(result.ok).toBe(false);
    expect(result.rolledBack).toBe(true);
    expect(result.outcomes[0]?.reason).toBe("viewport_too_small");
  });
});
