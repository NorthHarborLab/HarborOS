import { reply } from "../hostServices/nativeTest";
import { parseCatalog, type AppManifest } from "@desktop/core";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type * as AuthApi from "../auth/api";
import { request } from "../auth/api";
import { canUseHostServices, createHostServicesBridge } from "./bridge";

vi.mock("../auth/api", async (importOriginal) => ({
  ...(await importOriginal<typeof AuthApi>()),
  request: vi.fn(),
}));

const read = "host.service/read";
const control = "host.service/control";

const app: AppManifest = {
  id: "host-services",
  name: "服务管理",
  description: "管理宿主机 systemd 服务",
  icon: "ServerCog",
  version: "1.0.0",
  entryUrl: "https://host-services.example/",
  protocolVersion: 1,
  permissions: [read],
  optionalPermissions: [control],
  hostServices: true,
  defaultSize: { width: 1180, height: 740 },
  minSize: { width: 820, height: 520 },
};

beforeEach(() => vi.resetAllMocks());

describe("hostServices shell bridge and catalog boundary", () => {
  it("enforces hostServices capability and read/control permissions", () => {
    expect(canUseHostServices(app, app, [read, control], control)).toBe(true);
    expect(canUseHostServices(app, app, [read], read)).toBe(true);
    expect(canUseHostServices(app, app, [read], control)).toBe(false);
    expect(canUseHostServices(app, app, [control], control)).toBe(false);
    expect(canUseHostServices(app, { ...app, hostServices: false }, [read, control], read)).toBe(
      false,
    );
    expect(canUseHostServices(app, undefined, [read, control], read)).toBe(false);

    const config = {
      environment: "test",
      catalogUrl: "https://shell.example/catalog",
      allowedAppOrigins: ["https://host-services.example"],
    };
    expect(parseCatalog({ apps: [app] }, config, "https://shell.example")[0]?.hostServices).toBe(
      true,
    );
    expect(() =>
      parseCatalog({ apps: [{ ...app, permissions: [control] }] }, config, "https://shell.example"),
    ).toThrow(/读取权限/);
  });

  const unit = "db@main.service";
  const services = {
    agentConnected: true,
    items: [
      {
        unit,
        loadState: "loaded",
        activeState: "active",
        subState: "running",
        description: "db",
        enabledState: "enabled",
      },
    ],
  };
  const bridge = createHostServicesBridge({
    signal: new AbortController().signal,
    active: () => true,
    can: () => true,
  });
  it("maps systemd records and keeps favorites in the window", async () => {
    await bridge.setFavorite(unit, true);
    reply("host/services", services);
    expect(await bridge.list({ state: "favorites" })).toMatchObject({
      total: 1,
      summary: { running: 1, enabled: 1, favorites: 1 },
      items: [{ unitName: unit, favorite: true }],
    });
    expect(request).toHaveBeenCalledTimes(1);
  });
  it("fetches unit logs, controls a unit and refreshes its state", async () => {
    reply("host/services/db%40main.service/logs?lines=30", {
      unit,
      lines: ["a", "b"],
      collectedAtMs: 100,
    });
    expect((await bridge.logs(unit, { lines: 30, search: "a" })).items).toHaveLength(1);
    reply("host/services/db%40main.service/action", { ok: true }, "POST", { action: "restart" });
    reply("host/services?search=db%40main.service", services);
    expect((await bridge.control(unit, "restart")).unitName).toBe(unit);
  });
  it("rejects unsuccessful native actions", async () => {
    reply("host/services/db%40main.service/action", { ok: false, output: "denied" }, "POST", {
      action: "stop",
    });
    await expect(bridge.control(unit, "stop")).rejects.toThrow("denied");
  });
});
