import type {
  StorageBatchOperation,
  StorageInvalidation,
  StorageListOptions,
  StorageListResult,
  StorageMutationResult,
  StorageService,
  StorageStatus,
  StorageValue,
} from "@desktop/contracts";
import type { AccountStorageEntry, AccountStorageMutation } from "./accountSnapshot";
import { DEFAULT_TTL_MS, MAX_ITEM_BYTES, MAX_LIST_LIMIT, MAX_NAMESPACE_BYTES } from "./constants";
import { StorageError } from "./errors";
import { serializeJson } from "./json";
import { storageDatabaseName, storageNamespace, type StorageIdentity } from "./namespace";

const STORE_NAME = "entries";
const NAMESPACE_INDEX = "by_namespace";
const DB_VERSION = 1;
const MAX_ACCOUNT_BYTES = 32 * 1024 * 1024;
const TEXT_ENCODER = new TextEncoder();
const TEXT_DECODER = new TextDecoder();

interface StoredRow {
  namespace: string;
  key: string;
  json: string;
  revision: number;
  expiresAt: number | null;
  bytes: number;
}

interface DatabaseEntry {
  promise: Promise<IDBDatabase>;
  db?: IDBDatabase;
}

const openDatabases = new Map<string, DatabaseEntry>();
const localListeners = new Map<string, Set<(event: StorageInvalidation) => void>>();

export function supportsIndexedDb(): boolean {
  return (
    typeof globalThis.indexedDB !== "undefined" &&
    globalThis.indexedDB !== null &&
    typeof globalThis.indexedDB.open === "function"
  );
}

function idbName(databaseName: string): string {
  return `mistyberry:${databaseName}`;
}

function listenerKey(databaseName: string, namespace: string): string {
  return `${databaseName}:${namespace}`;
}

function addLocalListener(
  databaseName: string,
  namespace: string,
  listener: (event: StorageInvalidation) => void,
): () => void {
  const key = listenerKey(databaseName, namespace);
  let set = localListeners.get(key);
  if (!set) {
    set = new Set();
    localListeners.set(key, set);
  }
  set.add(listener);
  return () => {
    set.delete(listener);
    if (set.size === 0) localListeners.delete(key);
  };
}

function emitLocal(databaseName: string, namespace: string, key: string | "*"): void {
  const set = localListeners.get(listenerKey(databaseName, namespace));
  if (!set) return;
  for (const listener of set) listener({ key, source: "local" });
}

function emitAccountLocal(databaseName: string, key: string | "*"): void {
  const prefix = `${databaseName}:`;
  for (const [entryKey, set] of localListeners) {
    if (!entryKey.startsWith(prefix)) continue;
    for (const listener of set) listener({ key, source: "local" });
  }
}

function postBroadcast(channelName: string, key: string | "*"): void {
  if (typeof BroadcastChannel === "undefined") return;
  let channel: BroadcastChannel | undefined;
  try {
    channel = new BroadcastChannel(channelName);
    channel.postMessage({ key });
  } catch {
    // Best-effort cross-tab invalidation.
  } finally {
    channel?.close();
  }
}

export function openIndexedDb(databaseName: string): Promise<IDBDatabase> {
  const existing = openDatabases.get(databaseName);
  if (existing) return existing.promise;
  if (!supportsIndexedDb()) {
    return Promise.reject(new Error("IndexedDB is unavailable"));
  }
  const entry: DatabaseEntry = {
    promise: new Promise<IDBDatabase>((resolve, reject) => {
      let request: IDBOpenDBRequest;
      try {
        request = globalThis.indexedDB.open(idbName(databaseName), DB_VERSION);
      } catch (error) {
        openDatabases.delete(databaseName);
        reject(error);
        return;
      }
      request.onupgradeneeded = () => {
        const db = request.result;
        if (!db.objectStoreNames.contains(STORE_NAME)) {
          const store = db.createObjectStore(STORE_NAME, { keyPath: ["namespace", "key"] });
          store.createIndex(NAMESPACE_INDEX, "namespace", { unique: false });
        }
      };
      request.onsuccess = () => {
        const db = request.result;
        entry.db = db;
        db.onversionchange = () => {
          db.close();
          if (openDatabases.get(databaseName) === entry) openDatabases.delete(databaseName);
        };
        db.onclose = () => {
          if (openDatabases.get(databaseName) === entry) openDatabases.delete(databaseName);
        };
        resolve(db);
      };
      request.onerror = () => {
        openDatabases.delete(databaseName);
        reject(request.error ?? new Error("IndexedDB open failed"));
      };
      request.onblocked = () => {
        openDatabases.delete(databaseName);
        reject(new Error("IndexedDB open was blocked by another tab"));
      };
    }),
  };
  openDatabases.set(databaseName, entry);
  return entry.promise;
}

function requestResult<T>(request: IDBRequest<T>): Promise<T> {
  return new Promise<T>((resolve, reject) => {
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error ?? new Error("IndexedDB request failed"));
  });
}

function runTransaction<T>(
  db: IDBDatabase,
  mode: IDBTransactionMode,
  fn: (store: IDBObjectStore, tx: IDBTransaction) => Promise<T>,
): Promise<T> {
  return new Promise<T>((resolve, reject) => {
    const tx = db.transaction(STORE_NAME, mode);
    const store = tx.objectStore(STORE_NAME);
    let settled = false;
    let outcome: T;
    let failedError: unknown;

    const fail = (error: unknown) => {
      if (settled) return;
      settled = true;
      failedError = error;
      try {
        tx.abort();
      } catch {
        // Ignore abort errors on already-finished transactions.
      }
      reject(error);
    };

    tx.oncomplete = () => {
      if (settled) return;
      settled = true;
      resolve(outcome);
    };
    tx.onerror = () => {
      if (settled) return;
      settled = true;
      reject(failedError ?? tx.error ?? new Error("IndexedDB transaction failed"));
    };
    tx.onabort = () => {
      if (settled) return;
      settled = true;
      reject(failedError ?? tx.error ?? new Error("IndexedDB transaction aborted"));
    };

    fn(store, tx).then(
      (result) => {
        outcome = result;
      },
      (error) => {
        fail(error);
      },
    );
  });
}

function validateKey(key: string): void {
  if (!key || key.length > 512) {
    throw new StorageError("INVALID_ARGUMENT", "Key must contain 1 to 512 characters");
  }
}

function assertRevision(row: StoredRow | undefined, expected?: number | null): void {
  if (expected === undefined) return;
  const actual = row?.revision ?? null;
  if (actual !== expected) {
    throw new StorageError("CONFLICT", `Expected revision ${expected}, actual ${actual}`);
  }
}

function encodeCursor(key: string): string {
  return btoa(unescape(encodeURIComponent(key)));
}

function decodeCursor(cursor?: string): string {
  if (!cursor) return "";
  try {
    return decodeURIComponent(escape(atob(cursor)));
  } catch {
    throw new StorageError("INVALID_ARGUMENT", "Invalid cursor");
  }
}

function decodeNamespace(namespace: string): string {
  const matches = namespace.match(/../g) ?? [];
  return TEXT_DECODER.decode(Uint8Array.from(matches, (part) => Number.parseInt(part, 16)));
}

function isExpired(row: StoredRow | undefined, now: number): boolean {
  return Boolean(row && row.expiresAt !== null && row.expiresAt <= now);
}

function toQuotaError(error: unknown): unknown {
  if (error instanceof DOMException && error.name === "QuotaExceededError") {
    return new StorageError("QUOTA_EXCEEDED", "Browser IndexedDB storage quota exceeded");
  }
  return error;
}

export class IndexedDbStorageService implements StorageService {
  private readonly databaseName: string;
  private readonly namespace: string;
  private readonly channel: BroadcastChannel | null;
  private readonly accountChannel: BroadcastChannel | null;
  private readonly listeners = new Set<(event: StorageInvalidation) => void>();
  private readonly stopLocal: () => void;
  private disposed = false;

  constructor(
    identity: StorageIdentity,
    private readonly openDb: () => Promise<IDBDatabase>,
    private readonly reason = "OPFS SQLite is unavailable; using IndexedDB",
    private readonly now: () => number = Date.now,
  ) {
    this.databaseName = storageDatabaseName(identity);
    this.namespace = storageNamespace(identity);
    this.stopLocal = addLocalListener(this.databaseName, this.namespace, (event) => {
      for (const listener of this.listeners) listener(event);
    });
    if (typeof BroadcastChannel !== "undefined") {
      let ch: BroadcastChannel | null = null;
      let accountCh: BroadcastChannel | null = null;
      try {
        ch = new BroadcastChannel(`desktop-storage-${this.databaseName}-${this.namespace}`);
        accountCh = new BroadcastChannel(`desktop-storage-account-${this.databaseName}`);
        const onMessage = ({ data }: MessageEvent<{ key?: unknown }>) => {
          const key = typeof data?.key === "string" ? data.key : "*";
          for (const listener of this.listeners) listener({ key, source: "remote" });
        };
        ch.onmessage = onMessage;
        accountCh.onmessage = onMessage;
      } catch {
        ch?.close();
        accountCh?.close();
        ch = null;
        accountCh = null;
      }
      this.channel = ch;
      this.accountChannel = accountCh;
    } else {
      this.channel = null;
      this.accountChannel = null;
    }
  }

  private ensureActive(): void {
    if (this.disposed) throw new Error("Storage service disposed");
  }

  private notify(key: string | "*"): void {
    emitLocal(this.databaseName, this.namespace, key);
    this.channel?.postMessage({ key });
  }

  private async getRowsForNamespace(store: IDBObjectStore): Promise<StoredRow[]> {
    const index = store.index(NAMESPACE_INDEX);
    return requestResult(index.getAll(IDBKeyRange.only(this.namespace)) as IDBRequest<StoredRow[]>);
  }

  async get<T>(key: string): Promise<StorageValue<T> | null> {
    this.ensureActive();
    validateKey(key);
    const db = await this.openDb();
    const now = this.now();
    const row = await runTransaction(db, "readonly", async (store) => {
      return requestResult(store.get([this.namespace, key]) as IDBRequest<StoredRow | undefined>);
    });
    if (!row) return null;
    if (isExpired(row, now)) {
      await runTransaction(db, "readwrite", async (store) => {
        const current = await requestResult(
          store.get([this.namespace, key]) as IDBRequest<StoredRow | undefined>,
        );
        if (current && isExpired(current, now)) {
          await requestResult(store.delete([this.namespace, key]));
        }
      });
      return null;
    }
    return {
      value: JSON.parse(row.json) as T,
      revision: row.revision,
      expiresAt: row.expiresAt,
    };
  }

  async set(
    key: string,
    value: unknown,
    options: { ttlMs?: number | null; expectedRevision?: number | null } = {},
  ): Promise<StorageMutationResult> {
    this.ensureActive();
    validateKey(key);
    const json = serializeJson(value);
    const bytes = TEXT_ENCODER.encode(json).byteLength;
    if (bytes > MAX_ITEM_BYTES) throw new StorageError("QUOTA_EXCEEDED", "Item exceeds 256 KiB");
    const ttl = options.ttlMs === undefined ? DEFAULT_TTL_MS : options.ttlMs;
    if (ttl !== null && (!Number.isFinite(ttl) || ttl < 0)) {
      throw new StorageError(
        "INVALID_ARGUMENT",
        "ttlMs must be null or a non-negative finite number",
      );
    }
    const db = await this.openDb();
    const now = this.now();
    let revision: number;
    try {
      revision = await runTransaction(db, "readwrite", async (store) => {
        const rows = await this.getRowsForNamespace(store);
        let used = 0;
        let current: StoredRow | undefined;
        for (const row of rows) {
          if (isExpired(row, now)) {
            store.delete([row.namespace, row.key]);
            continue;
          }
          if (row.key === key) current = row;
          else used += row.bytes;
        }
        assertRevision(current, options.expectedRevision);
        if (used + bytes > MAX_NAMESPACE_BYTES) {
          throw new StorageError("QUOTA_EXCEEDED", "Namespace exceeds 10 MiB");
        }
        const nextRevision = (current?.revision ?? 0) + 1;
        const expiresAt = ttl === null ? null : now + ttl;
        await requestResult(
          store.put({
            namespace: this.namespace,
            key,
            json,
            revision: nextRevision,
            expiresAt,
            bytes,
          } satisfies StoredRow),
        );
        return nextRevision;
      });
    } catch (error) {
      throw toQuotaError(error);
    }
    this.notify(key);
    return { revision };
  }

  async remove(key: string, options: { expectedRevision?: number | null } = {}): Promise<boolean> {
    this.ensureActive();
    validateKey(key);
    const db = await this.openDb();
    const now = this.now();
    const removed = await runTransaction(db, "readwrite", async (store) => {
      const current = await requestResult(
        store.get([this.namespace, key]) as IDBRequest<StoredRow | undefined>,
      );
      const live = current && !isExpired(current, now) ? current : undefined;
      if (current && !live) {
        store.delete([this.namespace, key]);
      }
      assertRevision(live, options.expectedRevision);
      if (!live) return false;
      await requestResult(store.delete([this.namespace, key]));
      return true;
    });
    if (removed) this.notify(key);
    return removed;
  }

  async list<T>(options: StorageListOptions = {}): Promise<StorageListResult<T>> {
    this.ensureActive();
    const prefix = options.prefix ?? "";
    const limit = Math.min(Math.max(options.limit ?? 100, 1), MAX_LIST_LIMIT);
    const after = decodeCursor(options.cursor);
    const db = await this.openDb();
    const now = this.now();
    const rows = await runTransaction(db, "readwrite", async (store) => {
      const all = await this.getRowsForNamespace(store);
      const live: StoredRow[] = [];
      for (const row of all) {
        if (isExpired(row, now)) {
          store.delete([row.namespace, row.key]);
        } else {
          live.push(row);
        }
      }
      return live;
    });
    const matched = rows
      .filter((row) => row.key.startsWith(prefix) && row.key > after)
      .sort((a, b) => (a.key < b.key ? -1 : a.key > b.key ? 1 : 0));
    const page = matched.slice(0, limit);
    return {
      items: page.map((row) => ({
        key: row.key,
        value: JSON.parse(row.json) as T,
        revision: row.revision,
        expiresAt: row.expiresAt,
      })),
      cursor: matched.length > limit ? encodeCursor(page.at(-1)!.key) : null,
    };
  }

  async batch(operations: StorageBatchOperation[]): Promise<void> {
    this.ensureActive();
    const db = await this.openDb();
    const now = this.now();
    const changedKeys: string[] = [];
    try {
      await runTransaction(db, "readwrite", async (store) => {
        const rows = await this.getRowsForNamespace(store);
        const live = new Map<string, StoredRow>();
        for (const row of rows) {
          if (isExpired(row, now)) {
            store.delete([row.namespace, row.key]);
          } else {
            live.set(row.key, row);
          }
        }
        const pendingWrites: StoredRow[] = [];
        const pendingDeletes: string[] = [];
        for (const operation of operations) {
          if (operation.type === "set") {
            validateKey(operation.key);
            const json = serializeJson(operation.value);
            const bytes = TEXT_ENCODER.encode(json).byteLength;
            if (bytes > MAX_ITEM_BYTES) {
              throw new StorageError("QUOTA_EXCEEDED", "Item exceeds 256 KiB");
            }
            const current = live.get(operation.key);
            assertRevision(current, operation.expectedRevision);
            const ttl = operation.ttlMs === undefined ? DEFAULT_TTL_MS : operation.ttlMs;
            if (ttl !== null && (!Number.isFinite(ttl) || ttl < 0)) {
              throw new StorageError(
                "INVALID_ARGUMENT",
                "ttlMs must be null or a non-negative finite number",
              );
            }
            const nextRow: StoredRow = {
              namespace: this.namespace,
              key: operation.key,
              json,
              revision: (current?.revision ?? 0) + 1,
              expiresAt: ttl === null ? null : now + ttl,
              bytes,
            };
            live.set(operation.key, nextRow);
            pendingWrites.push(nextRow);
            changedKeys.push(operation.key);
          } else if (operation.type === "remove") {
            validateKey(operation.key);
            const current = live.get(operation.key);
            assertRevision(current, operation.expectedRevision);
            if (current) {
              live.delete(operation.key);
              pendingDeletes.push(operation.key);
              changedKeys.push(operation.key);
            }
          } else {
            throw new StorageError("INVALID_ARGUMENT", "Unknown storage mutation");
          }
        }
        let total = 0;
        for (const row of live.values()) total += row.bytes;
        if (total > MAX_NAMESPACE_BYTES) {
          throw new StorageError("QUOTA_EXCEEDED", "Namespace exceeds 10 MiB");
        }
        for (const key of pendingDeletes) store.delete([this.namespace, key]);
        for (const row of pendingWrites) store.put(row);
      });
    } catch (error) {
      throw toQuotaError(error);
    }
    for (const key of changedKeys) this.notify(key);
  }

  async clear(): Promise<void> {
    this.ensureActive();
    const db = await this.openDb();
    await runTransaction(db, "readwrite", async (store) => {
      const index = store.index(NAMESPACE_INDEX);
      const keys = await requestResult(
        index.getAllKeys(IDBKeyRange.only(this.namespace)) as IDBRequest<IDBValidKey[]>,
      );
      for (const key of keys) store.delete(key);
    });
    this.notify("*");
  }

  async status(): Promise<StorageStatus> {
    this.ensureActive();
    const db = await this.openDb();
    const now = this.now();
    const usedBytes = await runTransaction(db, "readwrite", async (store) => {
      const rows = await this.getRowsForNamespace(store);
      let used = 0;
      for (const row of rows) {
        if (isExpired(row, now)) store.delete([row.namespace, row.key]);
        else used += row.bytes;
      }
      return used;
    });
    return {
      persistent: true,
      backend: "indexeddb",
      usedBytes,
      quotaBytes: MAX_NAMESPACE_BYTES,
      reason: this.reason,
    };
  }

  onChange(listener: (event: StorageInvalidation) => void): () => void {
    if (this.disposed) return () => {};
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  dispose(): void {
    if (this.disposed) return;
    this.disposed = true;
    this.stopLocal();
    if (this.channel) {
      this.channel.onmessage = null;
      this.channel.close();
    }
    if (this.accountChannel) {
      this.accountChannel.onmessage = null;
      this.accountChannel.close();
    }
    this.listeners.clear();
  }
}

export async function clearIndexedDbAccount(
  identity: Pick<StorageIdentity, "accountId" | "environmentId">,
): Promise<void> {
  const databaseName = storageDatabaseName(identity);
  const db = await openIndexedDb(databaseName);
  await runTransaction(db, "readwrite", async (store) => {
    await requestResult(store.clear());
  });
  emitAccountLocal(databaseName, "*");
  postBroadcast(`desktop-storage-account-${databaseName}`, "*");
}

export async function exportIndexedDbAccount(
  identity: Pick<StorageIdentity, "accountId" | "environmentId">,
  now: number = Date.now(),
): Promise<AccountStorageEntry[]> {
  const databaseName = storageDatabaseName(identity);
  const db = await openIndexedDb(databaseName);
  const rows = await runTransaction(db, "readwrite", async (store) => {
    const all = await requestResult(store.getAll() as IDBRequest<StoredRow[]>);
    const live: StoredRow[] = [];
    for (const row of all) {
      if (isExpired(row, now)) {
        store.delete([row.namespace, row.key]);
      } else if (row.expiresAt === null) {
        live.push(row);
      }
    }
    return live;
  });
  rows.sort((a, b) =>
    a.namespace === b.namespace
      ? a.key < b.key
        ? -1
        : a.key > b.key
          ? 1
          : 0
      : a.namespace < b.namespace
        ? -1
        : 1,
  );
  return rows.map((row) => ({
    appId: decodeNamespace(row.namespace),
    key: row.key,
    value: JSON.parse(row.json) as AccountStorageEntry["value"],
    revision: row.revision,
  }));
}

export async function mergeIndexedDbAccount(
  identity: Pick<StorageIdentity, "accountId" | "environmentId">,
  operations: AccountStorageMutation[],
  now: number = Date.now(),
): Promise<void> {
  const databaseName = storageDatabaseName(identity);
  const db = await openIndexedDb(databaseName);
  try {
    await runTransaction(db, "readwrite", async (store) => {
      const all = await requestResult(store.getAll() as IDBRequest<StoredRow[]>);
      const byNs = new Map<string, Map<string, StoredRow>>();
      const nsBytes = new Map<string, number>();
      let accountBytes = 0;

      for (const row of all) {
        if (isExpired(row, now)) {
          store.delete([row.namespace, row.key]);
          continue;
        }
        let map = byNs.get(row.namespace);
        if (!map) {
          map = new Map();
          byNs.set(row.namespace, map);
        }
        map.set(row.key, row);
        nsBytes.set(row.namespace, (nsBytes.get(row.namespace) ?? 0) + row.bytes);
        accountBytes += row.bytes;
      }

      const seen = new Set<string>();
      const pendingWrites: StoredRow[] = [];
      const pendingDeletes: Array<[string, string]> = [];

      for (const operation of operations) {
        const dedupKey = JSON.stringify([operation.appId, operation.key]);
        if (seen.has(dedupKey)) {
          throw new StorageError("INVALID_ARGUMENT", "Duplicate account mutation");
        }
        seen.add(dedupKey);
        validateKey(operation.key);
        const namespace = storageNamespace({ ...identity, appId: operation.appId });
        let map = byNs.get(namespace);
        if (!map) {
          map = new Map();
          byNs.set(namespace, map);
        }
        const current = map.get(operation.key);
        assertRevision(current, operation.expectedRevision);
        if (operation.type === "set") {
          const json = serializeJson(operation.value);
          const bytes = TEXT_ENCODER.encode(json).byteLength;
          if (bytes > MAX_ITEM_BYTES) {
            throw new StorageError("QUOTA_EXCEEDED", "Item exceeds 256 KiB");
          }
          const delta = bytes - (current?.bytes ?? 0);
          const nextNsBytes = (nsBytes.get(namespace) ?? 0) + delta;
          if (nextNsBytes > MAX_NAMESPACE_BYTES) {
            throw new StorageError("QUOTA_EXCEEDED", "Namespace exceeds 10 MiB");
          }
          accountBytes += delta;
          nsBytes.set(namespace, nextNsBytes);
          const nextRow: StoredRow = {
            namespace,
            key: operation.key,
            json,
            revision: (current?.revision ?? 0) + 1,
            expiresAt: null,
            bytes,
          };
          map.set(operation.key, nextRow);
          pendingWrites.push(nextRow);
        } else if (operation.type === "remove") {
          if (current) {
            const delta = -current.bytes;
            nsBytes.set(namespace, (nsBytes.get(namespace) ?? 0) + delta);
            accountBytes += delta;
            map.delete(operation.key);
            pendingDeletes.push([namespace, operation.key]);
          }
        } else {
          throw new StorageError("INVALID_ARGUMENT", "Unknown account mutation");
        }
      }

      if (accountBytes > MAX_ACCOUNT_BYTES) {
        throw new StorageError("QUOTA_EXCEEDED", "Desktop IndexedDB storage exceeds 32 MiB");
      }

      for (const pair of pendingDeletes) store.delete(pair);
      for (const row of pendingWrites) store.put(row);
    });
  } catch (error) {
    throw toQuotaError(error);
  }
  emitAccountLocal(databaseName, "*");
  postBroadcast(`desktop-storage-account-${databaseName}`, "*");
}

export async function replaceIndexedDbAccount(
  identity: Pick<StorageIdentity, "accountId" | "environmentId">,
  entries: AccountStorageEntry[],
  now: number = Date.now(),
): Promise<void> {
  if (!Array.isArray(entries) || entries.length > 20_000) {
    throw new StorageError("INVALID_ARGUMENT", "Invalid account snapshot replace");
  }
  const databaseName = storageDatabaseName(identity);
  const db = await openIndexedDb(databaseName);
  try {
    await runTransaction(db, "readwrite", async (store) => {
      store.clear();
      const nsBytes = new Map<string, number>();
      let accountBytes = 0;
      for (const entry of entries) {
        if (!entry || typeof entry.appId !== "string" || typeof entry.key !== "string") continue;
        validateKey(entry.key);
        const expiresAt =
          typeof entry.expiresAt === "number" && Number.isFinite(entry.expiresAt)
            ? entry.expiresAt
            : null;
        if (expiresAt !== null && expiresAt <= now) continue;
        const json = serializeJson(entry.value);
        const bytes = TEXT_ENCODER.encode(json).byteLength;
        if (bytes > MAX_ITEM_BYTES) {
          throw new StorageError("QUOTA_EXCEEDED", "Item exceeds 256 KiB");
        }
        const namespace = storageNamespace({ ...identity, appId: entry.appId });
        const nextNsBytes = (nsBytes.get(namespace) ?? 0) + bytes;
        if (nextNsBytes > MAX_NAMESPACE_BYTES) {
          throw new StorageError("QUOTA_EXCEEDED", "Namespace exceeds 10 MiB");
        }
        accountBytes += bytes;
        if (accountBytes > MAX_ACCOUNT_BYTES) {
          throw new StorageError("QUOTA_EXCEEDED", "Desktop IndexedDB storage exceeds 32 MiB");
        }
        nsBytes.set(namespace, nextNsBytes);
        const revision =
          Number.isSafeInteger(entry.revision) && entry.revision >= 1 ? entry.revision : 1;
        store.put({
          namespace,
          key: entry.key,
          json,
          revision,
          expiresAt,
          bytes,
        } satisfies StoredRow);
      }
    });
  } catch (error) {
    throw toQuotaError(error);
  }
  emitAccountLocal(databaseName, "*");
  postBroadcast(`desktop-storage-account-${databaseName}`, "*");
}

export async function resetIndexedDbAccount(
  identity: Pick<StorageIdentity, "accountId" | "environmentId">,
): Promise<void> {
  const databaseName = storageDatabaseName(identity);
  const existing = openDatabases.get(databaseName);
  if (existing) {
    openDatabases.delete(databaseName);
    try {
      const db = existing.db ?? (await existing.promise);
      db.close();
    } catch {
      // Ignore errors from a database that failed to open.
    }
  }
  if (!supportsIndexedDb()) return;
  await new Promise<void>((resolve, reject) => {
    const request = globalThis.indexedDB.deleteDatabase(idbName(databaseName));
    request.onsuccess = () => resolve();
    request.onerror = () => reject(request.error ?? new Error("IndexedDB delete failed"));
    request.onblocked = () =>
      reject(
        Object.assign(new Error("Storage is open in another window; close other tabs and retry"), {
          code: "STORAGE_BUSY",
        }),
      );
  });
  emitAccountLocal(databaseName, "*");
  postBroadcast(`desktop-storage-account-${databaseName}`, "*");
}
