import { acquireStorageWorker } from "./worker-pool";
import type {
  StorageBatchOperation,
  StorageInvalidation,
  StorageService,
} from "@desktop/contracts";
import type { StorageIdentity } from "./namespace";
import { MemoryStorageService } from "./memory-engine";
import {
  clearIndexedDbAccount,
  exportIndexedDbAccount,
  IndexedDbStorageService,
  mergeIndexedDbAccount,
  openIndexedDb,
  replaceIndexedDbAccount,
  resetIndexedDbAccount,
  supportsIndexedDb,
} from "./indexeddb-engine";
import { StorageError } from "./errors";
import { snapshotJson } from "./json";
import { storageDatabaseName, storageLockName, storageNamespace } from "./namespace";
import type { AccountStorageEntry, AccountStorageMutation } from "./accountSnapshot";

interface MemoryEntry {
  service: MemoryStorageService;
  bytes: number;
  leases: number;
}
const memoryServices = new Map<string, MemoryEntry>();
const memoryReasons = new Map<string, string>();
const indexedDbReasons = new Map<string, string>();
const MAX_FALLBACK_BYTES = 32 * 1024 * 1024;
let fallbackBytes = 0;

export function createStorageService(identity: StorageIdentity): StorageService {
  const databaseName = storageDatabaseName(identity);
  const memoryReason = memoryReasons.get(databaseName);
  if (memoryReason) return memoryService(identity, memoryReason);
  const idbReason = indexedDbReasons.get(databaseName);
  if (idbReason) return indexedDbOrMemory(identity, idbReason);
  if (!supportsOpfs()) {
    return indexedDbOrMemory(identity, "OPFS or a dedicated worker is unavailable");
  }
  let lease: ReturnType<typeof acquireStorageWorker> | undefined;
  try {
    lease = acquireStorageWorker(identity);
    return workerProxy(lease, identity);
  } catch (error) {
    lease?.dispose();
    return indexedDbOrMemory(identity, `Storage worker creation failed: ${errorMessage(error)}`);
  }
}

export async function clearAccountData(
  identity: Pick<StorageIdentity, "accountId" | "environmentId">,
): Promise<void> {
  await accountOperation(
    identity,
    "clearAccount",
    [],
    () => clearIndexedDbAccount(identity),
    async () => {
      const prefix = storageDatabaseName(identity) + ":";
      for (const [key, entry] of memoryServices)
        if (key.startsWith(prefix)) await entry.service.clear();
    },
  );
}

export async function exportAccountData(
  identity: Pick<StorageIdentity, "accountId" | "environmentId">,
): Promise<AccountStorageEntry[]> {
  return accountOperation(
    identity,
    "exportAccount",
    [],
    () => exportIndexedDbAccount(identity),
    async () => {
      const entries: AccountStorageEntry[] = [];
      const prefix = storageDatabaseName(identity) + ":";
      for (const [key, value] of memoryServices) {
        if (!key.startsWith(prefix)) continue;
        const namespace = key.slice(prefix.length);
        const appId = new TextDecoder().decode(
          Uint8Array.from(namespace.match(/../g) ?? [], (part) => Number.parseInt(part, 16)),
        );
        let cursor: string | undefined;
        do {
          const page = await value.service.list<AccountStorageEntry["value"]>({
            cursor,
            limit: 100,
          });
          entries.push(
            ...page.items
              .filter((item) => item.expiresAt === null)
              .map((item) => ({
                appId,
                key: item.key,
                value: item.value,
                revision: item.revision,
              })),
          );
          cursor = page.cursor ?? undefined;
        } while (cursor);
      }
      return entries;
    },
  );
}

export async function mergeAccountData(
  identity: Pick<StorageIdentity, "accountId" | "environmentId">,
  operations: AccountStorageMutation[],
): Promise<void> {
  if (!Array.isArray(operations) || operations.length > 10000)
    throw new StorageError("INVALID_ARGUMENT", "Invalid account merge");
  const snapshot = snapshotJson(operations) as AccountStorageMutation[];
  await accountOperation(
    identity,
    "mergeAccount",
    [snapshot],
    () => mergeIndexedDbAccount(identity, snapshot),
    () => {
      const batches = new Map<MemoryStorageService, StorageBatchOperation[]>();
      const entries = new Map<MemoryStorageService, MemoryEntry>();
      const keys = new Set<string>();
      for (const operation of snapshot) {
        const key = JSON.stringify([operation.appId, operation.key]);
        if (keys.has(key)) throw new StorageError("INVALID_ARGUMENT", "Duplicate account mutation");
        keys.add(key);
        const entry = memoryEntry({ ...identity, appId: operation.appId });
        entries.set(entry.service, entry);
        const batch = batches.get(entry.service) ?? [];
        if (operation.type === "set")
          batch.push({
            type: "set",
            key: operation.key,
            value: operation.value,
            ttlMs: null,
            expectedRevision: operation.expectedRevision,
          });
        else if (operation.type === "remove")
          batch.push({
            type: "remove",
            key: operation.key,
            expectedRevision: operation.expectedRevision,
          });
        else throw new StorageError("INVALID_ARGUMENT", "Unknown account mutation");
        batches.set(entry.service, batch);
      }
      MemoryStorageService.batchAcrossNamespaces(batches, (sizes) => {
        let total = fallbackBytes;
        for (const [service, bytes] of sizes) total += bytes - entries.get(service)!.bytes;
        if (total > MAX_FALLBACK_BYTES)
          throw new StorageError("QUOTA_EXCEEDED", "Desktop temporary storage exceeds 32 MiB");
        fallbackBytes = total;
        for (const [service, bytes] of sizes) entries.get(service)!.bytes = bytes;
      });
    },
  );
}

export async function replaceAccountData(
  identity: Pick<StorageIdentity, "accountId" | "environmentId">,
  entries: AccountStorageEntry[],
): Promise<void> {
  if (!Array.isArray(entries) || entries.length > 20_000)
    throw new StorageError("INVALID_ARGUMENT", "Invalid account snapshot replace");
  const snapshot = snapshotJson(entries) as AccountStorageEntry[];
  await accountOperation(
    identity,
    "replaceAccount",
    [snapshot],
    () => replaceIndexedDbAccount(identity, snapshot),
    async () => {
      const prefix = storageDatabaseName(identity) + ":";
      for (const [key, entry] of memoryServices) {
        if (key.startsWith(prefix)) {
          await entry.service.clear();
          entry.bytes = 0;
        }
      }
      const batches = new Map<MemoryStorageService, StorageBatchOperation[]>();
      const entryMap = new Map<MemoryStorageService, MemoryEntry>();
      const now = Date.now();
      for (const item of snapshot) {
        const expiresAt =
          typeof item.expiresAt === "number" && Number.isFinite(item.expiresAt)
            ? item.expiresAt
            : null;
        if (expiresAt !== null && expiresAt <= now) continue;
        const ttlMs = expiresAt === null ? null : Math.max(1, expiresAt - now);
        const target = memoryEntry({ ...identity, appId: item.appId });
        entryMap.set(target.service, target);
        const batch = batches.get(target.service) ?? [];
        batch.push({
          type: "set",
          key: item.key,
          value: item.value,
          ttlMs,
        });
        batches.set(target.service, batch);
      }
      if (batches.size > 0) {
        MemoryStorageService.batchAcrossNamespaces(batches, (sizes) => {
          let total = fallbackBytes;
          for (const [service, bytes] of sizes) total += bytes - entryMap.get(service)!.bytes;
          if (total > MAX_FALLBACK_BYTES)
            throw new StorageError("QUOTA_EXCEEDED", "Desktop temporary storage exceeds 32 MiB");
          fallbackBytes = total;
          for (const [service, bytes] of sizes) entryMap.get(service)!.bytes = bytes;
        });
      }
    },
  );
}

/** Resolve the active backend, including initialization failures, before account-wide operations. */
async function accountOperation<T>(
  identity: Pick<StorageIdentity, "accountId" | "environmentId">,
  method: "clearAccount" | "exportAccount" | "mergeAccount" | "replaceAccount",
  args: unknown[],
  inIndexedDb: () => T | Promise<T>,
  inMemory: () => T | Promise<T>,
): Promise<T> {
  const desktop = { ...identity, appId: "__desktop__" };
  const storage = createStorageService(desktop);
  let lease: ReturnType<typeof acquireStorageWorker> | undefined;
  try {
    const status = await storage.status();
    if (status.backend === "memory") return await inMemory();
    if (status.backend === "indexeddb") return await inIndexedDb();
    lease = acquireStorageWorker(desktop);
    return (await lease.call(method, args)) as T;
  } finally {
    lease?.dispose();
    storage.dispose?.();
  }
}

/** Explicit recovery operation. Callers must dispose this account's services before invoking it. */
export async function resetAccountStorage(
  identity: Pick<StorageIdentity, "accountId" | "environmentId">,
): Promise<void> {
  const databaseName = storageDatabaseName(identity);
  if (supportsOpfs() && navigator.locks) {
    let acquired = false;
    await navigator.locks.request(
      storageLockName(identity),
      { mode: "exclusive", ifAvailable: true },
      async (lock) => {
        if (!lock) return;
        acquired = true;
        const root = await navigator.storage.getDirectory();
        try {
          const desktop = await root.getDirectoryHandle("desktop");
          await desktop.removeEntry(databaseName);
        } catch (error) {
          if (!(error instanceof DOMException && error.name === "NotFoundError")) throw error;
        }
      },
    );
    if (!acquired)
      throw Object.assign(
        new Error("Storage is open in another window; close other tabs and retry"),
        {
          code: "STORAGE_BUSY",
        },
      );
    if (supportsIndexedDb()) await resetIndexedDbAccount(identity);
    for (const [key, service] of memoryServices)
      if (key.startsWith(`${databaseName}:`)) await service.service.clear();
    memoryReasons.delete(databaseName);
    indexedDbReasons.delete(databaseName);
    return;
  }
  if (supportsIndexedDb()) {
    await resetIndexedDbAccount(identity);
    for (const [key, service] of memoryServices)
      if (key.startsWith(`${databaseName}:`)) await service.service.clear();
    memoryReasons.delete(databaseName);
    indexedDbReasons.delete(databaseName);
    return;
  }
  throw Object.assign(new Error("Safe storage reset is unavailable"), {
    code: "STORAGE_UNAVAILABLE",
  });
}

function supportsOpfs(): boolean {
  return (
    typeof Worker !== "undefined" &&
    globalThis.crossOriginIsolated &&
    typeof navigator !== "undefined" &&
    Boolean(navigator.storage?.getDirectory)
  );
}

function memoryEntry(identity: StorageIdentity): MemoryEntry {
  const key = `${storageDatabaseName(identity)}:${storageNamespace(identity)}`;
  let entry = memoryServices.get(key);
  if (!entry) {
    const created: MemoryEntry = {
      service: new MemoryStorageService(
        memoryReasons.get(storageDatabaseName(identity)),
        Date.now,
        new Map(),
        (bytes) => {
          const total = fallbackBytes - created.bytes + bytes;
          if (total > MAX_FALLBACK_BYTES)
            throw new StorageError("QUOTA_EXCEEDED", "Desktop temporary storage exceeds 32 MiB");
          fallbackBytes = total;
          created.bytes = bytes;
        },
      ),
      bytes: 0,
      leases: 0,
    };
    entry = created;
    memoryServices.set(key, entry);
  }
  return entry;
}

function indexedDbOrMemory(identity: StorageIdentity, reason: string): StorageService {
  const databaseName = storageDatabaseName(identity);
  if (!supportsIndexedDb()) return memoryService(identity, reason);
  indexedDbReasons.set(databaseName, reason);
  let disposed = false;
  let delegate: StorageService | null = null;
  let stopDelegate: (() => void) | undefined;
  const listeners = new Set<(event: StorageInvalidation) => void>();
  const idb = new IndexedDbStorageService(
    identity,
    () => openIndexedDb(databaseName),
    `${reason}; using IndexedDB`,
  );
  delegate = idb;
  stopDelegate = idb.onChange((event) => {
    for (const listener of listeners) listener(event);
  });
  const switchToMemory = (memReason: string) => {
    if (disposed || delegate !== idb) return;
    stopDelegate?.();
    idb.dispose();
    const mem = memoryService(identity, `${reason}; IndexedDB unavailable: ${memReason}`);
    delegate = mem;
    stopDelegate = mem.onChange?.((event) => {
      for (const listener of listeners) listener(event);
    });
  };
  const initialized = openIndexedDb(databaseName).catch((error) => {
    switchToMemory(errorMessage(error));
  });
  const call = async (method: keyof StorageService, args: unknown[]) => {
    await initialized;
    if (disposed) throw new Error("Storage service disposed");
    const knownMemoryReason = memoryReasons.get(databaseName);
    if (knownMemoryReason) switchToMemory(knownMemoryReason);
    const active = delegate!;
    return dispatchStorageCall(active, method, args);
  };
  return new Proxy(
    {},
    {
      get: (_target, property) => {
        if (property === "onChange")
          return (listener: (event: StorageInvalidation) => void) => {
            if (disposed) return () => {};
            listeners.add(listener);
            return () => listeners.delete(listener);
          };
        if (property === "dispose")
          return () => {
            if (disposed) return;
            disposed = true;
            stopDelegate?.();
            delegate?.dispose?.();
            delegate = null;
            listeners.clear();
          };
        return (...args: unknown[]) => call(property as keyof StorageService, args);
      },
    },
  ) as StorageService;
}

function dispatchStorageCall(
  service: StorageService,
  method: keyof StorageService,
  args: unknown[],
): Promise<unknown> {
  switch (method) {
    case "get":
      return service.get(String(args[0]));
    case "set":
      return service.set(String(args[0]), args[1], args[2] as Parameters<StorageService["set"]>[2]);
    case "remove":
      return service.remove(String(args[0]), args[1] as Parameters<StorageService["remove"]>[1]);
    case "list":
      return service.list(args[0] as Parameters<StorageService["list"]>[0]);
    case "batch":
      return service.batch(args[0] as Parameters<StorageService["batch"]>[0]);
    case "clear":
      return service.clear();
    case "status":
      return service.status();
    default:
      return Promise.reject(new Error(`Unsupported storage operation: ${String(method)}`));
  }
}

function memoryService(identity: StorageIdentity, reason: string): StorageService {
  memoryReasons.set(storageDatabaseName(identity), reason);
  const key = `${storageDatabaseName(identity)}:${storageNamespace(identity)}`;
  const shared = memoryEntry(identity);
  shared.leases++;
  let disposed = false;
  const subscriptions = new Set<() => void>();
  return new Proxy(
    {},
    {
      get: (_target, property) => {
        if (property === "dispose")
          return () => {
            if (disposed) return;
            disposed = true;
            for (const stop of subscriptions) stop();
            subscriptions.clear();
            shared.leases--;
            if (!shared.leases && !shared.bytes) memoryServices.delete(key);
          };
        if (property === "onChange")
          return (listener: (event: StorageInvalidation) => void) => {
            if (disposed) return () => {};
            const unsubscribe = shared.service.onChange(listener);
            const stop = () => {
              unsubscribe();
              subscriptions.delete(stop);
            };
            subscriptions.add(stop);
            return stop;
          };
        return (...args: unknown[]) => {
          if (disposed) return Promise.reject(new Error("Storage service disposed"));
          const method = shared.service[property as keyof MemoryStorageService];
          return Reflect.apply(method, shared.service, args);
        };
      },
    },
  ) as StorageService;
}

function workerProxy(
  lease: ReturnType<typeof acquireStorageWorker>,
  identity: StorageIdentity,
): StorageService {
  let disposed = false;
  let fallback: StorageService | null = null;
  let stopFallback: (() => void) | undefined;
  const listeners = new Set<(event: StorageInvalidation) => void>();
  const databaseName = storageDatabaseName(identity),
    namespace = storageNamespace(identity);
  const channel = new BroadcastChannel(`desktop-storage-${databaseName}-${namespace}`);
  let accountChannel: BroadcastChannel;
  try {
    accountChannel = new BroadcastChannel(`desktop-storage-account-${databaseName}`);
  } catch (error) {
    channel.close();
    throw error;
  }
  const notify = ({ data }: MessageEvent<{ key?: unknown }>) => {
    const key = typeof data.key === "string" ? data.key : "*";
    listeners.forEach((listener) => listener({ key, source: "remote" }));
  };
  channel.onmessage = notify;
  accountChannel.onmessage = notify;
  const rawCall = lease.call;
  function activateFallback(reason: string) {
    if (disposed || fallback) return;
    lease.dispose();
    fallback = indexedDbOrMemory(identity, reason);
    stopFallback = fallback.onChange?.((event) => {
      for (const listener of listeners) listener(event);
    });
  }
  const initialized = rawCall("status").catch((error) => {
    activateFallback(`OPFS SQLite initialization failed: ${errorMessage(error)}`);
  });
  const call = async (method: keyof StorageService, args: unknown[]) => {
    await initialized;
    if (disposed) throw new Error("Storage service disposed");
    const memoryReason = memoryReasons.get(databaseName);
    if (memoryReason) activateFallback(memoryReason);
    const idbReason = indexedDbReasons.get(databaseName);
    if (idbReason) activateFallback(idbReason);
    if (fallback) {
      return dispatchStorageCall(fallback, method, args);
    }
    return rawCall(String(method), serializableArguments(method, args));
  };
  return new Proxy(
    {},
    {
      get: (_target, property) => {
        if (property === "onChange")
          return (listener: (event: StorageInvalidation) => void) => {
            if (disposed) return () => {};
            listeners.add(listener);
            return () => listeners.delete(listener);
          };
        if (property === "dispose")
          return () => {
            if (disposed) return;
            disposed = true;
            lease.dispose();
            channel.onmessage = null;
            accountChannel.onmessage = null;
            channel.close();
            accountChannel.close();
            stopFallback?.();
            fallback?.dispose?.();
            fallback = null;
            listeners.clear();
          };
        return (...args: unknown[]) => call(property as keyof StorageService, args);
      },
    },
  ) as StorageService;
}

function errorMessage(value: unknown): string {
  return value instanceof Error ? value.message : String(value);
}

function serializableArguments(method: keyof StorageService, args: unknown[]): unknown[] {
  if (method === "set") return [args[0], snapshotJson(args[1]), args[2]];
  if (method === "batch") {
    const operations = args[0];
    if (!Array.isArray(operations)) return args;
    return [
      operations.map((operation) => {
        if (!operation || typeof operation !== "object" || !("type" in operation)) return operation;
        const item = operation as Record<string, unknown>;
        return item.type === "set" ? { ...item, value: snapshotJson(item.value) } : { ...item };
      }),
    ];
  }
  return args;
}
