import { describe, expect, it } from "vitest";
import { canOpenApp, parseCatalog, type AppManifest } from "@desktop/core";
import { canUseModulePermission, notificationModuleId } from "./moduleAccess";
const read = "notification.inbox/read",
  write = "notification.inbox/mark-read";
const app: AppManifest = {
  id: "notification-center",
  name: "通知中心",
  description: "",
  icon: "Bell",
  version: "1.0.0",
  entryUrl: "http://localhost:5682/",
  protocolVersion: 1,
  permissions: [read],
  optionalPermissions: [write],
  notificationScope: "inbox",
  defaultSize: { width: 900, height: 600 },
  minSize: { width: 640, height: 440 },
};
describe("notification module permissions", () => {
  it("admits read-only users but requires the write grant even for direct SDK calls", () => {
    expect(canOpenApp(app, [read])).toBe(true);
    expect(canOpenApp(app, [])).toBe(false);
    expect(notificationModuleId(app, app, [read])).toBe("");
    expect(canUseModulePermission(app, app, [read], write)).toBe(false);
    expect(() => notificationModuleId(app, app, [read], "mark-read")).toThrow();
    expect(notificationModuleId(app, app, [read, write], "mark-read")).toBe("");
  });
  it("revokes broad scope when the installed catalog removes its capability or permission", () => {
    expect(() =>
      notificationModuleId(app, { ...app, notificationScope: "module" }, [read]),
    ).toThrow();
    expect(() => notificationModuleId(app, undefined, [read])).toThrow();
    expect(() => notificationModuleId(app, app, [])).toThrow();
    expect(() =>
      notificationModuleId(app, { ...app, optionalPermissions: [] }, [read, write], "mark-read"),
    ).toThrow();
  });
  it("cannot silently expand the scope of an already running regular module", () => {
    const regular = { ...app, id: "ordinary", notificationScope: "module" as const };
    expect(notificationModuleId(regular, { ...regular, notificationScope: "inbox" }, [read])).toBe(
      "ordinary",
    );
  });
  it("validates installed scopes and keeps optional actions out of launch requirements", () => {
    const config = {
      environment: "test",
      catalogUrl: "/catalog",
      allowedAppOrigins: ["http://localhost:5682"],
    };
    expect(parseCatalog({ apps: [app] }, config, "http://localhost:5680")[0]).toMatchObject({
      notificationScope: "inbox",
      optionalPermissions: [write],
    });
    for (const invalid of [
      { ...app, notificationScope: "all-accounts" },
      { ...app, permissions: [] },
      { ...app, optionalPermissions: "*" },
    ])
      expect(() => parseCatalog({ apps: [invalid] }, config, "http://localhost:5680")).toThrow();
  });
});
