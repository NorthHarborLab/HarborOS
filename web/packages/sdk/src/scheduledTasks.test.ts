import { describe, expect, it, vi } from "vitest";
import { dispatchScheduledTasks } from "./scheduledTasks";
import type { DesktopScheduledTasks } from "@desktop/contracts";

function capability(): DesktopScheduledTasks {
  return {
    list: vi.fn(),
    get: vi.fn(),
    executors: vi.fn(),
    history: vi.fn(),
    createAccess: vi.fn(),
    editAccess: vi.fn(),
    create: vi.fn(),
    update: vi.fn(),
    remove: vi.fn(),
    run: vi.fn(),
    listConfiguredExecutors: vi.fn(),
    getConfiguredExecutor: vi.fn(),
    createConfiguredExecutor: vi.fn(),
    updateConfiguredExecutor: vi.fn(),
    deleteConfiguredExecutor: vi.fn(),
    secretOptions: vi.fn(),
  };
}
describe("scheduled task capability boundary", () => {
  it("requires a declared host capability", async () => {
    await expect(
      dispatchScheduledTasks("scheduledTasks.list", { query: { page: 1, pageSize: 20 } }),
    ).rejects.toMatchObject({ status: 403 });
  });
  it("passes the actual list identifier and string revision to manual execution", async () => {
    const api = capability();
    await dispatchScheduledTasks(
      "scheduledTasks.run",
      { id: "mistyberry-packages.cleanup", revision: "9007199254740993" },
      api,
    );
    expect(api.run).toHaveBeenCalledWith("mistyberry-packages.cleanup", "9007199254740993");
  });
  it("rejects paths and arbitrary internal invocation fields before the bridge", async () => {
    const api = capability();
    await expect(
      dispatchScheduledTasks("scheduledTasks.get", { id: "../internal/identity" }, api),
    ).rejects.toMatchObject({ status: 400 });
    await expect(
      dispatchScheduledTasks(
        "scheduledTasks.create",
        { input: { name: "x", methodPath: "internal/identity/register" } },
        api,
      ),
    ).rejects.toMatchObject({ status: 400 });
    expect(api.create).not.toHaveBeenCalled();
  });
  it("rejects invalid paging and missing optimistic concurrency revisions", async () => {
    const api = capability();
    await expect(
      dispatchScheduledTasks("scheduledTasks.list", { query: { page: 0, pageSize: 20 } }, api),
    ).rejects.toMatchObject({ status: 400 });
    await expect(
      dispatchScheduledTasks(
        "scheduledTasks.update",
        { id: "task", input: { enabled: false } },
        api,
      ),
    ).rejects.toMatchObject({ status: 400 });
    expect(api.update).not.toHaveBeenCalled();
  });
  it("preserves partial updates rather than supplying unauthorized defaults", async () => {
    const api = capability();
    await dispatchScheduledTasks(
      "scheduledTasks.update",
      { id: "task", input: { revision: "2", intervalSeconds: 60 } },
      api,
    );
    expect(api.update).toHaveBeenCalledWith("task", { revision: "2", intervalSeconds: 60 });
  });
  it("forwards source filters and validates configured executor operations", async () => {
    const api = capability();
    await dispatchScheduledTasks(
      "scheduledTasks.list",
      { query: { page: 1, pageSize: 20, source: "memo" } },
      api,
    );
    expect(api.list).toHaveBeenCalledWith({ page: 1, pageSize: 20, source: "memo" });
    await expect(
      dispatchScheduledTasks(
        "scheduledTasks.list",
        { query: { page: 1, pageSize: 20, source: "invalid" } },
        api,
      ),
    ).rejects.toMatchObject({ status: 400 });

    await dispatchScheduledTasks(
      "scheduledTasks.listConfiguredExecutors",
      { enabledOnly: true },
      api,
    );
    expect(api.listConfiguredExecutors).toHaveBeenCalledWith(true);

    const executorInput = {
      code: "notify.ops",
      name: "运维通知",
      kind: "notification-message" as const,
      enabled: true,
      configurationJson: '{"title":"告警","body":"检查"}',
    };
    await dispatchScheduledTasks(
      "scheduledTasks.createConfiguredExecutor",
      { input: executorInput },
      api,
    );
    expect(api.createConfiguredExecutor).toHaveBeenCalledWith(executorInput);

    await dispatchScheduledTasks(
      "scheduledTasks.updateConfiguredExecutor",
      { id: "1001", input: { ...executorInput, revision: "3" } },
      api,
    );
    expect(api.updateConfiguredExecutor).toHaveBeenCalledWith("1001", {
      ...executorInput,
      revision: "3",
    });

    await dispatchScheduledTasks("scheduledTasks.deleteConfiguredExecutor", { id: "1001" }, api);
    expect(api.deleteConfiguredExecutor).toHaveBeenCalledWith("1001");

    await dispatchScheduledTasks("scheduledTasks.secretOptions", {}, api);
    expect(api.secretOptions).toHaveBeenCalledWith();
  });
});
