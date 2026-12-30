import type { DesktopHostMonitor } from "@desktop/contracts";
import { describe, expect, it, vi } from "vitest";
import { dispatchHostMonitor } from "./hostMonitor";
import { createHostMonitorClient } from "./hostMonitorClient";

function service(): DesktopHostMonitor {
  return {
    snapshot: vi.fn(),
    history: vi.fn(),
    processDetail: vi.fn(),
    terminateProcess: vi.fn(),
    setProcessPriority: vi.fn(),
    startupItems: vi.fn(),
    toggleStartup: vi.fn(),
  };
}

describe("hostMonitor iframe protocol", () => {
  it("forwards typed snapshot, processDetail, terminateProcess, setProcessPriority, startupItems and toggleStartup calls", async () => {
    const capability = service();
    const client = createHostMonitorClient(
      async (method, params) => (await dispatchHostMonitor(method, params, capability)) as never,
    );

    await client.snapshot();
    expect(capability.snapshot).toHaveBeenLastCalledWith();

    await client.history?.();
    expect(capability.history).toHaveBeenLastCalledWith();
    await client.history?.(70);
    expect(capability.history).toHaveBeenLastCalledWith(70);

    await client.snapshot({
      search: "dotnet",
      user: "hope",
      state: "running",
      sortBy: "cpu",
      sortOrder: "desc",
      limit: 300,
    });
    expect(capability.snapshot).toHaveBeenLastCalledWith({
      search: "dotnet",
      user: "hope",
      state: "running",
      sortBy: "cpu",
      sortOrder: "desc",
      limit: 300,
    });

    await client.processDetail(1842);
    expect(capability.processDetail).toHaveBeenCalledExactlyOnceWith(1842);

    await client.terminateProcess(2048);
    expect(capability.terminateProcess).toHaveBeenLastCalledWith(2048);

    await client.terminateProcess(2048, { force: true, sudo: true });
    expect(capability.terminateProcess).toHaveBeenLastCalledWith(2048, {
      force: true,
      sudo: true,
    });

    await client.setProcessPriority(2048, { nice: -10, sudo: true });
    expect(capability.setProcessPriority).toHaveBeenCalledExactlyOnceWith(2048, {
      nice: -10,
      sudo: true,
    });

    await client.startupItems();
    expect(capability.startupItems).toHaveBeenCalledOnce();

    await client.toggleStartup("postgresql@16-main.service", { enabled: false });
    expect(capability.toggleStartup).toHaveBeenCalledExactlyOnceWith("postgresql@16-main.service", {
      enabled: false,
    });
  });

  it("rejects invalid PIDs, out-of-range nice values, path traversal unit names and unknown parameters", async () => {
    const capability = service();
    for (const [method, params] of [
      ["hostMonitor.snapshot", { query: { sortBy: "invalid" } }],
      ["hostMonitor.snapshot", { query: { sortOrder: "up" } }],
      ["hostMonitor.snapshot", { query: { limit: 0 } }],
      ["hostMonitor.snapshot", { query: { limit: 5001 } }],
      ["hostMonitor.snapshot", { query: { user: "../root" } }],
      ["hostMonitor.snapshot", { extra: true }],
      ["hostMonitor.history", { seconds: 5 }],
      ["hostMonitor.history", { seconds: 301 }],
      ["hostMonitor.history", { extra: true }],
      ["hostMonitor.processDetail", { pid: 0 }],
      ["hostMonitor.processDetail", { pid: -1 }],
      ["hostMonitor.processDetail", { pid: 1.5 }],
      ["hostMonitor.terminateProcess", { pid: 100, input: { force: "yes" } }],
      ["hostMonitor.terminateProcess", { pid: 100, input: { signal: "SIGKILL" } }],
      ["hostMonitor.setProcessPriority", { pid: 100 }],
      ["hostMonitor.setProcessPriority", { pid: 100, input: { nice: -21 } }],
      ["hostMonitor.setProcessPriority", { pid: 100, input: { nice: 20 } }],
      ["hostMonitor.startupItems", { extra: true }],
      ["hostMonitor.toggleStartup", { unitName: "../sshd.service", input: { enabled: true } }],
      ["hostMonitor.toggleStartup", { unitName: "nginx", input: { enabled: true } }],
      ["hostMonitor.toggleStartup", { unitName: "nginx.socket", input: { enabled: true } }],
      ["hostMonitor.toggleStartup", { unitName: "nginx.service", input: { enabled: "true" } }],
      ["hostMonitor.exec", { cmd: "kill -9 1" }],
    ] as const) {
      await expect(dispatchHostMonitor(method as never, params, capability)).rejects.toMatchObject({
        code: "INVALID_ARGUMENT",
        status: 400,
      });
    }
    for (const fn of Object.values(capability)) expect(fn).not.toHaveBeenCalled();
  });

  it("fails closed when hostMonitor capability is not bound", async () => {
    await expect(dispatchHostMonitor("hostMonitor.snapshot", {}, undefined)).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
  });
});
