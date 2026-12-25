import { describe, expect, it } from "vitest";
import { parseCatalog, canOpenApp } from "./catalog";

const cases = [
  ["notificationManagement", "channels", "notification.channel/read"],
  ["foundationManagement", "permissions", "identity.permission/read"],
  ["aiManagement", "settings", "ai.settings/read"],
  ["aiManagement", "playground", "ai.model/read"],
  ["aiManagement", "invocations", "ai.invocation/read"],
  ["aiManagement", "jobs", "ai.job/read"],
] as const;

const config = {
  environment: "test",
  catalogUrl: "/catalog",
  allowedAppOrigins: ["http://localhost:5685"],
};

const base = {
  id: "test-app",
  name: "测试",
  description: "测试包",
  icon: "Package",
  version: "1.0.0",
  entryUrl: "http://localhost:5685/",
  protocolVersion: 1,
  defaultSize: { width: 900, height: 600 },
  minSize: { width: 560, height: 400 },
};

describe("management catalog capability boundary", () => {
  it.each(cases)("%s/%s requires its own entry permission", (key, kind, permission) => {
    const manifest = { ...base, [key]: kind, permissions: [permission] };
    const app = parseCatalog({ apps: [manifest] }, config, "http://localhost:5680")[0]!;
    expect(app[key]).toBe(kind);
    expect(canOpenApp(app, [permission])).toBe(true);
    expect(canOpenApp(app, ["desktop.package/install"])).toBe(false);
    expect(() =>
      parseCatalog({ apps: [{ ...manifest, permissions: [] }] }, config, "http://localhost:5680"),
    ).toThrow();
    expect(() =>
      parseCatalog({ apps: [{ ...manifest, [key]: "unknown" }] }, config, "http://localhost:5680"),
    ).toThrow();
  });

  it.each(["selfService", "systemStatus"])("%s validates boolean declarations", (key) => {
    const manifest = { ...base, [key]: true, permissions: [] };
    expect(parseCatalog({ apps: [manifest] }, config, "http://localhost:5680")[0]).toMatchObject({
      [key]: true,
    });
    expect(() =>
      parseCatalog({ apps: [{ ...manifest, [key]: "true" }] }, config, "http://localhost:5680"),
    ).toThrow();
  });
});

it("combined audit and notification entries accept only their closed-set permissions", () => {
  for (const [capabilityKey, kind, permissions] of [
    ["auditManagement", "person", ["audit.event/read", "audit.system/read", "audit.settings/read"]],
    ["notificationManagement", "channels", ["notification.channel/read"]],
  ] as const) {
    const manifest = {
      ...base,
      [capabilityKey]: kind,
      permissions: [...permissions],
      permissionMode: "any",
    };
    const app = parseCatalog({ apps: [manifest] }, config, "http://localhost:5680")[0]!;
    expect(canOpenApp(app, [permissions[0]])).toBe(true);
    expect(canOpenApp(app, ["desktop.package/read"])).toBe(false);
    expect(() =>
      parseCatalog(
        { apps: [{ ...manifest, permissions: [...permissions, "desktop.package/read"] }] },
        config,
        "http://localhost:5680",
      ),
    ).toThrow();
  }
  expect(() =>
    parseCatalog(
      { apps: [{ ...base, permissionMode: "any", permissions: [] }] },
      config,
      "http://localhost:5680",
    ),
  ).toThrow();
});

it("opens role permissions for either read grant and rejects unrelated alternatives", () => {
  const manifest = {
    ...base,
    id: "permission-management",
    permissionManagement: true,
    foundationManagement: "permissions",
    permissionMode: "any",
    permissions: ["identity.role/read", "identity.permission/read"],
  };
  const parse = (change: Partial<typeof manifest>) =>
    parseCatalog({ apps: [{ ...manifest, ...change }] }, config, "http://localhost:5680")[0]!;
  const app = parse({});
  expect(canOpenApp(app, [])).toBe(false);
  for (const grant of app.permissions) expect(canOpenApp(app, [grant])).toBe(true);
  expect(canOpenApp(app, app.permissions)).toBe(true);
  expect(() => parse({ permissionManagement: false })).toThrow();
  expect(() => parse({ permissions: [...app.permissions, "identity.permission/edit"] })).toThrow();
});
