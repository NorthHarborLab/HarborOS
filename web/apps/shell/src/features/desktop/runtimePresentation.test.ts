import { describe, expect, it } from "vitest";
import { createWindow, type AppManifest } from "@desktop/core";
import { refreshWindowPresentation } from "./runtimePresentation";
const app: AppManifest = {
  id: "sample",
  name: "旧标题",
  icon: "Box",
  description: "",
  version: "1.0.0",
  entryUrl: "https://packages.test/v1/",
  permissions: ["test/read"],
  protocolVersion: 1,
  defaultSize: { width: 800, height: 600 },
  minSize: { width: 400, height: 300 },
};
describe("running package menu metadata refresh", () => {
  it("updates chrome even when hidden while keeping the running version, app identity and user state", () => {
    const window = createWindow({ ...app }, { width: 1280, height: 800 }, 0);
    window.dirty = true;
    window.minimized = true;
    window.status = "ready";
    const identity = window.app,
      bounds = window.bounds;
    const latest = {
      ...app,
      version: "2.0.0",
      entryUrl: "https://packages.test/v2/",
      navigation: {
        visible: false,
        name: "共享名称",
        icon: "lucide:users",
        sort: 0,
        categories: [],
      },
    };
    refreshWindowPresentation(window, latest);
    expect(window.app).toBe(identity);
    expect(window.bounds).toBe(bounds);
    expect(window).toMatchObject({
      title: "共享名称",
      minimized: true,
      dirty: true,
      status: "ready",
      app: {
        name: "共享名称",
        icon: "lucide:users",
        version: "1.0.0",
        entryUrl: app.entryUrl,
        navigation: latest.navigation,
      },
    });
  });
  it("preserves explicit module title including titles matching the former default", () => {
    const window = createWindow({ ...app }, { width: 1280, height: 800 }, 0);
    refreshWindowPresentation(window, { ...app, name: "新标题" }, true);
    expect(window.title).toBe("旧标题");
    expect(window.app.name).toBe("新标题");
    refreshWindowPresentation(window, { ...app, id: "other", name: "其他" });
    expect(window.app.name).toBe("新标题");
  });
  it("updates the displayed software center version without replacing the Shell window", () => {
    const manager = { ...app, id: "builtin-package-manager", entryUrl: "about:blank" };
    const window = createWindow(manager, { width: 1280, height: 800 }, 0);
    const identity = window.app;
    refreshWindowPresentation(window, { ...manager, version: "1.1.0" });
    expect(window.app).toBe(identity);
    expect(window.app.version).toBe("1.1.0");
    expect(window.app.entryUrl).toBe("about:blank");
  });
});
