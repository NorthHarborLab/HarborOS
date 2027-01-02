import { existsSync, readdirSync, readFileSync } from "node:fs";
import { dirname, extname, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import {
  desktopLocale,
  encodeAppIntent,
  setDesktopLocale,
  useAppFeedback,
} from "@mistyberry/desktop-sdk";
import { describe, expect, it, vi } from "vitest";
import { t } from "./host-monitor/i18n";
import { filterNetworks } from "./host-monitor/networks";
import {
  advancePlayhead,
  buildChartWindow,
  CHART_WINDOW_MS,
  computeMonotoneCubicSegments,
  createPlayheadState,
  ingestPlayheadSample,
} from "./host-monitor/chartWindow";
import { createHostMonitorModuleApi } from "./host-monitor/api";
import { processColumns, startupColumns, userColumns } from "./host-monitor/definitions/columns";
import {
  MONITOR_NAV_ITEMS,
  NICE_PRIORITY_PRESETS,
  REFRESH_RATE_OPTIONS,
  TELEMETRY_HISTORY_CAPACITY,
} from "./host-monitor/definitions/constants";
import type {
  HostMonitorSnapshot,
  HostStartupItem,
  HostSudoStatus,
  HostUserMetric,
} from "./host-monitor/definitions/types";
import {
  buildFocusProcessPortsIntent,
  buildMemoryCompositionSegments,
  buildRevealProcessDirectoryIntent,
  clampNiceValue,
  classifyCpuHeatTier,
  classifyDiskRateHeatTier,
  classifyMemoryHeatTier,
  classifyProcessState,
  classifyStartupAutostart,
  classifyStartupRuntime,
  computeSudoRemainingSeconds,
  computeTotalNetworkRates,
  executeProcessActionWithAutoSudo,
  executeStartupToggleWithAutoSudo,
  extractExecutableParentDirectory,
  filterAndSortStartupItems,
  formatByteRate,
  formatBytes,
  formatCountdownMmSs,
  formatCpuDurationSeconds,
  formatFrequencyMhz,
  formatIops,
  formatLinkSpeedMbps,
  formatNiceLabel,
  formatPercent,
  formatUptimeDhms,
  isCpuTemperatureSensor,
  isSudoElevationRequiredError,
  isUserCancelledError,
  normalizeProcessDirectory,
  processDisplayName,
  resolveCpuTemperatureSensor,
  resolveProcessDiskTotalRate,
  resolveProcessSortQuery,
  resolveProcessTargetDirectory,
  sortTemperatureSensors,
  sortUserMetrics,
} from "./host-monitor/helpers";
import {
  appendTelemetrySample,
  buildSvgChartPaths,
  buildSvgGridLines,
  computeNiceRateCeiling,
  createTelemetryHistory,
  mergeHistoryIntoTelemetry,
  mergeHistoryIntoWidgetSeries,
  padTelemetrySeries,
  recordSnapshotTelemetry,
} from "./host-monitor/telemetry";

const currentDir = dirname(fileURLToPath(import.meta.url));
const moduleRoot = resolve(currentDir, "..");

function collectFilesByExtension(dir: string, extensions: ReadonlySet<string>): string[] {
  const results: string[] = [];
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    if (entry.name === "node_modules" || entry.name === "dist" || entry.name === ".artifacts") {
      continue;
    }
    const full = resolve(dir, entry.name);
    if (entry.isDirectory()) {
      results.push(...collectFilesByExtension(full, extensions));
    } else if (extensions.has(extname(entry.name))) {
      results.push(full);
    }
  }
  return results;
}

function createSampleSnapshot(index: number): HostMonitorSnapshot {
  return {
    sampledAtUtc: new Date(Date.UTC(2026, 11, 20, 3, 45, index % 60)).toISOString(),
    hostAgentConnected: true,
    canManage: true,
    allowSudo: true,
    sudoElevated: false,
    protectedPids: [1, 2, 1024],
    cpu: {
      modelName: "AMD Ryzen 9 5900X 12-Core Processor",
      architecture: "x86_64",
      physicalCores: 6,
      logicalProcessors: 12,
      utilizationPercent: (index * 7) % 100,
      currentMhz: 3750,
      loadAvg1m: 1.24,
      loadAvg5m: 0.98,
      loadAvg15m: 0.76,
      uptimeSeconds: 176_529,
      processCount: 248,
      runningCount: 3,
      threadCount: 1420,
      contextSwitchesPerSec: 18_450,
      interruptsPerSec: 9_320,
      cores: Array.from({ length: 12 }, (_, coreIdx) => ({
        index: coreIdx,
        utilizationPercent: ((index + coreIdx) * 8) % 100,
        mhz: 3600 + coreIdx * 25,
      })),
    },
    memory: {
      totalBytes: 32 * 1024 ** 3,
      usedBytes: 12 * 1024 ** 3,
      availableBytes: 20 * 1024 ** 3,
      freeBytes: 8 * 1024 ** 3,
      buffersBytes: 1 * 1024 ** 3,
      cachedBytes: 11 * 1024 ** 3,
      sharedBytes: 512 * 1024 ** 2,
      utilizationPercent: 37.5,
      swapTotalBytes: 8 * 1024 ** 3,
      swapUsedBytes: 256 * 1024 ** 2,
      swapFreeBytes: 8 * 1024 ** 3 - 256 * 1024 ** 2,
    },
    disks: [
      {
        name: "nvme0n1",
        model: "Samsung SSD 990 PRO 2TB",
        isRotational: false,
        sizeBytes: 2 * 1024 ** 4,
        readBytesPerSec: index * 128 * 1024,
        writeBytesPerSec: index * 64 * 1024,
        readsPerSec: 145.4,
        writesPerSec: 82.1,
        activePercent: Math.min(100, index * 1.5),
        mounts: [
          {
            device: "/dev/nvme0n1p2",
            mountPoint: "/",
            fileSystem: "ext4",
            totalBytes: 1024 ** 4,
            usedBytes: 420 * 1024 ** 3,
            availableBytes: 560 * 1024 ** 3,
            utilizationPercent: 41.0,
          },
        ],
      },
    ],
    networks: [
      {
        name: "enp42s0",
        isPhysical: true,
        isUp: true,
        isLoopback: false,
        macAddress: "00:16:3e:7f:1a:2b",
        ipv4Addresses: ["10.99.0.5"],
        ipv6Addresses: ["fe80::216:3eff:fe7f:1a2b"],
        speedMbps: 2500,
        mtu: 1500,
        rxBytesPerSec: 2 * 1024 * 1024 + index * 1024,
        txBytesPerSec: 512 * 1024 + index * 512,
        rxTotalBytes: 48 * 1024 ** 3,
        txTotalBytes: 12 * 1024 ** 3,
        rxPackets: 38_420_100,
        txPackets: 15_204_880,
      },
      {
        name: "lo",
        isUp: true,
        isLoopback: true,
        macAddress: "00:00:00:00:00:00",
        ipv4Addresses: ["127.0.0.1"],
        ipv6Addresses: ["::1"],
        speedMbps: 0,
        mtu: 65536,
        rxBytesPerSec: 99 * 1024 * 1024,
        txBytesPerSec: 99 * 1024 * 1024,
        rxTotalBytes: 1024 ** 3,
        txTotalBytes: 1024 ** 3,
        rxPackets: 1000,
        txPackets: 1000,
      },
    ],
    users: [
      {
        username: "hope",
        uid: 1000,
        processCount: 86,
        threadCount: 540,
        cpuPercent: 18.4,
        memoryBytes: 6 * 1024 ** 3,
        memoryPercent: 18.75,
      },
      {
        username: "root",
        uid: 0,
        processCount: 162,
        threadCount: 880,
        cpuPercent: 6.2,
        memoryBytes: 4 * 1024 ** 3,
        memoryPercent: 12.5,
      },
    ],
    processes: [
      {
        pid: 1024,
        ppid: 1,
        name: "MistyBerry.Kernel",
        state: "running",
        username: "hope",
        uid: 1000,
        cpuPercent: 12.5,
        memoryRssBytes: 420 * 1024 ** 2,
        memoryPercent: 1.28,
        memoryVmsBytes: 2 * 1024 ** 3,
        diskReadBytesPerSec: 32 * 1024,
        diskWriteBytesPerSec: 16 * 1024,
        threads: 48,
        nice: 0,
        startTimeUtc: "2026-12-19T00:00:00Z",
        cpuTimeSeconds: 382.45,
        unitName: "mistyberry-workbench.service",
        commandLine: "/opt/mistyberry/MistyBerry.Kernel",
        isProtected: true,
      },
    ],
    totalProcesses: 248,
  };
}

function createSudoStatus(overrides: Partial<HostSudoStatus> = {}): HostSudoStatus {
  return {
    allowSudo: true,
    isSuperAdmin: true,
    elevated: true,
    elevatedUntil: new Date(Date.now() + 900_000).toISOString(),
    remainingSeconds: 900,
    requireMfa: false,
    hostAgentConnected: true,
    ...overrides,
  };
}

describe("host-monitor 60-point ring telemetry & SVG coordinate engine", () => {
  it("maintains bounded 60-point ring queue and sanitizes invalid samples", () => {
    let series: number[] = [];
    for (let i = 1; i <= 75; i += 1) {
      series = appendTelemetrySample(series, i, TELEMETRY_HISTORY_CAPACITY);
    }
    expect(series).toHaveLength(60);
    expect(series[0]).toBe(16);
    expect(series[59]).toBe(75);

    const sanitized = appendTelemetrySample([10, 20], Number.NaN, 5);
    expect(sanitized).toEqual([10, 20, 0]);
    expect(appendTelemetrySample(sanitized, -45, 5)).toEqual([10, 20, 0, 0]);

    const padded = padTelemetrySeries([35, 70], 6);
    expect(padded).toEqual([0, 0, 0, 0, 35, 70]);
  });

  it("records multi-core CPU, memory, disk and network series across 65 snapshots", () => {
    let state = createTelemetryHistory();
    for (let tick = 1; tick <= 65; tick += 1) {
      state = recordSnapshotTelemetry(state, createSampleSnapshot(tick));
    }

    expect(state.sampleCount).toBe(65);
    expect(state.cpuTotal).toHaveLength(60);
    expect(Object.keys(state.cpuCores)).toHaveLength(12);
    expect(state.cpuCores[0]).toHaveLength(60);
    expect(state.cpuCores[11]).toHaveLength(60);
    expect(state.memoryPercent).toHaveLength(60);
    expect(state.disks.nvme0n1?.readBytesPerSec).toHaveLength(60);
    expect(state.disks.nvme0n1?.writeBytesPerSec).toHaveLength(60);
    expect(state.disks.nvme0n1?.activePercent).toHaveLength(60);
    expect(state.networks.enp42s0?.rxBytesPerSec).toHaveLength(60);
    expect(state.networks.enp42s0?.txBytesPerSec).toHaveLength(60);
  });

  it("plots actual elapsed seconds across rate changes without padding missing history with zero", () => {
    const chart = buildSvgChartPaths([80, 20, 50, 90], {
      width: 600,
      height: 104,
      times: [1000, 65000, 70000, 71000],
    });
    expect(chart.points.map((point) => point.x)).toEqual([540, 590, 600]);
    expect(chart.linePath).toContain("C 548 82, 582 56.8, 590 52");
  });

  it("computes monotone SVG line & closed area paths within viewport bounds", () => {
    const geometry = buildSvgChartPaths([0, 25, 50, 100, 140], {
      width: 590,
      height: 104,
      maxValue: 100,
      capacity: 60,
      paddingY: 2,
      smooth: true,
    });

    expect(geometry.points).toHaveLength(60);
    expect(geometry.points[0]?.x).toBe(0);
    expect(geometry.points[0]?.y).toBe(102);
    expect(geometry.points[59]?.x).toBe(590);
    // Clamped 140 -> 100% -> top paddingY = 2
    expect(geometry.points[59]?.y).toBe(2);
    expect(geometry.points[57]?.y).toBe(52);
    expect(geometry.latestValue).toBe(140);

    for (const pt of geometry.points) {
      expect(pt.x).toBeGreaterThanOrEqual(0);
      expect(pt.x).toBeLessThanOrEqual(590);
      expect(pt.y).toBeGreaterThanOrEqual(2);
      expect(pt.y).toBeLessThanOrEqual(102);
    }

    expect(geometry.linePath.startsWith("M 0 102")).toBe(true);
    expect(geometry.linePath.includes("C ")).toBe(true);
    expect(geometry.areaPath.endsWith("L 590 102 L 0 102 Z")).toBe(true);

    const grid = buildSvgGridLines(600, 200, 4, 6);
    expect(grid.horizontalY).toEqual([50, 100, 150]);
    expect(grid.verticalX).toEqual([100, 200, 300, 400, 500]);
  });

  it("auto-scales byte-rate dual-curve ceilings to clean binary thresholds", () => {
    expect(computeNiceRateCeiling([0, 1024], [2048])).toBe(64 * 1024);
    expect(computeNiceRateCeiling([3.2 * 1024 * 1024], [1.1 * 1024 * 1024])).toBe(5 * 1024 * 1024);
    expect(computeNiceRateCeiling([85 * 1024 * 1024], [120 * 1024 * 1024])).toBe(250 * 1024 * 1024);
  });
});

describe("host-monitor heatmap tiers, unit formatters & memory composition", () => {
  it("classifies CPU, memory and disk I/O heatmap intensity tiers accurately", () => {
    expect(classifyCpuHeatTier(0.3)).toBe("none");
    expect(classifyCpuHeatTier(2.5)).toBe("low");
    expect(classifyCpuHeatTier(12)).toBe("medium");
    expect(classifyCpuHeatTier(32)).toBe("high");
    expect(classifyCpuHeatTier(75)).toBe("critical");

    expect(classifyMemoryHeatTier(0.8)).toBe("none");
    expect(classifyMemoryHeatTier(3.0)).toBe("low");
    expect(classifyMemoryHeatTier(8.5)).toBe("medium");
    expect(classifyMemoryHeatTier(20)).toBe("high");
    expect(classifyMemoryHeatTier(45)).toBe("critical");

    expect(classifyDiskRateHeatTier(null)).toBe("none");
    expect(classifyDiskRateHeatTier(4 * 1024)).toBe("none");
    expect(classifyDiskRateHeatTier(128 * 1024)).toBe("low");
    expect(classifyDiskRateHeatTier(2 * 1024 * 1024)).toBe("medium");
    expect(classifyDiskRateHeatTier(20 * 1024 * 1024)).toBe("high");
    expect(classifyDiskRateHeatTier(80 * 1024 * 1024)).toBe("critical");

    expect(
      resolveProcessDiskTotalRate({ diskReadBytesPerSec: null, diskWriteBytesPerSec: null }),
    ).toBeNull();
    expect(
      resolveProcessDiskTotalRate({ diskReadBytesPerSec: 4096, diskWriteBytesPerSec: 2048 }),
    ).toBe(6144);
  });

  it("formats bytes, byte rates, frequencies, uptime D:HH:MM:SS, CPU durations and link speeds", () => {
    expect(formatBytes(null)).toBe("—");
    expect(formatBytes(0)).toBe("0 B");
    expect(formatBytes(512)).toBe("512 B");
    expect(formatBytes(16 * 1024)).toBe("16.0 KiB");
    expect(formatBytes(128.5 * 1024 ** 2)).toBe("129 MiB");
    expect(formatBytes(2.5 * 1024 ** 3)).toBe("2.50 GiB");

    expect(formatByteRate(null)).toBe("—");
    expect(formatByteRate(0)).toBe("0 B/s");
    expect(formatByteRate(1024 * 512)).toBe("512 KiB/s");
    expect(formatByteRate(12.4 * 1024 * 1024)).toBe("12.4 MiB/s");

    expect(formatPercent(null)).toBe("—");
    expect(formatPercent(0)).toBe("0.0%");
    expect(formatPercent(42.36)).toBe("42.4%");
    expect(formatPercent(100)).toBe("100%");

    expect(formatFrequencyMhz(3850)).toBe("3.85 GHz");
    expect(formatFrequencyMhz(800)).toBe("800 MHz");
    expect(formatFrequencyMhz(0)).toBe("—");

    expect(formatUptimeDhms(0)).toBe("0:00:00:00");
    expect(formatUptimeDhms(90_061)).toBe("1:01:01:01");
    expect(formatCpuDurationSeconds(14.256)).toBe("14.26 秒");
    expect(formatCpuDurationSeconds(125.4)).toBe("02:05.4");
    expect(formatCpuDurationSeconds(7384)).toBe("02:03:04");

    expect(formatIops(0)).toBe("0 IOPS");
    expect(formatIops(42.34)).toBe("42.3 IOPS");
    expect(formatLinkSpeedMbps(2500)).toBe("2.5 Gbps");
    expect(formatLinkSpeedMbps(1000)).toBe("1 Gbps");
    expect(formatLinkSpeedMbps(100)).toBe("100 Mbps");
    expect(formatLinkSpeedMbps(0)).toBe("—");
  });

  it("computes non-overlapping Windows 11 memory composition segments and non-loopback network totals", () => {
    const snap = createSampleSnapshot(1);
    const segments = buildMemoryCompositionSegments(snap.memory);
    expect(segments.map((s) => s.key)).toEqual(["used", "buffers", "cached", "free"]);

    const sumBytes = segments.reduce((acc, seg) => acc + seg.bytes, 0);
    const sumPercent = segments.reduce((acc, seg) => acc + seg.percent, 0);
    expect(sumBytes).toBe(snap.memory.totalBytes);
    expect(sumPercent).toBeCloseTo(100, 5);
    expect(segments[0]?.tooltip).toContain("使用中:");

    // Excludes 99 MiB/s loopback adapter when external active enp42s0 is UP
    const netTotals = computeTotalNetworkRates(snap.networks);
    expect(netTotals.rxBytesPerSec).toBe(snap.networks[0]?.rxBytesPerSec);
    expect(netTotals.txBytesPerSec).toBe(snap.networks[0]?.txBytesPerSec);
  });
});

describe("MistyBerry Resources", () => {
  it("distinguishes hosted apps while keeping kernel names and flags out of the display name", () => {
    expect(
      processDisplayName({
        name: "dotnet",
        commandLine: "/usr/bin/dotnet /opt/MistyBerry.Kernel.dll --urls value",
      }),
    ).toBe("MistyBerry.Kernel");
    expect(
      processDisplayName({ name: "python3", commandLine: "python3 -m http.server 8000" }),
    ).toBe("http.server");
    expect(processDisplayName({ name: "node", commandLine: "node --inspect example.js" })).toBe(
      "node",
    );
    expect(processDisplayName({ name: "kworker/0:1", commandLine: "" })).toBe("kworker/0:1");
  });

  it("filters by hardware association, including hosts without a physical adapter", () => {
    const { networks } = createSampleSnapshot(0);
    const virtual = { ...networks[0]!, name: "custom", isPhysical: false };
    expect(filterNetworks([virtual], false)).toEqual([]);
    expect(filterNetworks([...networks, virtual], false)).toEqual([networks[0]]);
    expect(filterNetworks([...networks, virtual], true)).toHaveLength(3);
    expect(computeTotalNetworkRates([networks[1]!]).txBytesPerSec).toBe(0);
    expect(computeTotalNetworkRates([virtual]).rxBytesPerSec).toBe(virtual.rxBytesPerSec);
  });

  it("keeps GPU zero values, drops unavailable channels and bounds sensor history", () => {
    const snap = createSampleSnapshot(0);
    snap.sensors = {
      temperatures: [{ id: "cpu", label: "CPU", celsius: 55 }],
      gpus: [
        {
          id: "card0",
          name: "GPU",
          driver: "amdgpu",
          utilizationPercent: 0,
          memoryUsedBytes: null,
          memoryTotalBytes: null,
          temperatureCelsius: null,
        },
      ],
    };
    let history = createTelemetryHistory();
    for (let i = 0; i < 3; i++) history = recordSnapshotTelemetry(history, snap, 2);
    expect(history.gpuUsage.card0).toEqual([0, 0]);
    expect(history.gpuTemperature.card0).toBeUndefined();
    expect(history.temperatures.cpu).toEqual([55, 55]);
    expect(recordSnapshotTelemetry(history, createSampleSnapshot(1)).gpuUsage).toEqual({});
  });

  it("builds Ladder-style smooth rolling chart windows with clip retention, continuous curves and ceiling decay", () => {
    const times = [10_000, 12_000, 68_000, 70_000];
    const primary = [800_000, 200_000, 100_000, 120_000];
    const first = buildChartWindow({
      times,
      primary,
      intervalMs: 2_000,
      dynamicCeiling: true,
      minCeiling: 64 * 1024,
    });
    expect(first.end).toBe(70_000);
    expect(first.start).toBe(70_000 - CHART_WINDOW_MS);
    expect(first.animate).toBe(false);
    expect(first.durationMs).toBe(2_000);
    // Keep curves continuous across browser tab visibility pauses instead of breaking into stubs
    expect(first.primaryData.some((d) => d.value[1] === null)).toBe(false);

    // Adaptive interval matches shared 1s / 2s / 5s SSE stream cadence for widgets
    expect(
      buildChartWindow({
        times: [10_000, 15_000],
        primary: [10, 20],
        intervalMs: 2_000,
        adaptiveInterval: true,
      }).durationMs,
    ).toBe(5_000);
    expect(
      buildChartWindow({
        times: [10_000, 11_000],
        primary: [10, 20],
        intervalMs: 2_000,
        adaptiveInterval: true,
      }).durationMs,
    ).toBe(1_000);

    const next = buildChartWindow({
      times: [...times, 72_000],
      primary: [...primary, 90_000],
      intervalMs: 2_000,
      dynamicCeiling: true,
      minCeiling: 64 * 1024,
      prior: { end: first.end, ceiling: first.ceiling },
    });
    expect(next.animate).toBe(true);
    expect(next.primaryData.map((d) => d.id)).toContain("10000");
    expect(next.ceiling).toBe(first.ceiling);

    // After the 10_000 spike scrolls out, ceiling decays smoothly instead of jumping
    const decayed = buildChartWindow({
      times: [...times, 72_000, 74_000],
      primary: [...primary, 90_000, 90_000],
      intervalMs: 2_000,
      dynamicCeiling: true,
      minCeiling: 64 * 1024,
      prior: { end: next.end, ceiling: next.ceiling },
    });
    expect(decayed.animate).toBe(true);
    expect(decayed.ceiling).toBeCloseTo(next.ceiling * 0.75, 2);

    // Large timestamp jump disables animation
    const jumped = buildChartWindow({
      times: [...times, 200_000],
      primary: [...primary, 10_000],
      intervalMs: 2_000,
      fixedMax: 100,
      prior: { end: first.end, ceiling: 100 },
    });
    expect(jumped.animate).toBe(false);

    // Smooth playhead glides continuously across slight SSE jitter and snaps cleanly on tab return
    const playhead = createPlayheadState(2_000, 100);
    ingestPlayheadSample(playhead, 10_000, 0, 2_000, true);
    expect(playhead.displayEnd).toBe(10_000);
    ingestPlayheadSample(playhead, 12_200, 2_200, 2_000, false);
    expect(playhead.displayEnd).toBe(10_000);
    expect(playhead.latestSampleAt).toBe(12_200);
    let stillMoving = true;
    for (let f = 0; f < 60; f += 1) {
      stillMoving = advancePlayhead(playhead, 16.67, 100, false, false);
    }
    expect(stillMoving).toBe(true);
    expect(playhead.displayEnd).toBeGreaterThan(10_800);
    expect(playhead.displayEnd).toBeLessThan(12_200);
    // Long tab-switch pause snaps cleanly instead of replaying stale time
    ingestPlayheadSample(playhead, 35_000, 25_000, 2_000, false);
    expect(playhead.displayEnd).toBe(35_000);

    // Monotone cubic Bezier control points stay bounded between neighboring Y coordinates
    const segments = computeMonotoneCubicSegments([
      { x: 0, y: 80 },
      { x: 100, y: 20 },
      { x: 200, y: 60 },
    ]);
    expect(segments).toHaveLength(2);
    expect(segments[0]!.cp1y).toBeGreaterThanOrEqual(20);
    expect(segments[0]!.cp1y).toBeLessThanOrEqual(80);
    expect(segments[0]!.cp2y).toBeGreaterThanOrEqual(20);
    expect(segments[0]!.cp2y).toBeLessThanOrEqual(80);
  });

  it("identifies and prioritizes Linux CPU temperature sensors while ignoring NVMe, GPU and NIC chips", () => {
    const amdSensors = [
      { id: "hwmon0/temp1", label: "r8169_0_2a00:00 · temp1", celsius: 35.5 },
      { id: "hwmon1/temp1", label: "nvme · Composite", celsius: 44.0 },
      { id: "hwmon2/temp3", label: "k10temp · Tccd1", celsius: 41.2 },
      { id: "hwmon2/temp1", label: "k10temp · Tctl", celsius: 42.5 },
      { id: "hwmon4/temp1", label: "nouveau · temp1", celsius: 37.0 },
    ];
    expect(resolveCpuTemperatureSensor(amdSensors)?.id).toBe("hwmon2/temp1");
    expect(isCpuTemperatureSensor(amdSensors[2]!)).toBe(true);
    expect(isCpuTemperatureSensor(amdSensors[3]!)).toBe(true);
    expect(isCpuTemperatureSensor(amdSensors[0]!)).toBe(false);
    expect(isCpuTemperatureSensor(amdSensors[1]!)).toBe(false);
    expect(isCpuTemperatureSensor(amdSensors[4]!)).toBe(false);
    expect(
      sortTemperatureSensors(amdSensors)
        .slice(0, 2)
        .map((s) => s.id),
    ).toEqual(["hwmon2/temp3", "hwmon2/temp1"]);

    const intelSensors = [
      { id: "hwmon1/temp2", label: "coretemp · Core 0", celsius: 48.0 },
      { id: "hwmon1/temp1", label: "coretemp · Package id 0", celsius: 50.0 },
    ];
    expect(resolveCpuTemperatureSensor(intelSensors)?.id).toBe("hwmon1/temp1");

    const armSensors = [{ id: "thermal_zone0", label: "cpu-thermal", celsius: 46.3 }];
    expect(resolveCpuTemperatureSensor(armSensors)?.id).toBe("thermal_zone0");

    const nonCpuOnly = [
      { id: "hwmon1/temp1", label: "nvme · Composite", celsius: 39.0 },
      { id: "hwmon4/temp1", label: "amdgpu · edge", celsius: 45.0 },
    ];
    expect(resolveCpuTemperatureSensor(nonCpuOnly)).toBeUndefined();
  });

  it("merges server 1Hz hardware history with newer live SSE samples without dropping in-flight ticks", () => {
    let state = createTelemetryHistory();
    const liveSnap = createSampleSnapshot(10);
    liveSnap.sampledAtUtc = new Date(1_700_000_012_000).toISOString();
    liveSnap.cpu.utilizationPercent = 42.5;
    state = recordSnapshotTelemetry(state, liveSnap, 72);

    const history = {
      nowMs: 1_700_000_011_000,
      intervalMs: 1000,
      capacitySeconds: 300,
      points: [
        {
          atMs: 1_700_000_009_000,
          cpuPercent: 10,
          cpuCores: [12, 8],
          memoryPercent: 30,
          memoryUsedBytes: 1024,
          disks: [
            { name: "nvme0n1", readBytesPerSec: 100, writeBytesPerSec: 50, activePercent: 5 },
          ],
          networks: [{ name: "enp42s0", rxBytesPerSec: 500, txBytesPerSec: 200 }],
          temperatures: [{ id: "hwmon2/temp1", celsius: 41.5 }],
          gpus: [{ id: "card0", utilizationPercent: null, temperatureCelsius: 36 }],
        },
        {
          atMs: 1_700_000_010_000,
          cpuPercent: 15,
          cpuCores: [18, 12],
          memoryPercent: 31,
          memoryUsedBytes: 2048,
          disks: [
            { name: "nvme0n1", readBytesPerSec: 200, writeBytesPerSec: 100, activePercent: 8 },
          ],
          networks: [{ name: "enp42s0", rxBytesPerSec: 800, txBytesPerSec: 300 }],
          temperatures: [{ id: "hwmon2/temp1", celsius: 42.0 }],
          gpus: [{ id: "card0", utilizationPercent: null, temperatureCelsius: 36.5 }],
        },
      ],
    };

    const merged = mergeHistoryIntoTelemetry(state, history, 72);
    expect(merged.times).toEqual([1_700_000_009_000, 1_700_000_010_000, 1_700_000_012_000]);
    expect(merged.cpuTotal).toEqual([10, 15, 42.5]);
    expect(merged.temperatures["hwmon2/temp1"]).toEqual([41.5, 42.0]);
    expect(merged.gpuTemperature.card0).toEqual([36, 36.5]);

    const widgetMerged = mergeHistoryIntoWidgetSeries(
      [1_700_000_012_000],
      { cpu: [42.5], memory: [37.5], disk: [999] },
      history,
      72,
    );
    expect(widgetMerged.times).toEqual([1_700_000_009_000, 1_700_000_010_000, 1_700_000_012_000]);
    expect(widgetMerged.history.cpu).toEqual([10, 15, 42.5]);
    expect(widgetMerged.history.disk).toEqual([150, 300, 999]);
  });
});

describe("host-monitor VxeGrid columns, sorting, filters & Sudo auto-elevation", () => {
  it("exposes expected navigation views, refresh tiers, nice presets and sortable VxeGrid columns", () => {
    expect(MONITOR_NAV_ITEMS.map((i) => i.key)).toEqual([
      "processes",
      "performance",
      "users",
      "startup",
    ]);
    expect(REFRESH_RATE_OPTIONS).toEqual([1000, 2000, 5000]);
    expect(NICE_PRIORITY_PRESETS.map((p) => p.nice)).toEqual([-10, -5, 0, 5, 15]);
    expect(clampNiceValue(-40)).toBe(-20);
    expect(clampNiceValue(99)).toBe(19);
    expect(formatNiceLabel(-10)).toBe("高 (-10)");
    expect(formatNiceLabel(0)).toBe("标准 (0)");
    expect(formatNiceLabel(15)).toBe("低 (+15)");

    const pCols = processColumns();
    expect(pCols.filter((c) => c.sortable).map((c) => c.field)).toEqual([
      "name",
      "pid",
      "cpuPercent",
      "memoryRssBytes",
      "diskReadBytesPerSec",
      "threads",
    ]);
    expect(userColumns().map((c) => c.field)).toContain("actions");
    expect(startupColumns().map((c) => c.field)).toContain("actions");

    expect(resolveProcessSortQuery({})).toEqual({ sortBy: "cpu", sortOrder: "desc" });
    expect(resolveProcessSortQuery({ sort: { field: "memoryRssBytes", order: "asc" } })).toEqual({
      sortBy: "memory",
      sortOrder: "asc",
    });
    expect(
      resolveProcessSortQuery({ sorts: [{ field: "diskReadBytesPerSec", order: "desc" }] }),
    ).toEqual({ sortBy: "disk", sortOrder: "desc" });
    expect(resolveProcessSortQuery({ sort: { field: "threads", order: "desc" } })).toEqual({
      sortBy: "threads",
      sortOrder: "desc",
    });
  });

  it("classifies Linux process states, user sorting and systemd startup items", () => {
    expect(classifyProcessState("running")).toEqual({
      label: "运行中",
      tone: "success",
      group: "running",
    });
    expect(classifyProcessState("R")).toEqual({
      label: "运行中",
      tone: "success",
      group: "running",
    });
    expect(classifyProcessState("sleeping")).toEqual({
      label: "睡眠",
      tone: "neutral",
      group: "sleeping",
    });
    expect(classifyProcessState("disk-sleep")).toEqual({
      label: "I/O 等待",
      tone: "warning",
      group: "sleeping",
    });
    expect(classifyProcessState("zombie")).toEqual({
      label: "僵尸",
      tone: "danger",
      group: "zombie",
    });

    const users: HostUserMetric[] = createSampleSnapshot(1).users;
    expect(
      sortUserMetrics(users, { sort: { field: "processCount", order: "desc" } })[0]?.username,
    ).toBe("root");
    expect(
      sortUserMetrics(users, { sort: { field: "cpuPercent", order: "desc" } })[0]?.username,
    ).toBe("hope");

    const startupList: HostStartupItem[] = [
      {
        unitName: "nginx.service",
        description: "Nginx HTTP Server",
        activeState: "active",
        subState: "running",
        unitFileState: "enabled",
        mainPid: 2100,
        memoryCurrentBytes: 24 * 1024 ** 2,
        cpuUsagePercent: 1.2,
      },
      {
        unitName: "redis.service",
        description: "Redis In-Memory Store",
        activeState: "inactive",
        subState: "dead",
        unitFileState: "disabled",
        mainPid: 0,
        memoryCurrentBytes: null,
        cpuUsagePercent: null,
      },
      {
        unitName: "systemd-udevd.service",
        description: "Rule-based Device Manager",
        activeState: "active",
        subState: "running",
        unitFileState: "static",
        mainPid: 412,
        memoryCurrentBytes: 12 * 1024 ** 2,
        cpuUsagePercent: 0.1,
      },
    ];

    expect(classifyStartupAutostart("enabled")).toMatchObject({
      isEnabled: true,
      canToggle: true,
      tone: "success",
    });
    expect(classifyStartupAutostart("disabled")).toMatchObject({
      isEnabled: false,
      canToggle: true,
      tone: "neutral",
    });
    expect(classifyStartupAutostart("static")).toMatchObject({
      isEnabled: false,
      canToggle: false,
    });
    expect(classifyStartupRuntime("active", "running").tone).toBe("success");
    expect(classifyStartupRuntime("failed", "failed").tone).toBe("danger");

    expect(filterAndSortStartupItems(startupList, "enabled", "").map((i) => i.unitName)).toEqual([
      "nginx.service",
    ]);
    expect(filterAndSortStartupItems(startupList, "disabled", "").map((i) => i.unitName)).toEqual([
      "redis.service",
    ]);
    expect(filterAndSortStartupItems(startupList, "all", "redis").map((i) => i.unitName)).toEqual([
      "redis.service",
    ]);
  });

  it("handles on-demand Sudo retry for cross-user processes and upfront Sudo for startup toggle", async () => {
    // 1) Own-user process succeeds directly without triggering Sudo dialog
    const requestNoCall = vi.fn<(reason: string) => Promise<HostSudoStatus>>();
    const ownOp = vi
      .fn<(useSudo: boolean) => Promise<{ pid: number; signal: string; ok: boolean }>>()
      .mockResolvedValue({ pid: 3001, signal: "SIGTERM", ok: true });
    const ownRes = await executeProcessActionWithAutoSudo({
      isCurrentlyElevated: () => false,
      requestElevation: requestNoCall,
      reason: "结束本人进程",
      operation: ownOp,
    });
    expect(ownRes.ok).toBe(true);
    expect(ownOp).toHaveBeenCalledWith(false);
    expect(requestNoCall).not.toHaveBeenCalled();

    // 2) Cross-user process rejects with 403 sudo_elevation_required -> auto-elevates & retries with sudo: true
    const sudoDenied = Object.assign(new Error("需要 Sudo 提权"), {
      code: "sudo_elevation_required",
      status: 403,
    });
    expect(isSudoElevationRequiredError(sudoDenied)).toBe(true);

    const elevated = createSudoStatus({ elevated: true, remainingSeconds: 600 });
    const requestElev = vi
      .fn<(reason: string) => Promise<HostSudoStatus>>()
      .mockResolvedValue(elevated);
    const onElevated = vi.fn();
    const crossOp = vi
      .fn<(useSudo: boolean) => Promise<{ pid: number; signal: string; ok: boolean }>>()
      .mockRejectedValueOnce(sudoDenied)
      .mockResolvedValueOnce({ pid: 88, signal: "SIGKILL", ok: true });

    const crossRes = await executeProcessActionWithAutoSudo({
      isCurrentlyElevated: () => false,
      requestElevation: requestElev,
      onElevated,
      reason: "强制结束 root 进程",
      operation: crossOp,
    });
    expect(crossRes).toEqual({ pid: 88, signal: "SIGKILL", ok: true });
    expect(requestElev).toHaveBeenCalledTimes(1);
    expect(onElevated).toHaveBeenCalledWith(elevated);
    expect(crossOp).toHaveBeenNthCalledWith(1, false);
    expect(crossOp).toHaveBeenNthCalledWith(2, true);

    // 3) Startup toggle requests Sudo upfront when not elevated
    const toggleOp = vi
      .fn<() => Promise<{ unitName: string; enabled: boolean; ok: boolean }>>()
      .mockResolvedValue({ unitName: "nginx.service", enabled: false, ok: true });
    const startupElev = vi
      .fn<(reason: string) => Promise<HostSudoStatus>>()
      .mockResolvedValue(elevated);
    const toggleRes = await executeStartupToggleWithAutoSudo({
      isCurrentlyElevated: () => false,
      requestElevation: startupElev,
      reason: "禁用 nginx.service 开机自启",
      operation: toggleOp,
    });
    expect(toggleRes.ok).toBe(true);
    expect(startupElev).toHaveBeenCalledTimes(1);
    expect(toggleOp).toHaveBeenCalledTimes(1);

    // 4) User cancellation detection & countdown helper
    const cancelled = Object.assign(new Error("用户取消"), { code: "USER_CANCELLED" });
    expect(isUserCancelledError(cancelled)).toBe(true);
    const baseNow = Date.parse("2026-12-20T04:00:00Z");
    expect(
      formatCountdownMmSs(
        computeSudoRemainingSeconds(
          createSudoStatus({ elevatedUntil: "2026-12-20T04:09:05Z" }),
          baseNow,
        ),
      ),
    ).toBe("09:05");
  });

  it("resolves process target directory from cwd or executablePath parent and dispatches host-ports / local-files intents", async () => {
    expect(normalizeProcessDirectory("/opt/mistyberry/runtime/")).toBe("/opt/mistyberry/runtime");
    expect(normalizeProcessDirectory("/")).toBe("/");
    expect(normalizeProcessDirectory("")).toBeNull();
    expect(extractExecutableParentDirectory("/opt/mistyberry/MistyBerry.Kernel")).toBe("/opt/mistyberry");
    expect(extractExecutableParentDirectory("/usr/sbin/nginx (deleted)")).toBe("/usr/sbin");
    expect(extractExecutableParentDirectory("/init")).toBe("/");
    expect(extractExecutableParentDirectory("/")).toBeNull();

    // Prefers cwd when available
    expect(
      resolveProcessTargetDirectory({
        cwd: "/home/hope/development/MistyBerry",
        executablePath: "/usr/bin/node",
      }),
    ).toBe("/home/hope/development/MistyBerry");

    // Falls back to executablePath / exePath parent directory when cwd is unreadable
    expect(
      resolveProcessTargetDirectory({
        cwd: null,
        executablePath: "/opt/mistyberry/host-agent/mistyberry-host-agent",
      }),
    ).toBe("/opt/mistyberry/host-agent");
    expect(resolveProcessTargetDirectory({ cwd: "", exePath: "/usr/lib/systemd/systemd" })).toBe(
      "/usr/lib/systemd",
    );

    // Kernel thread without cwd or executablePath disables directory jump
    expect(resolveProcessTargetDirectory({ cwd: null, executablePath: null })).toBeNull();
    expect(resolveProcessTargetDirectory(undefined)).toBeNull();

    expect(buildFocusProcessPortsIntent(1024)).toEqual({ intent: "focus-port", pid: 1024 });
    expect(buildRevealProcessDirectoryIntent("/opt/mistyberry")).toEqual({
      intent: "reveal-path",
      path: "/opt/mistyberry",
    });

    const openSpy = vi.fn().mockResolvedValue(undefined);
    const fakeClient = {
      window: { open: openSpy },
      permissions: { can: vi.fn() },
      sudo: { status: vi.fn(), requestElevation: vi.fn(), revoke: vi.fn() },
      hostMonitor: {
        snapshot: vi.fn(),
        processDetail: vi.fn(),
        terminateProcess: vi.fn(),
        setProcessPriority: vi.fn(),
        startupItems: vi.fn(),
        toggleStartup: vi.fn(),
      },
    } as unknown as Parameters<typeof createHostMonitorModuleApi>[0];

    const moduleApi = createHostMonitorModuleApi(fakeClient);
    await moduleApi.openProcessPorts(2048);
    expect(openSpy).toHaveBeenNthCalledWith(
      1,
      "host-ports",
      encodeAppIntent({ intent: "focus-port", pid: 2048 }),
    );

    await moduleApi.openProcessDirectory("/opt/mistyberry");
    expect(openSpy).toHaveBeenNthCalledWith(
      2,
      "local-files",
      encodeAppIntent({ intent: "reveal-path", path: "/opt/mistyberry" }),
    );
  });
});

describe("host-monitor Windows 11 Fluent UI design system & zero hardcoded color guards", () => {
  it("contains zero hardcoded hex, rgb(), rgba(), hsl(), hsla() colors and zero <h1> headers in .vue and .css files", () => {
    const uiFiles = collectFilesByExtension(resolve(moduleRoot, "src"), new Set([".vue", ".css"]));
    expect(uiFiles.length).toBeGreaterThanOrEqual(11);

    const hexColorPattern = /#[0-9a-fA-F]{3,8}\b/;
    const functionalColorPattern = /\b(?:rgba?|hsla?)\s*\(/i;
    const duplicateH1Pattern = /<h1[\s>]/i;
    const forbiddenLayoutTransitionPattern =
      /transition\s*:[^;]*\b(?:all|width|height|margin|padding|top|left|box-shadow)\b/i;

    for (const filePath of uiFiles) {
      const content = readFileSync(filePath, "utf8");
      expect(hexColorPattern.test(content), `Hardcoded hex color found in ${filePath}`).toBe(false);
      expect(
        functionalColorPattern.test(content),
        `Hardcoded rgb/hsl color found in ${filePath}`,
      ).toBe(false);
      if (filePath.endsWith(".vue")) {
        expect(duplicateH1Pattern.test(content), `Duplicate <h1> found in ${filePath}`).toBe(false);
      }
      expect(
        forbiddenLayoutTransitionPattern.test(content),
        `Forbidden layout property transition found in ${filePath}`,
      ).toBe(false);
    }

    const srcFiles = collectFilesByExtension(
      resolve(moduleRoot, "src"),
      new Set([".vue", ".ts", ".css"]),
    ).filter((filePath) => !filePath.endsWith(".test.ts"));
    const forbiddenFeedbackPattern =
      /\b(?:FeedbackToast|useToastFeedback|hm-alert-banner)\b|window\.(?:alert|confirm)\s*\(|crypto\.randomUUID|navigator\.clipboard/;
    for (const filePath of srcFiles) {
      const content = readFileSync(filePath, "utf8");
      expect(
        forbiddenFeedbackPattern.test(content),
        `Forbidden legacy feedback or unsafe API found in ${filePath}`,
      ).toBe(false);
    }
  });

  it("integrates SDK 1.2.0 useAppFeedback host tips and bilingual zh-CN / en-US translations", async () => {
    const tipSuccess = vi.fn().mockResolvedValue(undefined);
    const tipError = vi.fn().mockResolvedValue(undefined);
    const feedback = useAppFeedback({
      tip: {
        show: vi.fn(),
        info: vi.fn(),
        success: tipSuccess,
        warning: vi.fn(),
        error: tipError,
        failed: vi.fn(),
      },
      message: {
        show: vi.fn(),
        info: vi.fn(),
        success: vi.fn(),
        warning: vi.fn(),
        error: vi.fn(),
        failed: vi.fn(),
        question: vi.fn(),
        confirm: vi.fn(),
      },
    });
    await feedback.tip.success("ok");
    await feedback.notifyError(new Error("boom"), "fallback");
    expect(tipSuccess).toHaveBeenCalledWith("ok");
    expect(tipError).toHaveBeenCalledWith("boom");

    const previousLocale = desktopLocale.value;
    try {
      setDesktopLocale("en-US");
      expect(t("navProcesses")).toBe("Processes");
      expect(classifyProcessState("running").label).toBe("Running");
      setDesktopLocale("zh-CN");
      expect(t("navProcesses")).toBe("进程");
      expect(classifyProcessState("running").label).toBe("运行中");
    } finally {
      setDesktopLocale(previousLocale);
    }
  });

  it("verifies module .oxfmtrc.json, desktop-package.jsonc manifest and 32px standard .button geometry", () => {
    expect(existsSync(resolve(moduleRoot, ".oxfmtrc.json"))).toBe(true);

    const manifest = JSON.parse(
      readFileSync(resolve(moduleRoot, "desktop-package.jsonc"), "utf8"),
    ) as Record<string, unknown>;
    expect(manifest.id).toBe("host-monitor");
    expect(manifest.packageName).toBe("@mistyberry/host-monitor");
    expect(manifest.menuId).toBe("host.monitor");
    expect(manifest.name).toBe("MistyBerry Resources");
    expect(manifest.icon).toBe("mistyberry:host-monitor");
    expect(manifest.hostMonitor).toBe(true);
    expect(manifest.permissions).toEqual(["host.monitor/read"]);
    expect(manifest.optionalPermissions).toEqual(["host.monitor/manage"]);
    expect(manifest.defaultSize).toEqual({ width: 1220, height: 780 });
    expect(manifest.minSize).toEqual({ width: 920, height: 600 });

    const css = readFileSync(resolve(moduleRoot, "src/host-monitor/host-monitor.css"), "utf8");
    expect(css).toContain("min-height: 42px;");
    expect(css).toContain("min-height: 32px;");
    expect(css).toContain("padding: 0 14px;");
    expect(css).toContain("font-variant-numeric: tabular-nums;");
    expect(css).toContain("prefers-reduced-motion: reduce");
    expect(css).toContain(".hm-core-card .hm-chart-shell");
  });
});
