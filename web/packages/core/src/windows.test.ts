import { describe, expect, it } from "vitest";
import {
  snapBounds,
  dragSnapTarget,
  clampBounds,
  createWindow,
  maximizeWindow,
  resizeBounds,
  restoredDragBounds,
  snapWindow,
  windowZIndex,
} from "./windows";
import { parseCatalog, canOpenApp } from "./catalog";
import type { AppManifest } from "./types";
const app: AppManifest = {
  id: "test-app",
  name: "test",
  icon: "Box",
  description: "",
  version: "1.0",
  entryUrl: "http://localhost:5681/",
  protocolVersion: 1,
  permissions: ["test/read"],
  defaultSize: { width: 800, height: 500 },
  minSize: { width: 400, height: 300 },
};
describe("window state", () => {
  it("anchors a restored window to the pointer within a right-hand snap", () => {
    const viewport = { width: 1600, height: 1000 };
    const item = createWindow({ ...app, defaultSize: { width: 600, height: 400 } }, viewport, 0);
    snapWindow(item, "right", viewport);
    expect(restoredDragBounds(item, viewport, 1000, 100, 18)).toEqual({
      x: 850,
      y: 82,
      width: 600,
      height: 400,
    });
    expect(item.snapped).toBe("right");
  });
  it("clamps drag restoration after the work area shrinks", () => {
    const item = createWindow(app, { width: 1600, height: 1000 }, 0);
    maximizeWindow(item, { width: 1600, height: 1000 });
    expect(restoredDragBounds(item, { width: 710, height: 500 }, 650, 2, 19)).toEqual({
      x: 0,
      y: 0,
      width: 710,
      height: 460,
    });
  });
  it("fits initial large module defaults above the taskbar without weakening minimum dimensions", () => {
    const users = {
      ...app,
      defaultSize: { width: 1100, height: 720 },
      minSize: { width: 800, height: 520 },
    };
    const window = createWindow(users, { width: 1280, height: 720 }, 0);
    expect(window.bounds.height).toBe(680);
    expect(window.bounds.y + window.bounds.height).toBeLessThanOrEqual(680);
    expect(createWindow(users, { width: 640, height: 480 }, 0).bounds).toMatchObject({
      width: 800,
      height: 520,
    });
  });
  it("keeps restored windows reachable on a smaller monitor", () => {
    expect(
      clampBounds(
        { x: 1500, y: 900, width: 1500, height: 1000 },
        { width: 1024, height: 768 },
        app.minSize,
      ),
    ).toEqual({ x: 0, y: 0, width: 1024, height: 728 });
  });
  it("restores original dimensions after maximize", () => {
    const w = createWindow(app, { width: 1366, height: 768 }, 0);
    const initial = { ...w.bounds };
    maximizeWindow(w, { width: 1366, height: 768 });
    expect(w.bounds.height).toBe(728);
    maximizeWindow(w, { width: 1366, height: 768 });
    expect(w.bounds).toEqual(initial);
  });
  it("keeps module minimum dimensions and title chrome reachable on a tiny viewport", () => {
    expect(
      clampBounds(
        { x: 900, y: 600, width: 180, height: 80 },
        { width: 320, height: 240 },
        app.minSize,
      ),
    ).toEqual({ x: 0, y: 0, width: 400, height: 300 });
  });
  it("limits resizing to the work area unless the module minimum is larger", () => {
    expect(
      resizeBounds({ x: 0, y: 0, width: 400, height: 300 }, 500, 400, "se", app.minSize, {
        width: 320,
        height: 240,
      }),
    ).toEqual({ x: 0, y: 0, width: 400, height: 300 });
  });
  it("uses the normalized desktop rank without crossing framework overlays", () => {
    const regular = createWindow(app, { width: 1366, height: 768 }, 2);
    const pinned = { ...regular, alwaysOnTop: true, zIndex: 99 };
    expect(windowZIndex(pinned)).toBeGreaterThan(windowZIndex(regular));
    expect(windowZIndex(pinned)).toBe(99);
  });
  it("west resize preserves opposite edge and minimum width", () => {
    expect(
      resizeBounds({ x: 100, y: 60, width: 800, height: 500 }, 700, 0, "w", app.minSize, {
        width: 1366,
        height: 768,
      }),
    ).toEqual({ x: 500, y: 60, width: 400, height: 500 });
  });
});
describe("application catalog boundary", () => {
  const config = {
    environment: "test",
    catalogUrl: "/catalog.json",
    allowedAppOrigins: ["http://localhost:5681"],
  };
  it("rejects same-origin executable apps", () => {
    expect(() =>
      parseCatalog(
        { apps: [{ ...app, entryUrl: "http://localhost:5680/" }] },
        config,
        "http://localhost:5680",
      ),
    ).toThrow();
  });
  it("rejects duplicate IDs and incompatible protocols", () => {
    expect(() => parseCatalog({ apps: [app, app] }, config, "http://localhost:5680")).toThrow();
    expect(() =>
      parseCatalog({ apps: [{ ...app, protocolVersion: 2 }] }, config, "http://localhost:5680"),
    ).toThrow();
  });
  it("requires every declared permission", () => {
    expect(canOpenApp(app, [])).toBe(false);
    expect(canOpenApp(app, ["test/read"])).toBe(true);
  });
  it("retains optional package and menu metadata", () => {
    const [parsed] = parseCatalog(
      { apps: [{ ...app, packageName: "com.mistyberry.test", menuId: "operations" }] },
      config,
      "http://localhost:5680",
    );
    expect(parsed).toMatchObject({ packageName: "com.mistyberry.test", menuId: "operations" });
  });
});

describe("permission management catalog capability", () => {
  const config = {
    environment: "test",
    catalogUrl: "/catalog.json",
    allowedAppOrigins: ["http://localhost:5681"],
  };
  it("rejects malformed capability and undeclared role access while retaining valid declarations", () => {
    for (const entry of [
      { ...app, permissionManagement: "true" },
      { ...app, permissionManagement: true },
    ])
      expect(() => parseCatalog({ apps: [entry] }, config, "http://localhost:5680")).toThrow();
    const [parsed] = parseCatalog(
      {
        apps: [
          {
            ...app,
            permissionManagement: true,
            foundationManagement: "permissions",
            permissionMode: "any",
            permissions: ["identity.role/read", "identity.permission/read"],
          },
        ],
      },
      config,
      "http://localhost:5680",
    );
    expect(parsed?.permissionManagement).toBe(true);
    expect(parsed?.foundationManagement).toBe("permissions");
  });
});

describe("shared menu catalog boundary", () => {
  const config = {
    environment: "test",
    catalogUrl: "/catalog.json",
    allowedAppOrigins: ["http://localhost:5681"],
  };
  const navigation = {
    visible: false,
    menuKey: "identity.person",
    name: "共享名称",
    icon: "lucide:users",
    sort: 5,
    categories: [{ key: "system", name: "系统", sort: 1 }],
  };
  it("keeps hidden applications launchable and applies shared presentation without changing package entry metadata", () => {
    const [parsed] = parseCatalog(
      { apps: [{ ...app, navigation }] },
      config,
      "http://localhost:5680",
    );
    expect(parsed).toMatchObject({
      navigation,
      name: "共享名称",
      icon: "lucide:users",
      version: app.version,
      entryUrl: app.entryUrl,
    });
    expect(canOpenApp(parsed!, ["test/read"])).toBe(true);
    expect(
      parseCatalog({ apps: [app] }, config, "http://localhost:5680")[0]?.navigation,
    ).toBeUndefined();
  });
  it("rejects malformed navigation instead of falling back to a visible entry", () => {
    for (const invalid of [
      null,
      {},
      { ...navigation, visible: "false" },
      { ...navigation, sort: NaN },
      { ...navigation, menuKey: " " },
      { ...navigation, categories: [{ key: "system", name: "系统", sort: "1" }] },
      { ...navigation, categories: Array(3).fill(navigation.categories[0]) },
      { ...navigation, categories: Array(2).fill(navigation.categories[0]) },
    ]) {
      expect(() =>
        parseCatalog({ apps: [{ ...app, navigation: invalid }] }, config, "http://localhost:5680"),
      ).toThrow();
    }
  });
});

describe("snap layouts", () => {
  const viewport = { width: 1401, height: 941 };
  it.each([
    ["left", 0, 0, 700, 901],
    ["right", 700, 0, 701, 901],
    ["top-left", 0, 0, 700, 450],
    ["top-right", 700, 0, 701, 450],
    ["bottom-left", 0, 450, 700, 451],
    ["bottom-right", 700, 450, 701, 451],
  ] as const)("tiles %s above the taskbar without odd-pixel gaps", (side, x, y, width, height) => {
    expect(snapBounds(side, viewport, app.minSize)).toEqual({ x, y, width, height });
    expect(snapBounds(side, viewport, { width: width + 1, height })).toBeUndefined();
    expect(snapBounds(side, viewport, { width, height: height + 1 })).toBeUndefined();
  });
  it.each([
    [24, 24, "top-left"],
    [1377, 24, "top-right"],
    [24, 917, "bottom-left"],
    [1377, 917, "bottom-right"],
    [25, 25, undefined],
    [4, 400, "left"],
    [1400, 400, "right"],
    [100, 1, "top"],
  ] as const)("prioritizes corners at %i,%i", (x, y, target) => {
    expect(dragSnapTarget(x, y, viewport, app.minSize)).toBe(target);
  });
  it("does not preview a corner smaller than the application minimum", () => {
    expect(dragSnapTarget(0, 0, viewport, { width: 700, height: 451 })).toBeUndefined();
  });
});
