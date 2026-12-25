import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { StorageService, StorageValue } from "@desktop/contracts";
import { createCommonServices } from "./service";
import { emptyLayout } from "../desktop/layout";

function memoryStorage(): StorageService {
  const values = new Map<string, StorageValue>();
  return {
    async get<T>(key: string) {
      return (values.get(key) as StorageValue<T> | undefined) ?? null;
    },
    async set(key, value) {
      const revision = (values.get(key)?.revision ?? 0) + 1;
      values.set(key, { value, revision, expiresAt: null });
      return { revision };
    },
    async remove(key) {
      return values.delete(key);
    },
    async list<T>({ prefix = "" } = {}) {
      return {
        items: [...values]
          .filter(([key]) => key.startsWith(prefix))
          .map(([key, value]) => ({ key, ...(value as StorageValue<T>) })),
        cursor: null,
      };
    },
    async batch() {},
    async clear() {
      values.clear();
    },
    async status() {
      return { persistent: true, backend: "opfs-sqlite", usedBytes: 10, quotaBytes: 100 };
    },
  };
}

describe("common desktop services", () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it("persists reminders, emits them once and enforces source ownership", async () => {
    vi.setSystemTime(new Date("2026-10-13T02:00:00Z"));
    const storage = memoryStorage();
    const fired: Array<{ id: string; openParams?: Record<string, unknown> }> = [];
    const service = createCommonServices({
      storage: () => storage,
      environmentId: () => "test",
      desktopVersion: () => "1",
      apps: () => [],
      windows: [],
      layout: emptyLayout,
      updateLayout() {},
      async open() {
        return undefined;
      },
      async close() {
        return true;
      },
      reorder() {},
      async confirm() {
        return true;
      },
      emitReminder: (value) => fired.push(value),
      emitInvalidation() {},
      storageStatus: () => null,
    });
    await service.initialize();
    const reminder = await service.reminderApi("alpha").schedule({
      title: "交班",
      dueAt: "2026-10-13T02:00:05Z",
      openParams: { source: "handover" },
    });
    await expect(service.reminderApi("beta").dismiss(reminder.id)).rejects.toMatchObject({
      code: "NOT_FOUND",
    });
    vi.setSystemTime(new Date("2026-10-13T02:00:06Z"));
    await service.processDue();
    await service.processDue();
    expect(fired.map((value) => value.id)).toEqual([reminder.id]);
    expect(() => structuredClone(fired[0])).not.toThrow();
    expect((await service.reminderApi("alpha").list())[0]?.status).toBe("fired");
    service.reset();
  });

  it("normalizes data invalidations and stores named workspace snapshots", async () => {
    const storage = memoryStorage();
    const invalidations: string[] = [];
    const service = createCommonServices({
      storage: () => storage,
      environmentId: () => "test",
      desktopVersion: () => "1",
      apps: () => [],
      windows: [],
      layout: emptyLayout,
      updateLayout() {},
      async open() {
        return undefined;
      },
      async close() {
        return true;
      },
      reorder() {},
      async confirm() {
        return true;
      },
      emitReminder() {},
      emitInvalidation: (value) => invalidations.push(value.resource),
      storageStatus: () => null,
    });
    service.publish("Configuration.Parameters", "laboratory");
    expect(invalidations).toEqual(["configuration.parameters"]);
    const saved = await service.workspaces.save(" 日常运营 ");
    expect(saved).toMatchObject({ name: "日常运营", windowCount: 0 });
    await expect(service.workspaces.save("日常运营")).rejects.toMatchObject({ code: "CONFLICT" });
    expect(await service.workspaces.list()).toHaveLength(1);
    service.reset();
  });
});
