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
  it("checks the hostServices capability and app grant", () => {
    expect(canUseHostServices(app, app, [read, control], control)).toBe(true);
    expect(canUseHostServices(app, app, [read], read)).toBe(true);
    expect(canUseHostServices(app, app, [read], control)).toBe(true);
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
  it("maps systemd records and persists favorites via backend API", async () => {
    reply(
      "host/services/db%40main.service/favorite",
      { unitName: unit, favorite: true },
      "PUT",
      { favorite: true },
    );
    await bridge.setFavorite(unit, true);
    reply("host/services", services);
    reply("host/services/favorites", { units: [unit] });
    expect(await bridge.list({ state: "favorites" })).toMatchObject({
      total: 1,
      summary: { running: 1, enabled: 1, favorites: 1 },
      items: [{ unitName: unit, favorite: true }],
    });
    expect(request).toHaveBeenCalledTimes(3);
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
    reply("host/services/favorites", { units: [unit] });
    expect((await bridge.control(unit, "restart")).unitName).toBe(unit);
  });
  it("rejects unsuccessful native actions", async () => {
    reply("host/services/db%40main.service/action", { ok: false, output: "denied" }, "POST", {
      action: "stop",
    });
    await expect(bridge.control(unit, "stop")).rejects.toThrow("denied");
  });
  it("maps live PID, memory, CPU telemetry, summary totalMemoryBytes, and numeric sorting", async () => {
    reply("host/services", {
      agentConnected: true,
      totalMemoryBytes: 102_400,
      items: [
        {
          unit: "alpha.service",
          loadState: "loaded",
          activeState: "active",
          subState: "running",
          description: "Alpha service",
          enabledState: "enabled",
          mainPid: 111,
          memoryCurrentBytes: 20_480,
          cpuUsageNanoseconds: 1_000_000,
          cpuUsagePercent: 1.5,
          activeSince: "2026-12-26T00:00:00.0000000Z",
        },
        {
          unit: "beta.service",
          loadState: "loaded",
          activeState: "active",
          subState: "running",
          description: "Beta service",
          enabledState: "enabled",
          mainPid: 222,
          memoryCurrentBytes: 81_920,
          cpuUsageNanoseconds: 5_000_000,
          cpuUsagePercent: 4.2,
          activeSince: "2026-12-26T00:00:00.0000000Z",
        },
        {
          unit: "idle.service",
          loadState: "loaded",
          activeState: "inactive",
          subState: "dead",
          description: "Idle service",
          enabledState: "disabled",
          mainPid: 0,
          memoryCurrentBytes: null,
          cpuUsageNanoseconds: null,
          cpuUsagePercent: null,
          activeSince: null,
        },
      ],
    });
    reply("host/services/favorites", { units: [] });
    const byMem = await bridge.list({ state: "all", sortBy: "memory", sortOrder: "desc" });
    expect(byMem.summary.totalMemoryBytes).toBe(102_400);
    expect(byMem.items.map((i) => i.unitName)).toEqual([
      "beta.service",
      "alpha.service",
      "idle.service",
    ]);
    expect(byMem.items[0]).toMatchObject({
      mainPid: 222,
      memoryCurrentBytes: 81_920,
      cpuUsagePercent: 4.2,
    });
  });
});
