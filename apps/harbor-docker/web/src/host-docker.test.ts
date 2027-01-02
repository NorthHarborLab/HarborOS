import {
  useAppFeedback,
  useAppLoading,
  type DesktopHostDockerContainerItem,
  type DesktopHostDockerStreamJob,
  type DesktopSudoStatus,
} from "@mistyberry/desktop-sdk";
import { DOCKER_SECTIONS } from "./host-docker/definitions/constants";
import { locale } from "./host-docker/i18n";
import { containerUsage } from "./host-docker/overview";
import { containerTree, projectContainers } from "./host-docker/stackProjects";
import { describe, expect, it, vi } from "vitest";
import {
  availableContainerLifecycleActions,
  detectStackOptimisticConflict,
  executeWithSudoAutoElevation,
  formatBytes,
  formatCpuPercent,
  formatMemoryUsage,
  formatPortBinding,
  formatPortBindings,
  mapColumnToContainerSortField,
  mapContainerSortFieldToColumn,
  mergeStreamJobSnapshot,
  pollDockerStreamJob,
  sortDockerContainers,
  validateImageReferenceInput,
  validateStackNameInput,
} from "./host-docker/helpers";
import {
  encodeTerminalInputFrame,
  encodeTerminalPingFrame,
  encodeTerminalResizeFrame,
  getXtermTheme,
  parseTerminalServerFrame,
} from "./host-docker/terminalProtocol";

function makeContainer(
  overrides: Partial<DesktopHostDockerContainerItem> &
    Pick<DesktopHostDockerContainerItem, "id" | "name">,
): DesktopHostDockerContainerItem {
  return {
    id: overrides.id,
    shortId: overrides.shortId ?? overrides.id.slice(0, 12),
    name: overrides.name,
    image: overrides.image ?? "nginx:stable-alpine",
    command: overrides.command ?? "",
    state: overrides.state ?? "running",
    status: overrides.status ?? "Up 2 hours",
    createdAt: overrides.createdAt ?? "2026-12-19T08:00:00Z",
    ports: overrides.ports ?? [],
    composeProject: overrides.composeProject ?? null,
    composeService: overrides.composeService ?? null,
    cpuPercent: overrides.cpuPercent !== undefined ? overrides.cpuPercent : 0,
    memoryUsageBytes:
      overrides.memoryUsageBytes !== undefined ? overrides.memoryUsageBytes : 64 * 1024 * 1024,
    memoryLimitBytes: overrides.memoryLimitBytes ?? 1024 * 1024 * 1024,
    memoryPercent: overrides.memoryPercent ?? 6.25,
    networkRxBytes: overrides.networkRxBytes ?? 1024,
    networkTxBytes: overrides.networkTxBytes ?? 2048,
    protected: overrides.protected ?? false,
  };
}

it("按项目标签精确限定关联容器，筛选不影响项目总数", () => {
  const items = [
    makeContainer({ id: "1", name: "api", composeProject: "app", composeService: "backend" }),
    makeContainer({ id: "2", name: "db", composeProject: "app", state: "exited" }),
    makeContainer({ id: "3", name: "app-old", composeProject: "app-old" }),
    makeContainer({ id: "4", name: "app", composeProject: null }),
  ];
  expect(projectContainers(items, "app", "", false)).toEqual({
    visible: items.slice(0, 2),
    total: 2,
    running: 1,
  });
  expect(projectContainers(items, "app", "BACKEND", true).visible).toEqual([items[0]]);
  expect(projectContainers(items, "app", "db", true).visible).toEqual([]);
  expect(projectContainers(items, "app", "db", false).total).toBe(2);
});

describe("host-docker formatting and container bidirectional sorting", () => {
  it("formats byte sizes, CPU percentages, and memory metrics accurately", () => {
    expect(formatBytes(null)).toBe("—");
    expect(formatBytes(-5)).toBe("—");
    expect(formatBytes(0)).toBe("0 B");
    expect(formatBytes(512)).toBe("512 B");
    expect(formatBytes(1536)).toBe("1.50 KB");
    expect(formatBytes(256 * 1024 * 1024)).toBe("256 MB");
    expect(formatBytes(12.4 * 1024 ** 3)).toBe("12.4 GB");

    expect(formatCpuPercent(null)).toBe("—");
    expect(formatCpuPercent(0)).toBe("0.00%");
    expect(formatCpuPercent(37.456)).toBe("37.46%");
    expect(formatCpuPercent(142.84)).toBe("142.8%");

    expect(formatMemoryUsage(null)).toEqual({ primary: "—", secondary: "" });
    expect(formatMemoryUsage(128 * 1024 * 1024, 2 * 1024 ** 3, 6.25)).toEqual({
      primary: "128 MB",
      secondary: "/ 2.00 GB (6.3%)",
    });
  });

  it("maps VxeGrid column names and sorts containers bidirectionally by CPU, memory, state, name, and created", () => {
    expect(mapColumnToContainerSortField("cpuPercent")).toBe("cpu");
    expect(mapColumnToContainerSortField("memoryUsageBytes")).toBe("memory");
    expect(mapColumnToContainerSortField("createdAt")).toBe("created");
    expect(mapColumnToContainerSortField("unknown")).toBeNull();
    expect(mapContainerSortFieldToColumn("cpu")).toBe("cpuPercent");
    expect(mapContainerSortFieldToColumn("memory")).toBe("memoryUsageBytes");

    const containers = [
      makeContainer({
        id: "c1",
        name: "worker-2",
        state: "running",
        cpuPercent: 18.5,
        memoryUsageBytes: 512 * 1024 * 1024,
        createdAt: "2026-12-19T10:00:00Z",
      }),
      makeContainer({
        id: "c2",
        name: "worker-10",
        state: "exited",
        cpuPercent: null,
        memoryUsageBytes: null,
        createdAt: "2026-12-19T06:00:00Z",
      }),
      makeContainer({
        id: "c3",
        name: "api-gateway",
        state: "running",
        cpuPercent: 84.2,
        memoryUsageBytes: 128 * 1024 * 1024,
        createdAt: "2026-12-19T12:00:00Z",
      }),
      makeContainer({
        id: "c4",
        name: "cache-redis",
        state: "paused",
        cpuPercent: 0.4,
        memoryUsageBytes: 64 * 1024 * 1024,
        createdAt: "2026-12-19T09:00:00Z",
      }),
    ];

    expect(sortDockerContainers(containers, "cpu", "desc").map((c) => c.name)).toEqual([
      "api-gateway",
      "worker-2",
      "cache-redis",
      "worker-10",
    ]);

    expect(sortDockerContainers(containers, "cpu", "asc").map((c) => c.name)).toEqual([
      "cache-redis",
      "worker-2",
      "api-gateway",
      "worker-10",
    ]);

    expect(sortDockerContainers(containers, "memory", "desc").map((c) => c.name)).toEqual([
      "worker-2",
      "api-gateway",
      "cache-redis",
      "worker-10",
    ]);

    expect(sortDockerContainers(containers, "memory", "asc").map((c) => c.name)).toEqual([
      "cache-redis",
      "api-gateway",
      "worker-2",
      "worker-10",
    ]);

    expect(sortDockerContainers(containers, "name", "asc").map((c) => c.name)).toEqual([
      "api-gateway",
      "cache-redis",
      "worker-2",
      "worker-10",
    ]);

    expect(sortDockerContainers(containers, "state", "asc").map((c) => c.name)).toEqual([
      "api-gateway",
      "worker-2",
      "cache-redis",
      "worker-10",
    ]);

    expect(sortDockerContainers(containers, "created", "desc").map((c) => c.name)).toEqual([
      "api-gateway",
      "worker-2",
      "cache-redis",
      "worker-10",
    ]);
  });

  it("derives available container lifecycle actions from container runtime state", () => {
    expect(
      availableContainerLifecycleActions(makeContainer({ id: "a", name: "a", state: "running" })),
    ).toEqual(["stop", "restart"]);
    expect(
      availableContainerLifecycleActions(makeContainer({ id: "b", name: "b", state: "paused" })),
    ).toEqual(["unpause", "stop", "restart"]);
    expect(
      availableContainerLifecycleActions(makeContainer({ id: "c", name: "c", state: "exited" })),
    ).toEqual(["start", "restart"]);
  });
});

describe("host-docker port binding display", () => {
  it("formats IPv4/IPv6 wildcard, localhost-bound, UDP, and unmapped ports with deduplication", () => {
    expect(
      formatPortBinding({ ip: "0.0.0.0", publicPort: 8080, privatePort: 80, protocol: "tcp" }),
    ).toBe("8080→80");
    expect(
      formatPortBinding({
        ip: "127.0.0.1",
        publicPort: 5432,
        privatePort: 5432,
        protocol: "tcp",
      }),
    ).toBe("127.0.0.1:5432→5432");
    expect(formatPortBinding({ ip: null, publicPort: 53, privatePort: 53, protocol: "udp" })).toBe(
      "53→53/udp",
    );
    expect(
      formatPortBinding({ ip: null, publicPort: null, privatePort: 6379, protocol: "tcp" }),
    ).toBe("6379");

    const summary = formatPortBindings(
      [
        { ip: "0.0.0.0", publicPort: 8080, privatePort: 80, protocol: "tcp" },
        { ip: "::", publicPort: 8080, privatePort: 80, protocol: "tcp" },
        { ip: "127.0.0.1", publicPort: 9090, privatePort: 9090, protocol: "tcp" },
        { ip: null, publicPort: null, privatePort: 9093, protocol: "udp" },
      ],
      2,
    );
    expect(summary).toEqual({
      visible: ["8080→80", "127.0.0.1:9090→9090"],
      overflowCount: 1,
      fullText: "8080→80, 127.0.0.1:9090→9090, 9093/udp",
    });
    expect(formatPortBindings([])).toEqual({ visible: [], overflowCount: 0, fullText: "—" });
  });
});

describe("host-docker Compose optimistic version check and input validation", () => {
  it("detects concurrent external edits to compose.yaml or .env", () => {
    const baseline = {
      updatedAt: "2026-12-19T18:00:00Z",
      content: "services:\n  web:\n    image: nginx:alpine\n",
      envContent: "PORT=8080",
    };
    expect(detectStackOptimisticConflict(baseline, { ...baseline })).toBe(false);
    expect(
      detectStackOptimisticConflict(baseline, {
        ...baseline,
        updatedAt: "2026-12-19T18:05:00Z",
      }),
    ).toBe(true);
    expect(
      detectStackOptimisticConflict(baseline, {
        ...baseline,
        content: "services:\n  web:\n    image: caddy:alpine\n",
      }),
    ).toBe(true);
  });

  it("rejects unsafe stack names and image references", () => {
    expect(validateStackNameInput("monitoring_stack-1")).toBeNull();
    expect(validateStackNameInput("")).toBeTruthy();
    expect(validateStackNameInput("../escape")).toBeTruthy();
    expect(validateStackNameInput("-flag")).toBeTruthy();

    expect(validateImageReferenceInput("ghcr.io/org/service:1.4.2")).toBeNull();
    expect(validateImageReferenceInput("nginx:alpine --privileged")).toBeTruthy();
    expect(validateImageReferenceInput("-bad:tag")).toBeTruthy();
  });
});

describe("host-docker Compose and image streaming job log polling", () => {
  it("incrementally polls afterSeq, deduplicates log lines, and stops on terminal status", async () => {
    const initial: DesktopHostDockerStreamJob = {
      jobId: "19001",
      target: "webapp",
      action: "up",
      status: "running",
      startedAt: "2026-12-19T19:00:00Z",
      completedAt: null,
      exitCode: null,
      errorMessage: null,
      nextSeq: 2,
      logs: [
        { seq: 1, timestamp: "2026-12-19T19:00:00Z", stream: "stdout", line: "Network created" },
        { seq: 2, timestamp: "2026-12-19T19:00:01Z", stream: "stdout", line: "Container starting" },
      ],
    };

    const fetchNext = vi
      .fn<(jobId: string, afterSeq: number) => Promise<DesktopHostDockerStreamJob>>()
      .mockResolvedValueOnce({
        ...initial,
        status: "running",
        nextSeq: 3,
        logs: [
          {
            seq: 2,
            timestamp: "2026-12-19T19:00:01Z",
            stream: "stdout",
            line: "Container starting",
          },
          { seq: 3, timestamp: "2026-12-19T19:00:02Z", stream: "stderr", line: "Pulling layer" },
        ],
      })
      .mockResolvedValueOnce({
        ...initial,
        status: "succeeded",
        completedAt: "2026-12-19T19:00:03Z",
        exitCode: 0,
        nextSeq: 4,
        logs: [
          {
            seq: 4,
            timestamp: "2026-12-19T19:00:03Z",
            stream: "stdout",
            line: "Container healthy",
          },
        ],
      });

    const updates: number[] = [];
    const finalState = await pollDockerStreamJob({
      initial,
      sourceKind: "stack",
      title: "Compose up -d",
      fetchNext,
      sleep: () => Promise.resolve(),
      onUpdate: (state) => {
        updates.push(state.logs.length);
      },
    });

    expect(fetchNext).toHaveBeenCalledTimes(2);
    expect(fetchNext).toHaveBeenNthCalledWith(1, "19001", 2);
    expect(fetchNext).toHaveBeenNthCalledWith(2, "19001", 3);
    expect(updates).toEqual([2, 3, 4]);
    expect(finalState.status).toBe("succeeded");
    expect(finalState.exitCode).toBe(0);
    expect(finalState.logs.map((l) => l.seq)).toEqual([1, 2, 3, 4]);
  });

  it("merges out-of-order log sequences deterministically", () => {
    const merged = mergeStreamJobSnapshot(
      {
        sourceKind: "image",
        jobId: "2001",
        title: "Pull redis",
        target: "redis:7-alpine",
        action: "pull",
        status: "running",
        startedAt: "2026-12-19T19:10:00Z",
        completedAt: null,
        exitCode: null,
        errorMessage: null,
        nextSeq: 2,
        logs: [{ seq: 2, timestamp: "", stream: "stdout", line: "second" }],
      },
      {
        jobId: "2001",
        target: "redis:7-alpine",
        action: "pull",
        status: "failed",
        startedAt: "2026-12-19T19:10:00Z",
        completedAt: "2026-12-19T19:10:05Z",
        exitCode: 1,
        errorMessage: "manifest unknown",
        nextSeq: 3,
        logs: [
          { seq: 1, timestamp: "", stream: "stdout", line: "first" },
          { seq: 3, timestamp: "", stream: "stderr", line: "manifest unknown" },
        ],
      },
    );

    expect(merged.logs.map((l) => l.line)).toEqual(["first", "second", "manifest unknown"]);
    expect(merged.status).toBe("failed");
    expect(merged.errorMessage).toBe("manifest unknown");
  });
});

describe("host-docker interactive exec WebSocket terminal frame protocol", () => {
  it("encodes client input, clamped resize, and ping JSON frames", () => {
    expect(JSON.parse(encodeTerminalInputFrame("ls -la\r"))).toEqual({
      type: "input",
      data: "ls -la\r",
    });
    expect(JSON.parse(encodeTerminalResizeFrame(142.8, 38.2))).toEqual({
      type: "resize",
      cols: 142,
      rows: 38,
    });
    expect(JSON.parse(encodeTerminalResizeFrame(2, 9999))).toEqual({
      type: "resize",
      cols: 10,
      rows: 500,
    });
    expect(JSON.parse(encodeTerminalPingFrame(1700000000))).toEqual({
      type: "ping",
      timestamp: 1700000000,
    });
  });

  it("parses server ready, output, exit, error, and pong frames while rejecting malformed payloads", () => {
    expect(
      parseTerminalServerFrame(
        JSON.stringify({
          type: "ready",
          cols: 120,
          rows: 32,
          shell: "/bin/sh",
          title: "docker:a1",
        }),
      ),
    ).toEqual({
      type: "ready",
      cols: 120,
      rows: 32,
      shell: "/bin/sh",
      title: "docker:a1",
    });

    expect(
      parseTerminalServerFrame(
        JSON.stringify({ type: "output", data: "\u001b[32mOK\u001b[0m\r\n" }),
      ),
    ).toEqual({
      type: "output",
      data: "\u001b[32mOK\u001b[0m\r\n",
    });

    expect(parseTerminalServerFrame(JSON.stringify({ type: "exit", exitCode: 130 }))).toEqual({
      type: "exit",
      exitCode: 130,
    });

    expect(
      parseTerminalServerFrame(
        JSON.stringify({ type: "error", code: "pty_open_failed", message: "executable not found" }),
      ),
    ).toEqual({
      type: "error",
      code: "pty_open_failed",
      message: "executable not found",
    });

    expect(parseTerminalServerFrame(JSON.stringify({ type: "pong", timestamp: 42 }))).toEqual({
      type: "pong",
      timestamp: 42,
    });

    expect(parseTerminalServerFrame("not-json")).toBeNull();
    expect(parseTerminalServerFrame(JSON.stringify({ type: "output", data: 123 }))).toBeNull();
    expect(parseTerminalServerFrame(JSON.stringify({ type: "unknown" }))).toBeNull();
  });

  it("returns distinct Windows 11 light and Neutral Dark Mica xterm themes", () => {
    const light = getXtermTheme("light");
    const dark = getXtermTheme("dark");
    expect(light.background).toBe("#F9F9F9");
    expect(dark.background).toBe("#1C1C1C");
    expect(light).not.toBe(dark);
  });
});

describe("host-docker Sudo auto-elevation helper", () => {
  const sampleElevatedStatus: DesktopSudoStatus = {
    allowSudo: true,
    isSuperAdmin: true,
    elevated: true,
    elevatedUntil: "2026-12-20T01:00:00Z",
    remainingSeconds: 300,
    requireMfa: false,
    hostAgentConnected: true,
  };

  it("elevates upfront when not elevated and seamlessly retries on 403 sudo_elevation_required", async () => {
    const requestElevation = vi.fn().mockResolvedValue(sampleElevatedStatus);
    const op1 = vi.fn().mockResolvedValue("started");

    const res1 = await executeWithSudoAutoElevation({
      isCurrentlyElevated: () => false,
      requestElevation,
      reason: "启动容器",
      operation: op1,
    });
    expect(res1).toBe("started");
    expect(requestElevation).toHaveBeenCalledTimes(1);
    expect(op1).toHaveBeenCalledTimes(1);

    const expiredError = Object.assign(new Error("需要先完成 Sudo 提权验证"), {
      code: "sudo_elevation_required",
      status: 403,
    });
    const op2 = vi.fn().mockRejectedValueOnce(expiredError).mockResolvedValueOnce("retried-ok");
    const res2 = await executeWithSudoAutoElevation({
      isCurrentlyElevated: () => true,
      requestElevation,
      reason: "删除镜像",
      operation: op2,
    });
    expect(res2).toBe("retried-ok");
    expect(requestElevation).toHaveBeenCalledTimes(2);
    expect(op2).toHaveBeenCalledTimes(2);
  });
});

describe("容器树与资源采样", () => {
  const items = [
    makeContainer({ id: "1", name: "api", composeProject: "app", cpuPercent: 3.2 }),
    makeContainer({ id: "2", name: "db", composeProject: "app", state: "exited", cpuPercent: 100 }),
    makeContainer({ id: "3", name: "other", composeProject: "app-old", state: "exited" }),
    makeContainer({ id: "4", name: "app", cpuPercent: 1.8 }),
  ];
  it("展开与折叠不改变匹配成员，并保留同名独立容器", () => {
    const tree = containerTree(items, [], "", false, new Map([["app", false]]));
    expect(tree.ids).toEqual(["1", "2", "3", "4"]);
    expect(tree.result.map((row) => row.id)).toEqual(["project:app", "project:app-old", "4"]);
    expect(containerTree(items, [], "OTHER", false, new Map()).result.map((row) => row.id)).toEqual(
      ["project:app-old", "3"],
    );
  });
  it("仅选中筛选匹配的成员并保留完整项目统计", () => {
    const tree = containerTree(items, [], "app", true, new Map());
    expect(tree.result[0]).toMatchObject({ ids: ["1"], running: 1, total: 2 });
    expect(tree.ids).toEqual(["1", "4"]);
  });
  it("只汇总运行中的容器，缺少采样不当成零", () => {
    expect(containerUsage(items)).toEqual({ cpu: 5, memory: 128 * 1024 * 1024 });
    expect(
      containerUsage([...items, makeContainer({ id: "5", name: "x", cpuPercent: null })]).cpu,
    ).toBeNull();
    expect(containerUsage([]).cpu).toBe(0);
    expect(containerUsage().memory).toBeNull();
  });
});

describe("AppSidebarLayout 导航配置与宿主级反馈加载集成", () => {
  it("为全部 7 个侧边导航分区提供语义化 lucide:* 图标与中英双语文案", () => {
    expect(DOCKER_SECTIONS.map((item) => [item.id, item.icon])).toEqual([
      ["overview", "lucide:layout-dashboard"],
      ["stacks", "lucide:layers"],
      ["containers", "lucide:box"],
      ["images", "lucide:hard-drive"],
      ["registry", "lucide:globe"],
      ["networks-volumes", "lucide:network"],
      ["logs", "lucide:scroll-text"],
    ]);

    expect(DOCKER_SECTIONS.map((item) => item.label)).toEqual([
      "总览",
      "项目",
      "容器",
      "映像",
      "镜像仓库",
      "网络",
      "日志",
    ]);

    try {
      locale.value = "en-US";
      expect(DOCKER_SECTIONS.map((item) => item.label)).toEqual([
        "Overview",
        "Projects",
        "Containers",
        "Image",
        "Registry",
        "Networks",
        "Logs",
      ]);
    } finally {
      locale.value = "zh-CN";
    }
  });

  it("通过 useAppFeedback 与 useAppLoading 转发宿主级提示并执行防闪烁引用计数", async () => {
    const tipError = vi.fn().mockResolvedValue(undefined);
    const tipSuccess = vi.fn().mockResolvedValue(undefined);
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

    await feedback.tip.success("已开启短时 Sudo 管理员提权");
    await feedback.notifyError(new Error("Docker 引擎不可用"), "读取失败");
    expect(tipSuccess).toHaveBeenCalledWith("已开启短时 Sudo 管理员提权");
    expect(tipError).toHaveBeenCalledWith("Docker 引擎不可用");

    const loading = useAppLoading({ delayMs: 100 });
    expect(loading.isLoading.value).toBe(false);
    const result = await loading.withLoading(async () => {
      expect(loading.isLoading.value).toBe(true);
      return 42;
    });
    expect(result).toBe(42);
    expect(loading.isLoading.value).toBe(false);
    expect(loading.visible.value).toBe(false);
  });
});
