import { reply } from "../hostServices/nativeTest";
import { parseCatalog, type AppManifest } from "@desktop/core";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type * as AuthApi from "../auth/api";
import { canUseHostMonitor, createHostMonitorBridge } from "./bridge";

vi.mock("../auth/api", async (importOriginal) => ({
  ...(await importOriginal<typeof AuthApi>()),
  request: vi.fn(),
}));

const read = "host.monitor/read";
const manage = "host.monitor/manage";

const app: AppManifest = {
  id: "host-monitor",
  name: "MistyBerry Resources",
  description: "宿主机实时资源与进程任务监控",
  icon: "lucide:activity",
  version: "1.0.0",
  entryUrl: "https://host-monitor.example/",
  protocolVersion: 1,
  permissions: [read],
  optionalPermissions: [manage],
  hostMonitor: true,
  defaultSize: { width: 1220, height: 780 },
  minSize: { width: 920, height: 600 },
};

beforeEach(() => vi.resetAllMocks());

describe("hostMonitor shell bridge and catalog boundary", () => {
  it("checks the hostMonitor capability and app grant", () => {
    expect(canUseHostMonitor(app, app, [read, manage], manage)).toBe(true);
    expect(canUseHostMonitor(app, app, [read], read)).toBe(true);
    expect(canUseHostMonitor(app, app, [read], manage)).toBe(true);
    expect(canUseHostMonitor(app, app, [manage], manage)).toBe(false);
    expect(canUseHostMonitor(app, { ...app, hostMonitor: false }, [read, manage], read)).toBe(
      false,
    );
    expect(canUseHostMonitor(app, undefined, [read, manage], read)).toBe(false);

    const config = {
      environment: "test",
      catalogUrl: "https://shell.example/catalog",
      allowedAppOrigins: ["https://host-monitor.example"],
    };
    expect(parseCatalog({ apps: [app] }, config, "https://shell.example")[0]?.hostMonitor).toBe(
      true,
    );
    expect(() =>
      parseCatalog({ apps: [{ ...app, permissions: [manage] }] }, config, "https://shell.example"),
    ).toThrow(/读取权限/);
  });

  const bridge = createHostMonitorBridge({
    signal: new AbortController().signal,
    active: () => true,
    can: () => true,
  });
  it("forwards the query and preserves host metrics and process metadata", async () => {
    const sample = {
      cpu: { modelName: "Host", physicalCores: 8, loadAvg1: 1, cores: [{ index: 0, mhz: 3000 }] },
      memory: { utilizationPercent: 60 },
      disks: [{ name: "nvme0n1", mounts: [] }],
      networks: [{ name: "eth0", isPhysical: true, isVirtual: false, mtu: 1500 }],
      sensors: { temperatures: [{ id: "cpu" }], gpus: [{ name: "GPU" }] },
      users: [{ username: "dev", memoryRssBytes: 400 }],
      processes: [{ pid: 1, uid: 0, threads: 5, isProtected: true }],
      sudoElevated: true,
      allowSudo: true,
    };
    reply(
      "host/monitor/snapshot?search=test&user=dev&state=R&sortBy=cpu&sortOrder=desc&limit=5",
      sample,
    );
    const result = await bridge.snapshot({
      search: "test",
      user: "dev",
      state: "R",
      sortBy: "cpu",
      sortOrder: "desc",
      limit: 5,
    });
    expect(result).toMatchObject(sample);
    expect(result.cpu.loadAvg1m).toBe(1);
    expect(result.users[0]?.memoryBytes).toBe(400);
    reply("host/monitor/processes/23", { pid: 23, cwd: "/home/dev" });
    expect((await bridge.processDetail(23)).cwd).toBe("/home/dev");
    reply("host/monitor/processes/23/priority", { ok: true }, "POST", { nice: 5, sudo: true });
    expect((await bridge.setProcessPriority(23, { nice: 5, sudo: true })).ok).toBe(true);
    reply("host/monitor/history?seconds=70", {
      nowMs: 1_700_000_070_000,
      intervalMs: 1000,
      capacitySeconds: 300,
      points: [{ atMs: 1_700_000_069_000, cpuPercent: 12.5 }],
    });
    expect((await bridge.history?.(70))?.points[0]?.cpuPercent).toBe(12.5);
  });
  it("requests only a summary for a widget", async () => {
    reply("host/monitor/snapshot?summaryOnly=true", {
      cpu: { loadAvg1m: 2 },
      users: [],
      processes: [],
    });
    expect((await bridge.snapshot({ summaryOnly: true })).cpu.loadAvg1m).toBe(2);
  });
  it("maps startup units and enable actions", async () => {
    reply("host/services", { items: [{ unit: "demo.service", enabledState: "enabled" }] });
    expect((await bridge.startupItems()).items[0]?.unitFileState).toBe("enabled");
    reply("host/services/demo.service/action", { ok: true }, "POST", { action: "disable" });
    expect((await bridge.toggleStartup("demo.service", { enabled: false })).ok).toBe(true);
  });
  it.each([
    [true, "SIGKILL"],
    [false, "SIGTERM"],
  ] as const)("signals a PID with force %s", async (force, signal) => {
    reply("host/processes/53/signal", { ok: true }, "POST", { signal });
    expect(await bridge.terminateProcess(53, { force })).toEqual({ pid: 53, signal, ok: true });
  });
});
