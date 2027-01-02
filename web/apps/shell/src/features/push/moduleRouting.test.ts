import { describe, expect, it } from "vitest";
import type { AppManifest } from "@desktop/core";
import { canReceiveResourceChange } from "./moduleRouting";

const app = (permissions: string[]): AppManifest => ({
  id: "test",
  name: "测试",
  icon: "Table",
  description: "",
  version: "1.0.0",
  entryUrl: "https://packages.test/module/",
  protocolVersion: 1,
  permissions,
  defaultSize: { width: 800, height: 600 },
  minSize: { width: 400, height: 300 },
});
describe("server resource changes stay within each module's declarations", () => {
  it("requires both manifests and the current account grant, not merely a grid subscription", () => {
    const running = app(["orders/read"]);
    const query = {
      running,
      installed: running,
      permissions: ["orders/read", "secrets/read"],
      resource: "orders",
    };
    expect(canReceiveResourceChange(query)).toBe(true);
    expect(canReceiveResourceChange({ ...query, resource: "secrets" })).toBe(false);
    expect(canReceiveResourceChange({ ...query, installed: app(["other/read"]) })).toBe(false);
    expect(canReceiveResourceChange({ ...query, permissions: [] })).toBe(false);
    expect(canReceiveResourceChange({ ...query, installed: undefined })).toBe(false);
  });
  it("routes task aliases only to modules declaring their exact task action", () => {
    const audit = app(["audit.event/read", "audit.event/export"]);
    const query = {
      running: audit,
      installed: audit,
      permissions: [...audit.permissions, "audit.system/export"],
      resource: "audit.export",
    };
    expect(canReceiveResourceChange(query)).toBe(false);
    expect(canReceiveResourceChange({ ...query, replay: true })).toBe(true);
    expect(
      canReceiveResourceChange({
        ...query,
        permissionResource: "audit.event",
        permissionAction: "export",
      }),
    ).toBe(true);
    expect(
      canReceiveResourceChange({
        ...query,
        permissionResource: "audit.system",
        permissionAction: "export",
      }),
    ).toBe(false);
  });
  it("isolates app.<appId>.* transient invalidations strictly to the owning app", () => {
    const agent: AppManifest = { ...app([]), id: "mistyberry-agent" };
    const docker: AppManifest = { ...app([]), id: "mistyberry-docker" };
    expect(
      canReceiveResourceChange({
        running: agent,
        installed: agent,
        permissions: [],
        resource: "app.mistyberry-agent.changed",
      }),
    ).toBe(true);
    expect(
      canReceiveResourceChange({
        running: docker,
        installed: docker,
        permissions: [],
        resource: "app.mistyberry-agent.changed",
      }),
    ).toBe(false);
  });
});
