import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { acquireStorageWorker, storageWorkerStats } from "./worker-pool";
import {
  createStorageService,
  clearAccountData,
  exportAccountData,
  mergeAccountData,
} from "./worker-client";

class FakeWorker {
  static instances: FakeWorker[] = [];
  onmessage: ((event: { data: unknown }) => void) | null = null;
  onerror: (() => void) | null = null;
  onmessageerror: (() => void) | null = null;
  messages: Array<{ id: number; identity: { appId: string } }> = [];
  terminate = vi.fn();
  postMessage = vi.fn((message: { id: number; identity: { appId: string } }) =>
    this.messages.push(message),
  );
  constructor() {
    FakeWorker.instances.push(this);
  }
  respond(id: number, result: unknown) {
    this.onmessage?.({ data: { id, ok: true, result } });
  }
}
const identity = { accountId: "account", environmentId: "test", appId: "a" };
beforeEach(() => {
  FakeWorker.instances = [];
  vi.stubGlobal("Worker", FakeWorker);
  vi.useFakeTimers();
});
afterEach(() => {
  expect(storageWorkerStats()).toEqual({ workers: 0, leases: 0, pending: 0 });
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

it("shares SQLite across modules while binding requests to each namespace; last release terminates it", async () => {
  const a = acquireStorageWorker(identity),
    b = acquireStorageWorker({ ...identity, appId: "b" });
  const worker = FakeWorker.instances[0]!;
  expect(FakeWorker.instances).toHaveLength(1);
  const first = a.call("get", ["draft"]),
    second = b.call("get", ["draft"]);
  const rejected = expect(first).rejects.toThrow("disposed");
  expect(worker.messages.map((m) => m.identity.appId)).toEqual(["a", "b"]);
  a.dispose();
  a.dispose();
  await rejected;
  expect(worker.terminate).not.toHaveBeenCalled();
  worker.respond(worker.messages[0]!.id, "late a");
  worker.respond(worker.messages[1]!.id, "b only");
  await expect(second).resolves.toBe("b only");
  b.dispose();
  expect(worker.terminate).toHaveBeenCalledTimes(1);
  expect(worker.onmessage).toBeNull();
  expect(vi.getTimerCount()).toBe(0);
});

it("isolates accounts and environments and recreates a worker after last close", () => {
  const leases = [
    identity,
    { ...identity, accountId: "other" },
    { ...identity, environmentId: "other" },
  ].map(acquireStorageWorker);
  expect(storageWorkerStats().workers).toBe(3);
  leases.forEach((lease) => lease.dispose());
  const next = acquireStorageWorker(identity);
  expect(FakeWorker.instances).toHaveLength(4);
  next.dispose();
});

it("bounds pending requests and clears timers on errors and disposal", async () => {
  const lease = acquireStorageWorker(identity),
    worker = FakeWorker.instances[0]!;
  worker.postMessage.mockImplementationOnce(() => {
    throw new Error("clone failed");
  });
  await expect(lease.call("set")).rejects.toThrow("clone failed");
  expect(vi.getTimerCount()).toBe(0);
  const requests = Array.from({ length: 256 }, () => lease.call("status").catch((error) => error));
  await expect(lease.call("status")).rejects.toThrow("Too many");
  worker.onerror?.();
  expect(
    (await Promise.all(requests)).every(
      (error) => (error as { code: string }).code === "STORAGE_UNAVAILABLE",
    ),
  ).toBe(true);
  expect(vi.getTimerCount()).toBe(0);
  lease.dispose();
});

it("does not resurrect a fallback subscription when closed during worker initialization", async () => {
  vi.stubGlobal("crossOriginIsolated", true);
  vi.stubGlobal("navigator", { storage: { getDirectory() {} } });
  const channels: Array<{ close: ReturnType<typeof vi.fn>; onmessage: unknown }> = [];
  vi.stubGlobal(
    "BroadcastChannel",
    class {
      onmessage = null;
      close = vi.fn();
      constructor() {
        channels.push(this);
      }
    },
  );
  const storage = createStorageService(identity);
  storage.dispose?.();
  await expect(storage.status()).rejects.toThrow("disposed");
  expect(channels).toHaveLength(2);
  expect(
    channels.every(
      (channel) => channel.close.mock.calls.length === 1 && channel.onmessage === null,
    ),
  ).toBe(true);
  expect(vi.getTimerCount()).toBe(0);
});

it("fallback close unsubscribes without deleting data and rejects use after disposal", async () => {
  vi.stubGlobal("crossOriginIsolated", false);
  const a = createStorageService(identity),
    b = createStorageService(identity),
    listener = vi.fn();
  a.onChange?.(listener);
  await a.set("memo", "keep", { ttlMs: null });
  a.dispose?.();
  await b.set("next", "value");
  expect(listener).toHaveBeenCalledTimes(1);
  await expect(a.get("memo")).rejects.toThrow("disposed");
  await expect(b.get("memo")).resolves.toMatchObject({ value: "keep" });
  await clearAccountData(identity);
  b.dispose?.();
});

it("caps total fallback JSON data across modules and releases quota on clear", async () => {
  vi.stubGlobal("crossOriginIsolated", false);
  const services = Array.from({ length: 4 }, (_, i) =>
    createStorageService({ ...identity, appId: `budget-${i}` }),
  );
  const value = "x".repeat(256 * 1024 - 2);
  for (const service of services)
    for (let i = 0; i < 32; i++) await service.set(`key-${i}`, value, { ttlMs: null });
  await expect(services[0]!.set("overflow", "x")).rejects.toMatchObject({ code: "QUOTA_EXCEEDED" });
  await expect(services[0]!.get("overflow")).resolves.toBeNull();
  const listener = vi.fn();
  services[0]!.onChange?.(listener);
  await expect(
    mergeAccountData(identity, [
      { appId: "budget-0", key: "key-0", type: "remove", expectedRevision: 1 },
      { appId: "budget-1", key: "overflow", type: "set", value, expectedRevision: null },
      { appId: "budget-2", key: "overflow", type: "set", value, expectedRevision: null },
    ]),
  ).rejects.toMatchObject({ code: "QUOTA_EXCEEDED" });
  expect(listener).not.toHaveBeenCalled();
  await expect(services[0]!.get("key-0")).resolves.toMatchObject({ revision: 1 });
  await expect(services[1]!.get("overflow")).resolves.toBeNull();
  // An addition may precede a removal when the final combined size still fits.
  await mergeAccountData(identity, [
    { appId: "budget-0", key: "moved", type: "set", value, expectedRevision: null },
    { appId: "budget-1", key: "key-0", type: "remove", expectedRevision: 1 },
  ]);
  await expect(services[0]!.get("moved")).resolves.toMatchObject({ revision: 1 });
  await expect(services[1]!.get("key-0")).resolves.toBeNull();
  await services[1]!.clear();
  await expect(services[0]!.set("overflow", "x")).resolves.toMatchObject({ revision: 1 });
  await clearAccountData(identity);
  services.forEach((service) => service.dispose?.());
});

it("restores memory snapshots into existing and unopened namespaces with account isolation", async () => {
  vi.stubGlobal("crossOriginIsolated", false);
  const desktop = createStorageService({ ...identity, appId: "__desktop__" });
  const listener = vi.fn();
  desktop.onChange?.(listener);
  const layout = { version: 1, entries: [{ id: "calendar", cell: { col: 7, row: 3 } }] };
  await desktop.set("permissions", { temporary: true });
  await mergeAccountData(identity, [
    {
      appId: "__desktop__",
      key: "desktop-layout:v1",
      type: "set",
      value: layout,
      expectedRevision: null,
    },
    {
      appId: "builtin-memos",
      key: "memo:one",
      type: "set",
      value: { title: "恢复的备忘" },
      expectedRevision: null,
    },
  ]);
  await expect(desktop.get("desktop-layout:v1")).resolves.toMatchObject({
    value: layout,
    expiresAt: null,
  });
  expect(listener).toHaveBeenCalledWith({ key: "desktop-layout:v1", source: "local" });
  const memos = createStorageService({ ...identity, appId: "builtin-memos" });
  await expect(memos.get("memo:one")).resolves.toMatchObject({ value: { title: "恢复的备忘" } });
  const snapshot = await exportAccountData(identity);
  expect(snapshot).toHaveLength(2);
  expect(snapshot.map((entry) => entry.key).sort()).toEqual(["desktop-layout:v1", "memo:one"]);
  await expect(exportAccountData({ ...identity, accountId: "other" })).resolves.toEqual([]);
  await expect(exportAccountData({ ...identity, environmentId: "other" })).resolves.toEqual([]);
  await expect(desktop.status()).resolves.toMatchObject({ persistent: false });
  await clearAccountData(identity);
  desktop.dispose?.();
  memos.dispose?.();
});

it("rolls back the entire memory restore on a later conflict, invalid item or duplicate", async () => {
  vi.stubGlobal("crossOriginIsolated", false);
  const a = createStorageService(identity),
    b = createStorageService({ ...identity, appId: "b" });
  await a.set("layout", "original", { ttlMs: null });
  await b.set("memo", "original", { ttlMs: null });
  const listener = vi.fn();
  a.onChange?.(listener);
  const first = {
    appId: "a",
    key: "layout",
    type: "set" as const,
    value: "changed",
    expectedRevision: 1,
  };
  for (const [last, code] of [
    [{ appId: "b", key: "memo", type: "remove" as const, expectedRevision: 99 }, "CONFLICT"],
    [
      {
        appId: "b",
        key: "memo",
        type: "set" as const,
        value: "x".repeat(256 * 1024),
        expectedRevision: 1,
      },
      "QUOTA_EXCEEDED",
    ],
    [first, "INVALID_ARGUMENT"],
  ] as const) {
    await expect(mergeAccountData(identity, [first, last])).rejects.toMatchObject({ code });
    await expect(a.get("layout")).resolves.toMatchObject({ value: "original", revision: 1 });
    await expect(b.get("memo")).resolves.toMatchObject({ value: "original", revision: 1 });
  }
  expect(listener).not.toHaveBeenCalled();
  await clearAccountData(identity);
  a.dispose?.();
  b.dispose?.();
});

it("exports, restores and clears the active memory backend after SQLite initialization fails", async () => {
  const owner = { ...identity, accountId: "failed-initialization" };
  vi.stubGlobal("crossOriginIsolated", true);
  vi.stubGlobal("navigator", { storage: { getDirectory() {} } });
  vi.stubGlobal(
    "BroadcastChannel",
    class {
      close() {}
    },
  );
  const desktop = createStorageService({ ...owner, appId: "__desktop__" });
  const restoring = mergeAccountData(owner, [
    {
      appId: "__desktop__",
      key: "desktop-layout:v1",
      type: "set",
      value: "restored",
      expectedRevision: null,
    },
  ]);
  FakeWorker.instances[0]!.onerror?.();
  await restoring;
  await expect(desktop.status()).resolves.toMatchObject({ persistent: false, backend: "memory" });
  await expect(desktop.get("desktop-layout:v1")).resolves.toMatchObject({ value: "restored" });
  const later = createStorageService(owner);
  await later.set("view-settings", { size: 20 }, { ttlMs: null });
  expect((await exportAccountData(owner)).map((entry) => entry.key).sort()).toEqual([
    "desktop-layout:v1",
    "view-settings",
  ]);
  expect(FakeWorker.instances).toHaveLength(1);
  await clearAccountData(owner);
  await expect(exportAccountData(owner)).resolves.toEqual([]);
  desktop.dispose?.();
  later.dispose?.();
});
