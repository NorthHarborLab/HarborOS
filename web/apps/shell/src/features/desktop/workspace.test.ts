import { serializeJson } from "../../../../../packages/storage/src/json";
import { describe, expect, it } from "vitest";
import { createWindow, maximizeWindow, snapWindow, type AppManifest } from "@desktop/core";
import { parseWorkspace, restoreWindow, snapshotWorkspace } from "./workspace";
const app: AppManifest = {
  id: "test-app",
  name: "test",
  icon: "Box",
  description: "",
  version: "1",
  entryUrl: "http://localhost:5681",
  permissions: [],
  protocolVersion: 1,
  defaultSize: { width: 800, height: 500 },
  minSize: { width: 400, height: 300 },
};
const viewport = { width: 1366, height: 768 };
describe("window layout and saved workspace", () => {
  it("snaps to both halves without gaps and restores the original bounds even after maximizing", () => {
    const item = createWindow(app, viewport, 0),
      original = { ...item.bounds };
    expect(snapWindow(item, "left", viewport)).toBe(true);
    expect(item.bounds).toEqual({ x: 0, y: 0, width: 683, height: 728 });
    snapWindow(item, "right", viewport);
    expect(item.bounds.x).toBe(683);
    maximizeWindow(item, viewport);
    maximizeWindow(item, viewport);
    expect(item.bounds).toEqual(original);
    expect(item.snapped).toBeUndefined();
  });
  it("refuses split layouts smaller than module limits without altering the window", () => {
    const item = createWindow(app, viewport, 0),
      original = { ...item.bounds };
    expect(snapWindow(item, "left", { width: 700, height: 768 })).toBe(false);
    expect(snapWindow(item, "left", { width: 1366, height: 300 })).toBe(false);
    expect(item.bounds).toEqual(original);
  });
  it("validates cached data, skips duplicates and lock commands, and copies snapshots", () => {
    const item = createWindow(app, viewport, 0);
    const snapshot = snapshotWorkspace([item]);
    expect(() => serializeJson(snapshot)).not.toThrow();
    const saved = snapshot.windows[0]!;
    expect(parseWorkspace({ version: 2, windows: [saved] })).toEqual([]);
    expect(
      parseWorkspace({
        version: 1,
        windows: [
          saved,
          saved,
          { ...saved, appId: "builtin-lock" },
          { ...saved, appId: "bad", bounds: { ...saved.bounds, width: -1 } },
        ],
      }),
    ).toEqual([saved]);
    item.bounds.x = 900;
    expect(saved.bounds.x).toBe(100);
  });
  it("restores minimized, pinned and split states using current module minimums and viewport", () => {
    const original = createWindow(app, viewport, 0);
    snapWindow(original, "right", viewport);
    original.minimized = true;
    original.alwaysOnTop = true;
    const saved = snapshotWorkspace([original]).windows[0]!;
    const restored = createWindow(app, viewport, 1);
    restoreWindow(restored, saved, { width: 1600, height: 900 });
    expect(restored).toMatchObject({
      minimized: true,
      alwaysOnTop: true,
      snapped: "right",
      bounds: { x: 800, y: 0, width: 800, height: 860 },
    });
    restoreWindow(restored, saved, { width: 640, height: 480 });
    expect(restored.snapped).toBeUndefined();
    expect(restored.bounds.width).toBeGreaterThanOrEqual(400);
    expect(restored.bounds.y).toBe(0);
  });
});
