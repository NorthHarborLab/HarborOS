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
  name: "Harbor Resources",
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
  it("enforces hostMonitor capability and read/manage permissions", () => {
    expect(canUseHostMonitor(app, app, [read, manage], manage)).toBe(true);
    expect(canUseHostMonitor(app, app, [read], read)).toBe(true);
    expect(canUseHostMonitor(app, app, [read], manage)).toBe(false);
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
  it("projects /proc samples, rates and protected PIDs", async () => {
    reply("host/resources", {
      hostname: "nas",
      logicalCores: 8,
      cpuPercent: 24,
      uptimeSeconds: 31,
      load1: 1,
      load5: 2,
      load15: 3,
      memTotalBytes: 100,
      memUsedBytes: 60,
      memAvailableBytes: 40,
      swapTotalBytes: 0,
      swapUsedBytes: 0,
      mounts: [
        { mountPoint: "/", driveFormat: "ext4", usedBytes: 3, totalBytes: 12, availableBytes: 9 },
      ],
      interfaces: [{ name: "eth0", rxBytes: 9, txBytes: 20, rxBytesPerSec: 3, txBytesPerSec: 4 }],
      sensors: [{ zone: "z", label: "cpu", celsius: 41 }],
      processes: [
        {
          pid: 1,
          name: "init",
          state: "R",
          rssBytes: 4,
          cpuPercent: 2,
          command: "/init",
          isProtected: true,
        },
      ],
      collectedAtMs: 1000,
    });
    expect(await bridge.snapshot()).toMatchObject({
      protectedPids: [1],
      cpu: { logicalProcessors: 8 },
      memory: { utilizationPercent: 60 },
      disks: [{ mounts: [{ utilizationPercent: 25 }] }],
      networks: [{ rxTotalBytes: 9 }],
      sensors: { temperatures: [{ id: "z" }] },
      processes: [{ memoryRssBytes: 4, commandLine: "/init" }],
    });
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
