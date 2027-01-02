import { describe, expect, it, vi } from "vitest";
import type { AppManifest } from "@desktop/core";
import { gridExportAccess, loadGridExportFields } from "./gridExportPolicy";

const request = vi.hoisted(() => vi.fn());
vi.mock("../auth/api", () => ({ request }));

const app: AppManifest = {
  id: "test",
  name: "Test",
  description: "Test app",
  icon: "box",
  version: "1.0.0",
  entryUrl: "https://module.example/index.html",
  protocolVersion: 1,
  permissions: [],
  defaultSize: { width: 960, height: 640 },
  minSize: { width: 640, height: 480 },
};

describe("grid export policy", () => {
  it("disables field-level RBAC export restrictions in MistyBerry", () => {
    expect(gridExportAccess(app, "users.list")).toBeUndefined();
    expect(gridExportAccess({ ...app, userManagement: true }, "users.sessions")).toBeUndefined();
    expect(gridExportAccess({ ...app, userManagement: true }, "users.devices")).toBeUndefined();
  });

  it("returns an empty restriction list so visible columns remain exportable", async () => {
    const result = await loadGridExportFields({
      app,
      installed: app,
      method: "users.sessions",
      params: {},
      permissions: [],
      signal: new AbortController().signal,
    });
    expect(result).toEqual([]);
  });
});
