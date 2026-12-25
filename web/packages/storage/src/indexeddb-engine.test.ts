import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  clearAccountData,
  createStorageService,
  exportAccountData,
  mergeAccountData,
  replaceAccountData,
  resetAccountStorage,
  resetIndexedDbAccount,
  StorageError,
  type StorageIdentity,
} from "./index";

interface FakeRecord {
  namespace: string;
  key: string;
  json: string;
  revision: number;
  expiresAt: number | null;
  bytes: number;
}

class FakeRequest<T> {
  result!: T;
  error: DOMException | null = null;
  onsuccess: ((event: Event) => void) | null = null;
  onerror: ((event: Event) => void) | null = null;
  onupgradeneeded: ((event: Event) => void) | null = null;
  onblocked: ((event: Event) => void) | null = null;

  succeed(value: T): void {
    this.result = value;
    queueMicrotask(() => this.onsuccess?.(new Event("success")));
  }

  fail(error: DOMException): void {
    this.error = error;
    queueMicrotask(() => this.onerror?.(new Event("error")));
  }
}

class FakeIndex {
  constructor(
    private readonly store: FakeObjectStore,
    private readonly field: string,
  ) {}

  getAll(range: { value: string }): FakeRequest<FakeRecord[]> {
    const req = new FakeRequest<FakeRecord[]>();
    const items = [...this.store.snapshot().values()].filter(
      (row) => (row as unknown as Record<string, unknown>)[this.field] === range.value,
    );
    req.succeed(items.map((row) => ({ ...row })));
    return req;
  }

  getAllKeys(range: { value: string }): FakeRequest<Array<[string, string]>> {
    const req = new FakeRequest<Array<[string, string]>>();
    const keys: Array<[string, string]> = [];
    for (const row of this.store.snapshot().values()) {
      if ((row as unknown as Record<string, unknown>)[this.field] === range.value) {
        keys.push([row.namespace, row.key]);
      }
    }
    req.succeed(keys);
    return req;
  }
}

class FakeObjectStore {
  constructor(
    private readonly backing: Map<string, FakeRecord>,
    private readonly tx: FakeTransaction,
  ) {}

  snapshot(): Map<string, FakeRecord> {
    return this.backing;
  }

  index(name: string): FakeIndex {
    if (name !== "by_namespace") throw new Error(`Unknown index: ${name}`);
    return new FakeIndex(this, "namespace");
  }

  createIndex(): FakeIndex {
    return new FakeIndex(this, "namespace");
  }

  get(key: [string, string]): FakeRequest<FakeRecord | undefined> {
    const req = new FakeRequest<FakeRecord | undefined>();
    const row = this.backing.get(JSON.stringify(key));
    req.succeed(row ? { ...row } : undefined);
    return req;
  }

  getAll(): FakeRequest<FakeRecord[]> {
    const req = new FakeRequest<FakeRecord[]>();
    req.succeed([...this.backing.values()].map((row) => ({ ...row })));
    return req;
  }

  put(row: FakeRecord): FakeRequest<[string, string]> {
    const req = new FakeRequest<[string, string]>();
    this.tx.trackWrite(() => {
      this.backing.set(JSON.stringify([row.namespace, row.key]), { ...row });
    });
    req.succeed([row.namespace, row.key]);
    return req;
  }

  delete(key: [string, string]): FakeRequest<undefined> {
    const req = new FakeRequest<undefined>();
    this.tx.trackWrite(() => {
      this.backing.delete(JSON.stringify(key));
    });
    req.succeed(undefined);
    return req;
  }

  clear(): FakeRequest<undefined> {
    const req = new FakeRequest<undefined>();
    this.tx.trackWrite(() => {
      this.backing.clear();
    });
    req.succeed(undefined);
    return req;
  }
}

class FakeTransaction {
  error: DOMException | null = null;
  oncomplete: ((event: Event) => void) | null = null;
  onerror: ((event: Event) => void) | null = null;
  onabort: ((event: Event) => void) | null = null;
  private aborted = false;
  private writes: Array<() => void> = [];
  private scheduled = false;

  constructor(private readonly backing: Map<string, FakeRecord>) {}

  objectStore(): FakeObjectStore {
    this.scheduleComplete();
    return new FakeObjectStore(this.backing, this);
  }

  trackWrite(apply: () => void): void {
    this.writes.push(apply);
    this.scheduleComplete();
  }

  abort(): void {
    this.aborted = true;
    this.writes = [];
    queueMicrotask(() => this.onabort?.(new Event("abort")));
  }

  private scheduleComplete(): void {
    if (this.scheduled) return;
    this.scheduled = true;
    setTimeout(() => {
      if (this.aborted) return;
      for (const write of this.writes) write();
      this.writes = [];
      this.oncomplete?.(new Event("complete"));
    }, 0);
  }
}

class FakeDatabase {
  objectStoreNames = {
    contains: (name: string) => name === "entries",
  };
  onversionchange: (() => void) | null = null;
  onclose: (() => void) | null = null;

  constructor(private readonly backing: Map<string, FakeRecord>) {}

  createObjectStore(): FakeObjectStore {
    return new FakeObjectStore(this.backing, new FakeTransaction(this.backing));
  }

  transaction(): FakeTransaction {
    return new FakeTransaction(this.backing);
  }

  close(): void {
    this.onclose?.();
  }
}

function installFakeIndexedDb(databases: Map<string, Map<string, FakeRecord>>) {
  const open = vi.fn((name: string) => {
    const req = new FakeRequest<FakeDatabase>();
    let store = databases.get(name);
    const created = !store;
    if (!store) {
      store = new Map();
      databases.set(name, store);
    }
    const db = new FakeDatabase(store);
    req.result = db;
    queueMicrotask(() => {
      if (created) req.onupgradeneeded?.(new Event("upgradeneeded"));
      req.onsuccess?.(new Event("success"));
    });
    return req;
  });
  const deleteDatabase = vi.fn((name: string) => {
    const req = new FakeRequest<undefined>();
    databases.delete(name);
    req.succeed(undefined);
    return req;
  });
  vi.stubGlobal("indexedDB", { open, deleteDatabase });
  vi.stubGlobal("IDBKeyRange", { only: (value: string) => ({ value }) });
  return { open, deleteDatabase };
}

const baseIdentity: StorageIdentity = {
  accountId: "idb-account",
  environmentId: "lan-http",
  appId: "__desktop__",
};

describe("IndexedDB persistent fallback", () => {
  let databases: Map<string, Map<string, FakeRecord>>;

  beforeEach(() => {
    databases = new Map();
    vi.stubGlobal("crossOriginIsolated", false);
    installFakeIndexedDb(databases);
  });

  afterEach(async () => {
    await resetIndexedDbAccount(baseIdentity).catch(() => undefined);
    vi.unstubAllGlobals();
  });

  it("persists desktop layout across recreated service instances when OPFS is unavailable", async () => {
    const id = { ...baseIdentity, accountId: "idb-persist-1" };
    const first = createStorageService(id);
    await expect(first.status()).resolves.toMatchObject({
      persistent: true,
      backend: "indexeddb",
    });
    await first.set("desktop-layout:v1", { col: 3, row: 2 }, { ttlMs: null });
    first.dispose?.();

    const reloaded = createStorageService(id);
    await expect(reloaded.get("desktop-layout:v1")).resolves.toMatchObject({
      value: { col: 3, row: 2 },
      revision: 1,
      expiresAt: null,
    });
    reloaded.dispose?.();
    await resetAccountStorage(id);
  });

  it("supports expectedRevision conflicts, atomic batch, list pagination and account operations", async () => {
    const id = { ...baseIdentity, accountId: "idb-ops-1" };
    const desktop = createStorageService(id);
    const app = createStorageService({ ...id, appId: "builtin-memos" });

    await desktop.set("a", 1, { ttlMs: null });
    await expect(desktop.set("a", 2, { expectedRevision: 99, ttlMs: null })).rejects.toBeInstanceOf(
      StorageError,
    );
    await expect(desktop.get("a")).resolves.toMatchObject({ value: 1, revision: 1 });

    await expect(
      desktop.batch([
        { type: "set", key: "b", value: 2, ttlMs: null },
        { type: "set", key: "a", value: 3, expectedRevision: 5, ttlMs: null },
      ]),
    ).rejects.toMatchObject({ code: "CONFLICT" });
    await expect(desktop.get("b")).resolves.toBeNull();

    await app.set("memo:1", { title: "hello" }, { ttlMs: null });
    await app.set("temp:1", { draft: true }, { ttlMs: 60_000 });

    const page1 = await app.list({ limit: 1 });
    expect(page1.items).toHaveLength(1);
    expect(page1.cursor).not.toBeNull();
    const page2 = await app.list({ cursor: page1.cursor ?? undefined, limit: 1 });
    expect(page2.items).toHaveLength(1);

    const exported = await exportAccountData(id);
    expect(exported).toEqual([
      { appId: "__desktop__", key: "a", value: 1, revision: 1 },
      { appId: "builtin-memos", key: "memo:1", value: { title: "hello" }, revision: 1 },
    ]);

    await mergeAccountData(id, [
      {
        appId: "__desktop__",
        key: "desktop-layout:v1",
        type: "set",
        value: { restored: true },
        expectedRevision: null,
      },
    ]);
    await expect(desktop.get("desktop-layout:v1")).resolves.toMatchObject({
      value: { restored: true },
      revision: 1,
    });

    await clearAccountData(id);
    await expect(exportAccountData(id)).resolves.toEqual([]);
    desktop.dispose?.();
    app.dispose?.();
    await resetAccountStorage(id);
  });

  it("atomically replaces account data on login hydration while preserving revision and expiry", async () => {
    const id = { ...baseIdentity, accountId: "idb-replace-1" };
    const desktop = createStorageService(id);
    const staleApp = createStorageService({ ...id, appId: "stale-app" });
    const memoApp = createStorageService({ ...id, appId: "builtin-memos" });

    await staleApp.set("old", { removeMe: true }, { ttlMs: null });
    await desktop.set("old-key", { removeMe: true }, { ttlMs: null });

    const futureExpiry = Date.now() + 3_600_000;
    await replaceAccountData(id, [
      {
        appId: "__desktop__",
        key: "workspace:v1",
        value: { activeId: "w1" },
        revision: 4,
        expiresAt: null,
      },
      {
        appId: "builtin-memos",
        key: "memo:1",
        value: { title: "from server" },
        revision: 2,
        expiresAt: futureExpiry,
      },
    ]);

    await expect(staleApp.get("old")).resolves.toBeNull();
    await expect(desktop.get("old-key")).resolves.toBeNull();
    await expect(desktop.get("workspace:v1")).resolves.toEqual({
      value: { activeId: "w1" },
      revision: 4,
      expiresAt: null,
    });
    await expect(memoApp.get("memo:1")).resolves.toEqual({
      value: { title: "from server" },
      revision: 2,
      expiresAt: futureExpiry,
    });

    desktop.dispose?.();
    staleApp.dispose?.();
    memoApp.dispose?.();
    await resetAccountStorage(id);
  });

  it("falls back gracefully to memory when IndexedDB open fails", async () => {
    const id = { ...baseIdentity, accountId: "idb-blocked-1" };
    vi.stubGlobal("indexedDB", {
      open: vi.fn(() => {
        const req = new FakeRequest<FakeDatabase>();
        req.fail(new DOMException("Blocked", "SecurityError"));
        return req;
      }),
      deleteDatabase: vi.fn(() => {
        const req = new FakeRequest<undefined>();
        req.succeed(undefined);
        return req;
      }),
    });
    const service = createStorageService(id);
    await expect(service.status()).resolves.toMatchObject({
      persistent: false,
      backend: "memory",
    });
    await service.set("k", "v", { ttlMs: null });
    await expect(service.get("k")).resolves.toMatchObject({ value: "v" });
    service.dispose?.();
  });
});
