import { describe, expect, it, vi } from "vitest";
import { MemoryStorageService, clearAccountData, createStorageService } from "@desktop/storage";
import { useDesktopStorageCoordinator } from "./desktopStorageSync";
import type { DesktopStorageMutation, DesktopStorageSnapshot } from "./types";

describe("useDesktopStorageCoordinator", () => {
  it("hydrates the full server snapshot into local storage on login and skips forbidden keys", async () => {
    const owner = { accountId: "sync-hydrate-1", environmentId: "dev" };
    const stale = createStorageService({ ...owner, appId: "stale-app" });
    await stale.set("old", { stale: true }, { ttlMs: null });

    const snapshot: DesktopStorageSnapshot = {
      updatedAt: "2026-12-23T08:00:00.000Z",
      entries: [
        {
          appId: "__desktop__",
          key: "workspace:v1",
          value: { active: "w1" },
          revision: 3,
          expiresAt: null,
        },
        {
          appId: "__desktop__",
          key: "permissions",
          value: ["should-skip"],
          revision: 1,
          expiresAt: null,
        },
        {
          appId: "__desktop__",
          key: "mistyberry-desktop-session",
          value: { token: "should-skip" },
          revision: 1,
          expiresAt: null,
        },
        {
          appId: "builtin-lock",
          key: "lock-verifier:v1",
          value: { hash: "abc" },
          revision: 2,
          expiresAt: null,
        },
      ],
    };

    const coordinator = useDesktopStorageCoordinator({
      identity: () => owner,
      api: {
        fetchSnapshot: vi.fn().mockResolvedValue(snapshot),
        mutate: vi.fn().mockResolvedValue({ applied: 0, updatedAt: snapshot.updatedAt! }),
      },
    });

    await expect(coordinator.hydrateOnLogin(owner)).resolves.toBe(true);
    expect(coordinator.state.value).toBe("synced");

    const desktop = createStorageService({ ...owner, appId: "__desktop__" });
    const lock = createStorageService({ ...owner, appId: "builtin-lock" });
    await expect(stale.get("old")).resolves.toBeNull();
    await expect(desktop.get("workspace:v1")).resolves.toMatchObject({
      value: { active: "w1" },
    });
    await expect(desktop.get("permissions")).resolves.toBeNull();
    await expect(desktop.get("mistyberry-desktop-session")).resolves.toBeNull();
    await expect(lock.get("lock-verifier:v1")).resolves.toMatchObject({
      value: { hash: "abc" },
    });

    stale.dispose?.();
    desktop.dispose?.();
    lock.dispose?.();
    await clearAccountData(owner);
  });

  it("dual-writes mutations to local and server while skipping transient permissions cache", async () => {
    const owner = { accountId: "sync-dual-1", environmentId: "dev" };
    const calls: DesktopStorageMutation[][] = [];
    const mutate = vi.fn(async (ops: DesktopStorageMutation[]) => {
      calls.push(ops);
      return { applied: ops.length, updatedAt: "2026-12-23T08:01:00.000Z" };
    });

    const coordinator = useDesktopStorageCoordinator({
      identity: () => owner,
      api: {
        fetchSnapshot: vi.fn().mockResolvedValue({ entries: [], updatedAt: null }),
        mutate,
      },
    });

    const desktop = coordinator.createSyncedStorage("__desktop__", new MemoryStorageService());
    await desktop.set("permissions", ["a/read"], { ttlMs: 60_000 });
    await desktop.set("workspace:v1", { open: 1 }, { ttlMs: null });
    await desktop.set("workspace:v1", { open: 2 }, { ttlMs: null });
    await desktop.remove("old-key");
    await coordinator.flush();

    expect(await desktop.get("permissions")).toMatchObject({ value: ["a/read"] });
    expect(await desktop.get("workspace:v1")).toMatchObject({ value: { open: 2 } });

    const flat = calls.flat();
    expect(flat.some((op) => "key" in op && op.key === "permissions")).toBe(false);
    expect(flat).toContainEqual({
      type: "set",
      appId: "__desktop__",
      key: "workspace:v1",
      value: { open: 2 },
      expiresAt: null,
    });
    expect(flat).toContainEqual({
      type: "remove",
      appId: "__desktop__",
      key: "old-key",
    });
    expect(coordinator.state.value).toBe("synced");
  });

  it("keeps local cache usable and marks error state when login hydration fails", async () => {
    const owner = { accountId: "sync-err-1", environmentId: "dev" };
    const desktop = createStorageService({ ...owner, appId: "__desktop__" });
    await desktop.set("cached", { keep: true }, { ttlMs: null });

    const coordinator = useDesktopStorageCoordinator({
      identity: () => owner,
      api: {
        fetchSnapshot: vi.fn().mockRejectedValue(new Error("offline")),
        mutate: vi.fn(),
      },
    });

    await expect(coordinator.hydrateOnLogin(owner)).resolves.toBe(false);
    expect(coordinator.state.value).toBe("error");
    expect(coordinator.lastError.value).toContain("offline");
    await expect(desktop.get("cached")).resolves.toMatchObject({ value: { keep: true } });

    desktop.dispose?.();
    await clearAccountData(owner);
  });
});
