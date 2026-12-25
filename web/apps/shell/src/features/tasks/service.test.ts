import { describe, expect, it, vi } from "vitest";
import type { StorageService } from "@desktop/contracts";
import { MemoryStorageService } from "@desktop/storage";
import { createDesktopTaskService } from "./service";

function setup(storage: StorageService = new MemoryStorageService()) {
  const openApp = vi.fn(async () => undefined);
  const service = createDesktopTaskService({ storage, openApp });
  return { service, openApp };
}

describe("desktop task service", () => {
  it("binds mutations to the creating app instance", async () => {
    const { service } = setup();
    const owner = service.forSource("reports", "window-1");
    const task = await owner.create({ title: "导出报表" });

    await expect(
      service.forSource("reports", "window-2").update(task.id, { progress: 20 }),
    ).rejects.toMatchObject({ code: "FORBIDDEN", status: 403 });
    await expect(service.forSource("files", "window-1").fail(task.id, "no")).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
    const other = service.forSource("files", "window-2");
    const otherTask = await other.create({ title: "上传文件" });
    expect((await owner.list()).items.map((item) => item.id)).not.toContain(otherTask.id);
    expect((await other.list()).items.map((item) => item.id)).not.toContain(task.id);
  });

  it("allows a reopened source app to open its history but rejects another app", async () => {
    const { service, openApp } = setup();
    const previous = service.forSource("reports", "old-window");
    const task = await previous.create({ title: "历史导出" });
    await previous.complete(task.id);

    await expect(service.forSource("reports", "new-window").open(task.id)).resolves.toBeUndefined();
    expect(openApp).toHaveBeenCalledWith("reports", { taskId: task.id });
    await expect(service.forSource("files", "new-window").open(task.id)).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
  });

  it("persists history and safely reopens a retry in its source app", async () => {
    const storage = new MemoryStorageService();
    const first = setup(storage);
    const tasks = first.service.forSource("reports", "window-1");
    const task = await tasks.create({ title: "导出报表", retryable: true });
    await tasks.fail(task.id, "网络已断开", true);

    const second = setup(storage);
    expect((await second.service.list()).items[0]).toMatchObject({
      id: task.id,
      sourceAppId: "reports",
      status: "failed",
      error: "网络已断开",
    });
    await second.service.open(task.id);
    expect(second.openApp).toHaveBeenCalledWith("reports", {
      taskId: task.id,
      retryTask: true,
    });
  });

  it("interrupts only tasks owned by a closed instance", async () => {
    const { service } = setup();
    const first = await service.forSource("reports", "window-1").create({ title: "甲" });
    const second = await service.forSource("reports", "window-2").create({ title: "乙" });

    await service.interruptInstance("window-1");
    const rows = (await service.list()).items;
    expect(rows.find((task) => task.id === first.id)?.status).toBe("interrupted");
    expect(rows.find((task) => task.id === second.id)?.status).toBe("running");
  });

  it("routes cancellation only to a registered running background operation", async () => {
    const { service } = setup();
    const task = await service.forSource("files", "window-1").create({ title: "上传文件" });
    const cancel = vi.fn();
    const unregister = service.registerCancellation(task.id, cancel);

    await service.cancel(task.id);
    expect(cancel).toHaveBeenCalledOnce();
    unregister();
    await expect(service.cancel(task.id)).rejects.toMatchObject({ code: "CONFLICT", status: 409 });
  });

  it("forwards cancellation only to the owner of an opted-in module task", async () => {
    const { service } = setup();
    const cancel = vi.fn();
    const owner = service.forSource("local-files", "window-1", cancel);
    const upload = await owner.create({ title: "上传文件", cancellable: true });
    const copy = await owner.create({ title: "复制文件" });
    expect((await service.list()).items.find((row) => row.id === upload.id)?.cancellable).toBe(
      true,
    );
    await expect(service.cancel(copy.id)).rejects.toMatchObject({ code: "CONFLICT" });
    await service.cancel(upload.id);
    expect(cancel).toHaveBeenCalledWith(upload.id);
    await owner.fail(upload.id, "上传已取消");
    expect((await service.list()).items.every((row) => !row.cancellable)).toBe(true);
  });

  it("recovers running records left by a refreshed shell", async () => {
    const storage = new MemoryStorageService();
    const first = setup(storage);
    const task = await first.service.forSource("reports", "old-window").create({ title: "导出" });

    const recovered = setup(storage);
    expect(
      (await recovered.service.list()).items.find((item) => item.id === task.id),
    ).toMatchObject({
      status: "interrupted",
      error: "桌面会话已刷新，任务中断",
    });
  });

  it("denies result access after source app permission is revoked", async () => {
    const storage = new MemoryStorageService();
    const service = createDesktopTaskService({
      storage,
      openApp: vi.fn(async () => undefined),
      canOpenApp: () => false,
    });
    const tasks = service.forSource("reports", "window-1");
    const task = await tasks.create({ title: "导出" });
    await tasks.complete(task.id);
    await expect(service.open(task.id)).rejects.toMatchObject({ code: "FORBIDDEN", status: 403 });
  });

  it("paginates persisted history without dropping records", async () => {
    const storage = new MemoryStorageService();
    await storage.batch(
      Array.from({ length: 105 }, (_, index) => ({
        type: "set" as const,
        key: `desktop-task:seed-${String(index).padStart(3, "0")}`,
        ttlMs: null,
        value: {
          id: `seed-${index}`,
          sourceAppId: "reports",
          ownerInstanceId: "closed-window",
          title: `任务 ${index}`,
          detail: null,
          status: "completed",
          progress: 100,
          error: null,
          retryable: false,
          createdAt: new Date(Date.UTC(2026, 9, 13, 0, 0, index)).toISOString(),
          updatedAt: new Date(Date.UTC(2026, 9, 13, 0, 0, index)).toISOString(),
          completedAt: new Date(Date.UTC(2026, 9, 13, 0, 0, index)).toISOString(),
          result: null,
        },
      })),
    );
    const { service } = setup(storage);
    const first = await service.list({ limit: 60 });
    const second = await service.list({ cursor: first.cursor!, limit: 60 });
    expect(first.items).toHaveLength(60);
    expect(second.items).toHaveLength(45);
    expect(new Set([...first.items, ...second.items].map((task) => task.id)).size).toBe(105);
  });

  it("keeps oversized results as completed history without claiming a retained download", async () => {
    const { service } = setup();
    const tasks = service.forSource("reports", "window-1");
    const task = await tasks.create({ title: "大型导出" });
    await tasks.complete(task.id, {
      bytes: new Uint8Array(4 * 1024 * 1024 + 1),
      fileName: "large.csv",
      mediaType: "text/csv",
    });
    expect((await service.list()).items[0]).toMatchObject({
      status: "completed",
      result: { available: false },
    });
  });

  it("retains multi-chunk results through StorageService", async () => {
    const { service } = setup();
    const tasks = service.forSource("reports", "window-1");
    const task = await tasks.create({ title: "分块导出" });
    await tasks.complete(task.id, {
      bytes: new Uint8Array(300 * 1024),
      fileName: "report.csv",
      mediaType: "text/csv",
    });
    expect((await service.list()).items[0]).toMatchObject({
      status: "completed",
      result: { available: true, size: 300 * 1024 },
    });
  });

  it("cleans individual history and retained chunks while preserving active tasks and unrelated data", async () => {
    const storage = new MemoryStorageService();
    await storage.set("unrelated", "keep");
    const { service } = setup(storage);
    const tasks = service.forSource("reports", "window-1");
    const finished = await tasks.create({ title: "导出" });
    await tasks.complete(finished.id, {
      bytes: new Uint8Array(300 * 1024),
      fileName: "report.csv",
    });
    const failed = await tasks.create({ title: "失败" });
    await tasks.fail(failed.id, "网络错误");
    const running = await tasks.create({ title: "进行中" });

    await expect(service.clearHistory([running.id])).rejects.toMatchObject({ code: "CONFLICT" });
    await service.clearHistory([finished.id]);
    expect((await storage.list({ prefix: `desktop-task-result:${finished.id}:` })).items).toEqual(
      [],
    );
    expect((await service.list()).items.map((task) => task.id)).toEqual(
      expect.arrayContaining([failed.id, running.id]),
    );
    await service.clearHistory();
    expect((await service.list()).items).toMatchObject([{ id: running.id, status: "running" }]);
    expect((await storage.get("unrelated"))?.value).toBe("keep");
    await tasks.update(running.id, { progress: 75 });
    await tasks.complete(running.id);
    await service.clearHistory();
    expect((await service.list()).items).toEqual([]);
    expect((await setup(storage).service.list()).items).toEqual([]);
  });

  it("keeps a record and its chunks together when cleanup storage fails", async () => {
    const storage = new MemoryStorageService();
    const { service } = setup(storage);
    const tasks = service.forSource("reports", "window-1");
    const task = await tasks.create({ title: "导出" });
    await tasks.complete(task.id, { bytes: new Uint8Array(100), fileName: "report.csv" });
    const batch = vi.spyOn(storage, "batch").mockRejectedValueOnce(new Error("存储不可用"));
    await expect(service.clearHistory()).rejects.toThrow("存储不可用");
    expect((await service.list()).items[0]?.id).toBe(task.id);
    expect((await storage.list({ prefix: `desktop-task-result:${task.id}:` })).items).toHaveLength(
      1,
    );
    batch.mockRestore();
  });
});
