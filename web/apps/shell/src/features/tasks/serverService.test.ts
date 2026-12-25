import { describe, expect, it, vi } from "vitest";
import { MemoryStorageService } from "@desktop/storage";
import type { ServerTaskProvider, UnifiedTask } from "./models";
import { createServerTaskService } from "./serverService";

function task(
  id: string,
  status: UnifiedTask["status"] = "succeeded",
  resource: UnifiedTask["resource"] = "ai.job",
): UnifiedTask {
  return {
    id: `${resource}:${id}`,
    businessId: id,
    resource,
    sourceAppId: null,
    sourceLabel: "AI 任务",
    title: id,
    detail: null,
    status,
    rawStatus: status,
    statusLabel: status,
    statusReadable: true,
    progress: null,
    error: null,
    cancellationRequested: false,
    createdAt: "2026-10-15T00:00:00Z",
    updatedAt: "2026-10-15T00:00:00Z",
    completedAt: status === "running" ? null : "2026-10-15T00:01:00Z",
    canCancel: status === "running",
    canDownload: status === "succeeded",
    canOpen: true,
    details: [],
  };
}

function deferred<T>(): { promise: Promise<T>; resolve(value: T): void } {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((done) => (resolve = done));
  return { promise, resolve };
}

function provider(): ServerTaskProvider {
  return {
    resource: "ai.job",
    permission: "ai.job/read",
    list: vi.fn(async (offset, limit, view) => {
      const total = view === "active" ? 101 : 150;
      const count = Math.min(limit, total - offset);
      return {
        total,
        items: Array.from({ length: count }, (_, index) =>
          task(`${view}-${offset + index}`, view === "active" ? "running" : "succeeded"),
        ),
      };
    }),
    detail: vi.fn(async (id) => task(id)),
  };
}

describe("server task service", () => {
  it("loads every active page and lazily advances real history pages", async () => {
    const current = provider();
    const service = createServerTaskService({
      storage: new MemoryStorageService(),
      providers: [current],
      permissions: () => ["ai.job/read"],
    });

    await service.refresh();
    expect(current.list).toHaveBeenCalledWith(0, 100, "active");
    expect(current.list).toHaveBeenCalledWith(100, 100, "active");
    expect(current.list).toHaveBeenCalledWith(0, 100, "history");
    expect(service.items().filter((item) => item.status === "running")).toHaveLength(101);
    expect(service.items().filter((item) => item.status === "succeeded")).toHaveLength(100);
    expect(service.hasMoreHistory()).toBe(true);

    await service.loadMoreHistory();
    expect(current.list).toHaveBeenCalledWith(100, 100, "history");
    expect(service.items().filter((item) => item.status === "succeeded")).toHaveLength(150);
    expect(service.hasMoreHistory()).toBe(false);
  });

  it("keeps a snapshot on transient failure but clears it before a permission refresh", async () => {
    const current = provider();
    const service = createServerTaskService({
      storage: new MemoryStorageService(),
      providers: [current],
      permissions: () => ["ai.job/read"],
    });
    await service.refresh();
    const snapshot = service.items();
    vi.mocked(current.list).mockRejectedValueOnce(
      Object.assign(new Error("offline"), { status: 503 }),
    );
    await expect(service.refresh()).rejects.toThrow("offline");
    expect(service.items()).toEqual(snapshot);

    vi.mocked(current.list).mockRejectedValue(Object.assign(new Error("denied"), { status: 403 }));
    await expect(service.permissionsChanged()).rejects.toThrow("denied");
    expect(service.items()).toEqual([]);
  });

  it("never hides a task whose projected status is inaccessible", async () => {
    const current = provider();
    vi.mocked(current.list).mockImplementation(async (_offset, _limit, view) => ({
      total: view === "active" ? 1 : 0,
      items: view === "active" ? [{ ...task("restricted", "unknown"), statusReadable: false }] : [],
    }));
    const service = createServerTaskService({
      storage: new MemoryStorageService(),
      providers: [current],
      permissions: () => ["ai.job/read"],
    });
    await service.refresh();
    await expect(service.hide(["ai.job:restricted"])).rejects.toThrow(
      "只有状态可见的已结束服务器任务可以清理",
    );
    expect(service.items()).toHaveLength(1);
  });

  it("deduplicates a task that moves between active and history pages", async () => {
    const current = provider();
    vi.mocked(current.list).mockImplementation(async (_offset, _limit, view) => ({
      total: 1,
      items: [task("moving", view === "active" ? "running" : "succeeded")],
    }));
    const service = createServerTaskService({
      storage: new MemoryStorageService(),
      providers: [current],
      permissions: () => ["ai.job/read"],
    });

    await service.refresh();

    expect(service.items()).toHaveLength(1);
    expect(service.items()[0]).toMatchObject({ businessId: "moving", status: "running" });
  });

  it("keeps unrelated provider refreshes when full and scoped refreshes overlap", async () => {
    type Page = { items: UnifiedTask[]; total: number };
    type Pending = { view: "active" | "history"; resolve(value: Page): void };
    const pending = new Map<UnifiedTask["resource"], Pending[]>();
    const createControlledProvider = (
      resource: "ai.job" | "audit.event-export" | "audit.system-export",
      permission: string,
    ): ServerTaskProvider => ({
      resource,
      permission,
      list: vi.fn((_offset, _limit, view) => {
        const request = deferred<Page>();
        const requests = pending.get(resource) ?? [];
        requests.push({ view, resolve: request.resolve });
        pending.set(resource, requests);
        return request.promise;
      }),
      detail: vi.fn(async (id) => task(id, "succeeded", resource)),
    });
    const providers = [
      createControlledProvider("ai.job", "ai.job/read"),
      createControlledProvider("audit.event-export", "audit.event/export"),
      createControlledProvider("audit.system-export", "audit.system/export"),
    ];
    const service = createServerTaskService({
      storage: new MemoryStorageService(),
      providers,
      permissions: () => providers.map((item) => item.permission),
    });

    const initial = service.refresh();
    await vi.waitFor(() => expect([...pending.values()].flat()).toHaveLength(6));
    const aiRefresh = service.refresh("ai.job");
    const auditRefresh = service.refresh("audit.event-export");
    await vi.waitFor(() => expect([...pending.values()].flat()).toHaveLength(10));

    for (const resource of ["ai.job", "audit.event-export"] as const) {
      const requests = pending.get(resource)!;
      requests[2]!.resolve({
        items: [task(`${resource}-new-active`, "running", resource)],
        total: 1,
      });
      requests[3]!.resolve({
        items: [task(`${resource}-new-history`, "succeeded", resource)],
        total: 1,
      });
    }
    await Promise.all([aiRefresh, auditRefresh]);

    for (const resource of ["ai.job", "audit.event-export"] as const) {
      const requests = pending.get(resource)!;
      requests[0]!.resolve({
        items: [task(`${resource}-old-active`, "running", resource)],
        total: 1,
      });
      requests[1]!.resolve({
        items: [task(`${resource}-old-history`, "succeeded", resource)],
        total: 1,
      });
    }
    const systemRequests = pending.get("audit.system-export")!;
    systemRequests[0]!.resolve({
      items: [task("system-active", "running", "audit.system-export")],
      total: 1,
    });
    systemRequests[1]!.resolve({
      items: [task("system-history", "succeeded", "audit.system-export")],
      total: 1,
    });
    await initial;

    expect(service.items().map((item) => item.businessId)).toEqual(
      expect.arrayContaining([
        "ai.job-new-active",
        "ai.job-new-history",
        "audit.event-export-new-active",
        "audit.event-export-new-history",
        "system-active",
        "system-history",
      ]),
    );
    expect(service.items().some((item) => item.businessId.includes("old"))).toBe(false);
  });

  it("does not restore an obsolete history page after a provider refresh", async () => {
    const current = provider();
    const service = createServerTaskService({
      storage: new MemoryStorageService(),
      providers: [current],
      permissions: () => ["ai.job/read"],
    });
    await service.refresh();

    const oldPage = deferred<{ items: UnifiedTask[]; total: number }>();
    vi.mocked(current.list).mockImplementation(async (offset, _limit, view) => {
      if (view === "history" && offset === 100) return oldPage.promise;
      if (view === "active") return { items: [], total: 0 };
      return { items: [task("fresh-history")], total: 1 };
    });
    const loading = service.loadMoreHistory();
    await vi.waitFor(() => expect(current.list).toHaveBeenCalledWith(100, 100, "history"));
    await service.refresh("ai.job");
    oldPage.resolve({ items: [task("obsolete-history")], total: 150 });
    await loading;

    expect(service.items().map((item) => item.businessId)).toEqual(["fresh-history"]);
    expect(service.hasMoreHistory()).toBe(false);
  });
});
