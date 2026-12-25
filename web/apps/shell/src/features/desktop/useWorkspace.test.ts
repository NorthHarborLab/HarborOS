import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { effectScope, reactive } from "vue";
import { createWindow, type AppManifest, type DesktopWindow } from "@desktop/core";
import { MemoryStorageService } from "../../../../../packages/storage/src/memory-engine";
import {
  restoreWindow,
  snapshotWorkspace,
  type Workspace,
  type WorkspaceWindow,
} from "./workspace";
import { useWorkspace } from "./useWorkspace";
const app: AppManifest = {
  id: "test-app",
  name: "test",
  description: "",
  icon: "Box",
  entryUrl: "http://localhost:5681",
  version: "1",
  protocolVersion: 1,
  permissions: [],
  defaultSize: { width: 800, height: 500 },
  minSize: { width: 400, height: 300 },
};
const viewport = { width: 1366, height: 768 };
const identity = () => ({ environmentId: "test", accountId: "one" });
const session = new Map<string, string>();
beforeEach(() => {
  session.clear();
  vi.stubGlobal("sessionStorage", {
    getItem: (key: string) => session.get(key) ?? null,
    setItem: (key: string, value: string) => session.set(key, value),
    removeItem: (key: string) => session.delete(key),
  });
});
afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});
describe("workspace lifecycle", () => {
  it("waits for unlock, restores only available applications, persists changes, and preserves the session on teardown", async () => {
    vi.useFakeTimers();
    vi.stubGlobal("innerWidth", viewport.width);
    vi.stubGlobal("innerHeight", viewport.height);
    const storage = new MemoryStorageService();
    const first = createWindow(app, viewport, 0);
    first.minimized = true;
    const removed = createWindow({ ...app, id: "removed" }, viewport, 1);
    await storage.set("workspace:v1", snapshotWorkspace([first, removed]));
    const windows = reactive<DesktopWindow[]>([]);
    let locked = true;
    const open = vi.fn(async (app: AppManifest, saved: WorkspaceWindow) => {
      const item = createWindow(app, viewport, windows.length);
      restoreWindow(item, saved, viewport);
      windows.push(item);
      return windows.at(-1)!;
    });
    const error = vi.fn();
    const scope = effectScope();
    const workspace = scope.run(() =>
      useWorkspace({
        identity,
        windows,
        apps: () => [app],
        storage: () => storage,
        locked: () => locked,
        open,
        reorder: () => {},
        error,
      }),
    )!;
    await workspace.load();
    expect(open).not.toHaveBeenCalled();
    workspace.save();
    await vi.runAllTimersAsync();
    expect((await storage.get<Workspace>("workspace:v1"))?.value.windows).toHaveLength(2);
    locked = false;
    await workspace.restore();
    await vi.runAllTimersAsync();
    expect(open).toHaveBeenCalledTimes(1);
    expect(windows[0]?.minimized).toBe(true);
    expect((await storage.get<Workspace>("workspace:v1"))?.value.windows).toHaveLength(1);
    expect(session.size).toBe(1);
    windows[0]!.minimized = false;
    await vi.runAllTimersAsync();
    expect((await storage.get<Workspace>("workspace:v1"))?.value.windows[0]?.minimized).toBe(false);
    await workspace.flush();
    const saved = await storage.get<Workspace>("workspace:v1");
    expect(saved?.value.windows[0]?.minimized).toBe(false);
    expect(saved?.expiresAt).toBeNull();
    workspace.reset();
    windows.splice(0);
    await vi.runAllTimersAsync();
    expect((await storage.get<Workspace>("workspace:v1"))?.value.windows).toHaveLength(1);
    await workspace.load();
    expect(windows[0]?.minimized).toBe(false);
    workspace.clearTab();
    expect(session.size).toBe(0);
    expect(error).not.toHaveBeenCalled();
    scope.stop();
  });
  it("ignores a delayed cache response after resetting the account scope", async () => {
    let release!: () => void;
    const wait = new Promise<void>((resolve) => {
      release = resolve;
    });
    class DelayedStorage extends MemoryStorageService {
      override async get<T>(key: string) {
        const value = await super.get<T>(key);
        await wait;
        return value;
      }
    }
    const storage = new DelayedStorage();
    await storage.set("workspace:v1", snapshotWorkspace([createWindow(app, viewport, 0)]));
    const scope = effectScope(),
      open = vi.fn(async () => undefined);
    const workspace = scope.run(() =>
      useWorkspace({
        identity,
        windows: reactive([]),
        apps: () => [app],
        storage: () => storage,
        locked: () => false,
        open,
        reorder: () => {},
        error: vi.fn(),
      }),
    )!;
    const loading = workspace.load();
    workspace.reset();
    release();
    await loading;
    expect(open).not.toHaveBeenCalled();
    scope.stop();
  });
});
