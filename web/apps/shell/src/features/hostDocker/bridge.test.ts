import type { AppManifest } from "@desktop/core";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type * as AuthApi from "../auth/api";
import { request } from "../auth/api";
import { canUseHostDocker, createHostDockerBridge } from "./bridge";

vi.mock("../auth/api", async (importOriginal) => ({
  ...(await importOriginal<typeof AuthApi>()),
  request: vi.fn(),
}));

const read = "host.docker/read";
const manage = "host.docker/manage";

const app: AppManifest = {
  id: "host-docker",
  name: "容器与编排",
  description: "管理宿主机 Docker 容器与 Compose 编排",
  icon: "Container",
  version: "1.0.0",
  entryUrl: "http://10.99.0.5:8081/packages/host-docker/1.0.0/index.html",
  protocolVersion: 1,
  permissions: [read],
  optionalPermissions: [manage],
  hostDocker: true,
  defaultSize: { width: 1240, height: 780 },
  minSize: { width: 860, height: 540 },
};

beforeEach(() => vi.resetAllMocks());

describe("hostDocker shell bridge", () => {
  it("enforces hostDocker capability, resolves container exec wsUrl, and routes all Docker endpoints", async () => {
    expect(canUseHostDocker(app, app, [read], read)).toBe(true);
    expect(canUseHostDocker(app, app, [read], manage)).toBe(true);
    expect(canUseHostDocker(app, app, [read, manage], manage)).toBe(true);

    const signal = new AbortController().signal;
    let allowManage = false;
    const bridge = createHostDockerBridge({
      signal,
      origin: () => "https://mistyberry.internal:8443",
      active: () => true,
      can: (p) => p === read || (allowManage && p === manage),
    });

    await expect(bridge.containerAction("c1", { action: "restart" })).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
    await expect(bridge.createExecTicket("c1")).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });

    vi.mocked(request).mockImplementation(async (path, options, parser) => {
      if (path === "/api/host/docker/overview") {
        return parser!(
          JSON.stringify({
            hostAgentConnected: true,
            available: true,
            canManage: true,
            serverVersion: "27.4.1",
            apiVersion: "1.47",
            operatingSystem: "Ubuntu 24.04.1 LTS",
            architecture: "x86_64",
            storageDriver: "overlay2",
            containersTotal: 3,
            containersRunning: 2,
            containersPaused: 0,
            containersStopped: 1,
            imagesCount: 8,
          }),
        ) as never;
      }
      if (path.startsWith("/api/host/docker/containers?")) {
        return parser!(
          JSON.stringify({
            items: [
              {
                id: "98f123456789abcdef",
                name: "mistyberry-redis",
                image: "redis:7-alpine",
                state: "running",
                status: "Up 3 hours",
                cpuPercent: 0.45,
                memoryUsageBytes: 12_582_912,
                ports: [{ ip: "127.0.0.1", privatePort: 6379, publicPort: 6379, protocol: "tcp" }],
              },
            ],
            total: 1,
          }),
        ) as never;
      }
      if (path === "/api/host/docker/containers/98f123456789/logs?tail=50") {
        return parser!(
          JSON.stringify({
            containerId: "98f123456789",
            items: [{ timestamp: "2026-12-19T12:00:00Z", stream: "stdout", message: "Ready" }],
          }),
        ) as never;
      }
      if (
        path === "/api/host/docker/containers/98f123456789/exec-ticket" &&
        options?.method === "POST"
      ) {
        return parser!(
          JSON.stringify({
            ticket: "v1_exec_1",
            wsPath: "/api/host/terminal/ws/v1_exec_1",
            expiresAt: "2026-12-19T12:01:00Z",
            targetKind: "docker-exec",
          }),
        ) as never;
      }
      if (
        path === "/api/host/docker/containers/98f123456789/action" &&
        options?.method === "POST"
      ) {
        return parser!(
          JSON.stringify({ id: "98f123456789", action: "restart", succeeded: true }),
        ) as never;
      }
      if (path === "/api/host/docker/stacks" && options?.method === "GET") {
        return parser!(
          JSON.stringify([
            { name: "cache", directory: "/opt/stacks/cache", runningServices: 1, totalServices: 1 },
          ]),
        ) as never;
      }
      if (path === "/api/host/docker/stacks/cache" && options?.method === "PUT") {
        return parser!(
          JSON.stringify({
            name: "cache",
            content: "services:\n  redis:\n    image: redis:7-alpine\n",
          }),
        ) as never;
      }
      if (path === "/api/host/docker/prune" && options?.method === "POST") {
        expect(options.body).toBe('{"target":"images"}');
        return parser!(
          JSON.stringify({ target: "images", reclaimedBytes: 104857600, deletedCount: 2 }),
        ) as never;
      }
      if (path === "/api/host/docker/networks") {
        return parser!(
          JSON.stringify([{ id: "net1234567890", name: "bridge", driver: "bridge" }]),
        ) as never;
      }
      if (path === "/api/host/docker/volumes") {
        return parser!(JSON.stringify([{ name: "redis-data", driver: "local" }])) as never;
      }
      throw new Error(`Unexpected request: ${options?.method} ${path}`);
    });

    const overview = await bridge.overview();
    expect(overview.serverVersion).toBe("27.4.1");

    const containers = await bridge.containers({ all: true, sortBy: "memory", sortOrder: "desc" });
    expect(containers.items[0]?.shortId).toBe("98f123456789");

    const logs = await bridge.containerLogs("98f123456789", { tail: 50 });
    expect(logs.items[0]?.message).toBe("Ready");

    const stacks = await bridge.stacks();
    expect(stacks[0]?.name).toBe("cache");
    expect((await bridge.networks())[0]?.name).toBe("bridge");
    expect((await bridge.volumes())[0]?.name).toBe("redis-data");

    allowManage = true;
    const execTicket = await bridge.createExecTicket("98f123456789", { shell: "/bin/sh" });
    expect(execTicket.wsUrl).toBe("wss://mistyberry.internal:8443/api/host/terminal/ws/v1_exec_1");

    const actionResult = await bridge.containerAction("98f123456789", { action: "restart" });
    expect(actionResult.succeeded).toBe(true);

    const saved = await bridge.saveStack("cache", {
      content: "services:\n  redis:\n    image: redis:7-alpine\n",
    });
    expect(saved.name).toBe("cache");

    const pruned = await bridge.prune("images");
    expect(pruned.reclaimedBytes).toBe(104857600);
  });
});
