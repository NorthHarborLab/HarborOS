import { effectScope, nextTick, ref } from "vue";
import { beforeEach, describe, expect, it } from "vitest";
import { MemoryStorageService } from "@desktop/storage";
import { useScreenLock, type ScreenLock } from "./useScreenLock";

class MemorySessionStorage implements Storage {
  private values = new Map<string, string>();
  get length() {
    return this.values.size;
  }
  clear() {
    this.values.clear();
  }
  getItem(key: string) {
    return this.values.get(key) ?? null;
  }
  key(index: number) {
    return [...this.values.keys()][index] ?? null;
  }
  removeItem(key: string) {
    this.values.delete(key);
  }
  setItem(key: string, value: string) {
    this.values.set(key, value);
  }
}

function createLock(
  accountId = "account-a",
  environmentId = "production",
  store = new MemoryStorageService(),
) {
  const identity = ref<{ accountId: string; environmentId: string }>();
  identity.value = { accountId, environmentId };
  const scope = effectScope();
  const lock = scope.run(() =>
    useScreenLock({ identity: () => identity.value, storage: () => store }),
  ) as ScreenLock;
  return { identity, store, lock, stop: () => scope.stop() };
}

beforeEach(() => {
  Object.defineProperty(globalThis, "sessionStorage", {
    configurable: true,
    value: new MemorySessionStorage(),
  });
});

describe("useScreenLock", () => {
  it("stores only a salted verifier in synced storage and keeps active lock state per tab", async () => {
    const first = createLock();
    await first.lock.requestLock();
    expect(first.lock.setupOpen.value).toBe(true);
    await first.lock.configureAndLock("correct-horse");
    expect(first.lock.locked.value).toBe(true);
    expect(first.lock.hasPassword.value).toBe(true);

    const stored = await first.store.get<Record<string, unknown>>("lock-verifier:v1");
    expect(stored).not.toBeNull();
    expect(JSON.stringify(stored?.value)).not.toContain("correct-horse");
    expect(stored?.value.algorithm).toBe("PBKDF2-SHA-256");
    expect(stored?.value.iterations).toBeGreaterThanOrEqual(100_000);
    expect(atob(String(stored?.value.salt))).toHaveLength(16);

    // Same-tab refresh keeps locked state.
    const sameTab = createLock("account-a", "production", first.store);
    await nextTick();
    expect(sameTab.lock.locked.value).toBe(true);

    // Fresh login in a new tab enters unlocked with hasPassword = true.
    sessionStorage.clear();
    const newLogin = createLock("account-a", "production", first.store);
    await newLogin.lock.reloadVerifier();
    expect(newLogin.lock.locked.value).toBe(false);
    expect(newLogin.lock.hasPassword.value).toBe(true);

    await newLogin.lock.requestLock();
    expect(newLogin.lock.locked.value).toBe(true);
    expect(newLogin.lock.setupOpen.value).toBe(false);

    first.stop();
    sameTab.stop();
    newLogin.stop();
  });

  it("verifies old password when changing lock password", async () => {
    const { lock, stop } = createLock();
    await lock.configureAndLock("initial-pass");
    await expect(lock.unlock("initial-pass")).resolves.toBe(true);

    await lock.openConfigure();
    expect(lock.setupMode.value).toBe("change");
    await expect(lock.savePassword("updated-pass", "wrong-old")).resolves.toBe(false);
    expect(lock.error.value).toContain("当前锁屏密码不正确");

    await expect(lock.savePassword("updated-pass", "initial-pass")).resolves.toBe(true);
    expect(lock.locked.value).toBe(false);
    await lock.requestLock();
    await expect(lock.unlock("initial-pass")).resolves.toBe(false);
    await expect(lock.unlock("updated-pass")).resolves.toBe(true);
    stop();
  });

  it("fails closed when the persisted verifier is tampered with", async () => {
    const first = createLock();
    await first.lock.configureAndLock("valid-password");
    await first.store.set("lock-verifier:v1", { version: 1, verifier: "changed" }, { ttlMs: null });

    await expect(first.lock.unlock("valid-password")).resolves.toBe(false);
    expect(first.lock.locked.value).toBe(true);
    expect(first.lock.error.value).toContain("已损坏");
    first.stop();
  });

  it("clears the tab lock flag on logout without wiping the persisted verifier", async () => {
    const { identity, store, lock, stop } = createLock();
    await lock.configureAndLock("temporary-password");
    expect(sessionStorage.length).toBe(1);
    identity.value = undefined;
    await nextTick();

    lock.reset();
    expect(sessionStorage.length).toBe(0);
    expect(lock.locked.value).toBe(false);
    await expect(store.get("lock-verifier:v1")).resolves.not.toBeNull();
    stop();
  });
});
