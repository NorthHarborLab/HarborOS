/// <reference lib="webworker" />
import sqlite3InitModule from "@sqlite.org/sqlite-wasm";
import {
  storageDatabaseName,
  storageLockName,
  storageNamespace,
  type StorageIdentity,
} from "./namespace";
import { DEFAULT_TTL_MS, MAX_ITEM_BYTES, MAX_LIST_LIMIT, MAX_NAMESPACE_BYTES } from "./constants";
import { serializeJson } from "./json";
import type { AccountStorageEntry, AccountStorageMutation } from "./accountSnapshot";

// SQLite lives only in this dedicated worker. The host-bound identity selects both database and namespace.
interface SqliteDatabase {
  exec(
    input:
      | string
      | {
          sql: string;
          bind?: unknown[];
          rowMode?: "object";
          resultRows?: Record<string, unknown>[];
        },
  ): void;
}
interface SetOptions {
  ttlMs?: number | null;
  expectedRevision?: number | null;
}
interface ListOptions {
  prefix?: string;
  cursor?: string;
  limit?: number;
}
interface BatchOperation extends SetOptions {
  type: "set" | "remove";
  key: string;
  value?: unknown;
}
const databases = new Map<string, Promise<SqliteDatabase>>();
const nextExpiryByDb = new WeakMap<SqliteDatabase, number>();
const broadcastChannels = new Map<string, BroadcastChannel>();

function postStorageBroadcast(channelName: string, payload: { key: string }): void {
  let channel = broadcastChannels.get(channelName);
  if (!channel) {
    channel = new BroadcastChannel(channelName);
    broadcastChannels.set(channelName, channel);
  }
  channel.postMessage(payload);
}
self.onmessage = async ({
  data,
}: MessageEvent<{ id: number; identity: StorageIdentity; method: string; params?: unknown[] }>) => {
  try {
    const service = await serviceFor(data.identity);
    const args = data.params ?? [];
    let result: unknown;
    switch (data.method) {
      case "get":
        result = await service.get(String(args[0]));
        break;
      case "set":
        result = await service.set(String(args[0]), args[1], args[2] as SetOptions);
        break;
      case "remove":
        result = await service.remove(String(args[0]), args[1] as SetOptions);
        break;
      case "list":
        result = await service.list(args[0] as ListOptions);
        break;
      case "batch":
        result = await service.batch(args[0] as BatchOperation[]);
        break;
      case "clear":
        result = await service.clear();
        break;
      case "status":
        result = await service.status();
        break;
      case "clearAccount":
        result = await service.clearAccount();
        break;
      case "exportAccount":
        if (data.identity.appId !== "__desktop__")
          throw new Error("Account snapshots require the desktop namespace");
        result = service.exportAccount();
        break;
      case "mergeAccount":
        if (data.identity.appId !== "__desktop__")
          throw new Error("Account snapshots require the desktop namespace");
        result = service.mergeAccount(args[0] as AccountStorageMutation[], data.identity);
        break;
      case "replaceAccount":
        if (data.identity.appId !== "__desktop__")
          throw new Error("Account snapshots require the desktop namespace");
        result = service.replaceAccount(args[0] as AccountStorageEntry[], data.identity);
        break;
      default:
        throw Object.assign(new Error("Unknown storage method"), { code: "INVALID_ARGUMENT" });
    }
    self.postMessage({ id: data.id, ok: true, result });
  } catch (error) {
    const value = error as { code?: string; message?: string };
    self.postMessage({
      id: data.id,
      ok: false,
      error: {
        code: value.code ?? "STORAGE_ERROR",
        message: value.message ?? "Storage operation failed",
      },
    });
  }
};

async function serviceFor(identity: StorageIdentity): Promise<SqliteNamespace> {
  const name = storageDatabaseName(identity);
  let promise = databases.get(name);
  if (!promise) {
    promise = openDatabase(name, storageLockName(identity));
    databases.set(name, promise);
  }
  const db = await promise;
  return new SqliteNamespace(db, storageNamespace(identity), name);
}

async function openDatabase(name: string, lockName: string): Promise<SqliteDatabase> {
  if (!navigator.locks) throw new Error("Web Locks is required for safe OPFS storage");
  return new Promise<SqliteDatabase>((resolve, reject) => {
    void navigator.locks
      .request(lockName, { mode: "shared" }, async () => {
        try {
          const sqlite3 = await sqlite3InitModule();
          const root = await navigator.storage.getDirectory();
          await root.getDirectoryHandle("desktop", { create: true });
          const db = new sqlite3.oo1.OpfsDb(`/desktop/${name}`, "c");
          const database = db as SqliteDatabase;
          migrate(database);
          resolve(database);
          await new Promise(() => undefined);
        } catch (error) {
          reject(error);
        }
      })
      .catch(reject);
  });
}

function migrate(database: SqliteDatabase): void {
  database.exec("PRAGMA journal_mode=DELETE; PRAGMA busy_timeout=250");
  executeTransaction(database, () => {
    database.exec("CREATE TABLE IF NOT EXISTS schema_version(version INTEGER NOT NULL)");
    const versions: Record<string, unknown>[] = [];
    database.exec({
      sql: "SELECT version FROM schema_version",
      rowMode: "object",
      resultRows: versions,
    });
    if (versions.length > 1) throw new Error("Invalid storage schema version table");
    const version = versions.length === 0 ? 0 : Number(versions[0]?.version);
    if (!Number.isSafeInteger(version) || version < 0 || version > 1)
      throw new Error(`Unsupported storage schema version: ${String(versions[0]?.version)}`);
    if (version === 0)
      database.exec(
        "CREATE TABLE kv(namespace TEXT NOT NULL,key TEXT NOT NULL,json TEXT NOT NULL,revision INTEGER NOT NULL,expires_at INTEGER,bytes INTEGER NOT NULL,PRIMARY KEY(namespace,key)); CREATE INDEX ix_kv_expiry ON kv(expires_at); INSERT INTO schema_version(version) VALUES(1)",
      );
  });
}

class SqliteNamespace {
  constructor(
    private db: SqliteDatabase,
    private namespace: string,
    private databaseName: string,
  ) {}
  async get(key: string) {
    this.validateKey(key);
    const rows: Record<string, unknown>[] = [];
    this.transaction(() => {
      this.cleanupSync();
      this.db.exec({
        sql: "SELECT json,revision,expires_at expiresAt FROM kv WHERE namespace=? AND key=?",
        bind: [this.namespace, key],
        rowMode: "object",
        resultRows: rows,
      });
    });
    const row = rows[0];
    return row
      ? { value: JSON.parse(String(row.json)), revision: row.revision, expiresAt: row.expiresAt }
      : null;
  }
  async set(key: string, value: unknown, options: SetOptions = {}) {
    return this.transaction((changes) => {
      this.cleanupSync();
      const revision = this.setSync(key, value, options);
      changes.add(key);
      return { revision };
    });
  }
  async remove(key: string, options: SetOptions = {}) {
    return this.transaction((changes) => {
      this.cleanupSync();
      const removed = this.removeSync(key, options.expectedRevision);
      if (removed) changes.add(key);
      return removed;
    });
  }
  async list(options: ListOptions = {}) {
    const prefix = options.prefix ?? "";
    const after = decodeCursor(options.cursor);
    const limit = Math.min(Math.max(options.limit ?? 100, 1), MAX_LIST_LIMIT);
    const rows: Record<string, unknown>[] = [];
    this.transaction(() => {
      this.cleanupSync();
      this.db.exec({
        sql: "SELECT key,json,revision,expires_at expiresAt FROM kv WHERE namespace=? AND substr(key,1,length(?))=? AND key>? ORDER BY key LIMIT ?",
        bind: [this.namespace, prefix, prefix, after, limit + 1],
        rowMode: "object",
        resultRows: rows,
      });
    });
    const more = rows.length > limit;
    const page = rows.slice(0, limit);
    return {
      items: page.map((row) => ({
        key: row.key,
        value: JSON.parse(String(row.json)),
        revision: row.revision,
        expiresAt: row.expiresAt,
      })),
      cursor: more ? encodeCursor(String(page.at(-1)?.key)) : null,
    };
  }
  async batch(operations: BatchOperation[]) {
    this.transaction((changes) => {
      this.cleanupSync();
      for (const operation of operations) {
        if (operation.type === "set") {
          this.setSync(operation.key, operation.value, operation);
          changes.add(operation.key);
        } else if (this.removeSync(operation.key, operation.expectedRevision))
          changes.add(operation.key);
      }
    });
  }
  async clear() {
    this.transaction((changes) => {
      this.db.exec({ sql: "DELETE FROM kv WHERE namespace=?", bind: [this.namespace] });
      changes.add("*");
    });
  }
  async clearAccount() {
    this.transaction(() => {
      this.db.exec("DELETE FROM kv");
      nextExpiryByDb.set(this.db, Number.POSITIVE_INFINITY);
    });
    postStorageBroadcast(`desktop-storage-account-${this.databaseName}`, { key: "*" });
  }
  exportAccount(): AccountStorageEntry[] {
    const rows: Array<{ namespace: string; key: string; json: string; revision: number }> = [];
    this.transaction(() => {
      this.cleanupSync();
      this.db.exec({
        sql: "SELECT namespace,key,json,revision FROM kv WHERE expires_at IS NULL ORDER BY namespace,key",
        rowMode: "object",
        resultRows: rows,
      });
    });
    return rows.map((row) => ({
      appId: decodeNamespace(row.namespace),
      key: row.key,
      value: JSON.parse(row.json) as AccountStorageEntry["value"],
      revision: row.revision,
    }));
  }
  mergeAccount(operations: AccountStorageMutation[], identity: StorageIdentity): void {
    if (!Array.isArray(operations) || operations.length > 10_000)
      throw new Error("Invalid account snapshot merge");
    this.transaction(() => {
      this.cleanupSync();
      const namespaces = new Map<string, { service: SqliteNamespace; keys: Set<string> }>();
      for (const operation of operations) {
        let target = namespaces.get(operation.appId);
        if (!target) {
          target = {
            service: new SqliteNamespace(
              this.db,
              storageNamespace({ ...identity, appId: operation.appId }),
              this.databaseName,
            ),
            keys: new Set(),
          };
          namespaces.set(operation.appId, target);
        }
        if (target.keys.has(operation.key)) throw new Error("Duplicate account snapshot key");
        target.keys.add(operation.key);
        if (operation.type === "set")
          target.service.setSync(operation.key, operation.value, {
            ttlMs: null,
            expectedRevision: operation.expectedRevision,
          });
        else if (operation.type === "remove")
          target.service.removeSync(operation.key, operation.expectedRevision);
        else throw new Error("Invalid account snapshot operation");
      }
    });
    postStorageBroadcast(`desktop-storage-account-${this.databaseName}`, { key: "*" });
  }
  replaceAccount(entries: AccountStorageEntry[], identity: StorageIdentity): void {
    if (!Array.isArray(entries) || entries.length > 20_000)
      throw new Error("Invalid account snapshot replace");
    this.transaction(() => {
      this.db.exec("DELETE FROM kv");
      const now = Date.now();
      let nextExpiry = Number.POSITIVE_INFINITY;
      let totalBytes = 0;
      const namespaceBytes = new Map<string, number>();
      const encoder = new TextEncoder();
      for (const entry of entries) {
        if (!entry || typeof entry.appId !== "string" || typeof entry.key !== "string") continue;
        this.validateKey(entry.key);
        const expiresAt =
          typeof entry.expiresAt === "number" && Number.isFinite(entry.expiresAt)
            ? entry.expiresAt
            : null;
        if (expiresAt !== null && expiresAt <= now) continue;
        const json = serializeJson(entry.value);
        const bytes = encoder.encode(json).byteLength;
        if (bytes > MAX_ITEM_BYTES) this.fail("QUOTA_EXCEEDED", "Item exceeds 256 KiB");
        const namespace = storageNamespace({ ...identity, appId: entry.appId });
        const nsBytes = (namespaceBytes.get(namespace) ?? 0) + bytes;
        if (nsBytes > MAX_NAMESPACE_BYTES) this.fail("QUOTA_EXCEEDED", "Namespace exceeds 10 MiB");
        namespaceBytes.set(namespace, nsBytes);
        totalBytes += bytes;
        if (totalBytes > 32 * 1024 * 1024)
          this.fail("QUOTA_EXCEEDED", "Desktop storage exceeds 32 MiB");
        const revision =
          Number.isSafeInteger(entry.revision) && entry.revision >= 1 ? entry.revision : 1;
        this.db.exec({
          sql: "INSERT OR REPLACE INTO kv(namespace,key,json,revision,expires_at,bytes) VALUES(?,?,?,?,?,?)",
          bind: [namespace, entry.key, json, revision, expiresAt, bytes],
        });
        if (expiresAt !== null && expiresAt < nextExpiry) nextExpiry = expiresAt;
      }
      nextExpiryByDb.set(this.db, nextExpiry);
    });
    postStorageBroadcast(`desktop-storage-account-${this.databaseName}`, { key: "*" });
  }
  async status() {
    const rows: Record<string, unknown>[] = [];
    this.transaction(() => {
      this.cleanupSync();
      this.db.exec({
        sql: "SELECT COALESCE(SUM(bytes),0) usedBytes FROM kv WHERE namespace=?",
        bind: [this.namespace],
        rowMode: "object",
        resultRows: rows,
      });
    });
    return {
      persistent: true,
      backend: "opfs-sqlite",
      usedBytes: Number(rows[0]?.usedBytes ?? 0),
      quotaBytes: MAX_NAMESPACE_BYTES,
    };
  }
  private cleanupSync() {
    const now = Date.now();
    const nextExpiry = nextExpiryByDb.get(this.db) ?? 0;
    if (now < nextExpiry) return;
    this.db.exec({
      sql: "DELETE FROM kv WHERE expires_at IS NOT NULL AND expires_at<=?",
      bind: [now],
    });
    const rows: Record<string, unknown>[] = [];
    this.db.exec({
      sql: "SELECT MIN(expires_at) nextExpiry FROM kv WHERE expires_at IS NOT NULL",
      rowMode: "object",
      resultRows: rows,
    });
    const minExpiry = rows[0]?.nextExpiry;
    nextExpiryByDb.set(
      this.db,
      minExpiry === null || minExpiry === undefined ? Number.POSITIVE_INFINITY : Number(minExpiry),
    );
  }
  private setSync(key: string, value: unknown, options: SetOptions) {
    this.validateKey(key);
    const json = serializeJson(value);
    const bytes = new TextEncoder().encode(json).byteLength;
    if (bytes > MAX_ITEM_BYTES) this.fail("QUOTA_EXCEEDED", "Item exceeds 256 KiB");
    const current = this.revision(key);
    this.cas(current, options.expectedRevision);
    const revision = (current ?? 0) + 1;
    const ttl = options.ttlMs === undefined ? DEFAULT_TTL_MS : options.ttlMs;
    if (ttl !== null && (!Number.isFinite(ttl) || ttl < 0))
      this.fail("INVALID_ARGUMENT", "Invalid ttlMs");
    const expiresAt = ttl === null ? null : Date.now() + ttl;
    this.db.exec({
      sql: "INSERT INTO kv(namespace,key,json,revision,expires_at,bytes) VALUES(?,?,?,?,?,?) ON CONFLICT(namespace,key) DO UPDATE SET json=excluded.json,revision=excluded.revision,expires_at=excluded.expires_at,bytes=excluded.bytes",
      bind: [this.namespace, key, json, revision, expiresAt, bytes],
    });
    if (expiresAt !== null) {
      const tracked = nextExpiryByDb.get(this.db);
      if (tracked !== undefined && expiresAt < tracked) {
        nextExpiryByDb.set(this.db, expiresAt);
      }
    }
    const totals: Record<string, unknown>[] = [];
    this.db.exec({
      sql: "SELECT COALESCE(SUM(bytes),0) total FROM kv WHERE namespace=?",
      bind: [this.namespace],
      rowMode: "object",
      resultRows: totals,
    });
    if (Number(totals[0]?.total ?? 0) > MAX_NAMESPACE_BYTES)
      this.fail("QUOTA_EXCEEDED", "Namespace exceeds 10 MiB");
    return revision;
  }
  private removeSync(key: string, expected?: number | null) {
    this.validateKey(key);
    const current = this.revision(key);
    this.cas(current, expected);
    if (current === null) return false;
    this.db.exec({
      sql: "DELETE FROM kv WHERE namespace=? AND key=?",
      bind: [this.namespace, key],
    });
    return true;
  }
  private revision(key: string): number | null {
    const rows: Record<string, unknown>[] = [];
    this.db.exec({
      sql: "SELECT revision FROM kv WHERE namespace=? AND key=?",
      bind: [this.namespace, key],
      rowMode: "object",
      resultRows: rows,
    });
    return rows[0]?.revision === undefined ? null : Number(rows[0].revision);
  }
  private cas(actual: number | null, expected?: number | null) {
    if (expected !== undefined && actual !== expected)
      this.fail("CONFLICT", `Expected revision ${expected}, actual ${actual}`);
  }
  private transaction<T>(action: (changes: Set<string>) => T): T {
    const changes = new Set<string>();
    const value = executeTransaction(this.db, () => action(changes));
    for (const key of changes) this.broadcast(key);
    return value;
  }
  private validateKey(key: string) {
    if (!key || key.length > 512)
      this.fail("INVALID_ARGUMENT", "Key must contain 1 to 512 characters");
  }
  private fail(code: string, message: string): never {
    throw Object.assign(new Error(message), { code });
  }
  private broadcast(key: string) {
    postStorageBroadcast(`desktop-storage-${this.databaseName}-${this.namespace}`, { key });
  }
}

function decodeNamespace(value: string): string {
  if (!/^(?:[0-9a-f]{2})+$/.test(value)) throw new Error("Invalid storage namespace");
  return new TextDecoder("utf-8", { fatal: true }).decode(
    Uint8Array.from(value.match(/../g)!, (part) => Number.parseInt(part, 16)),
  );
}

function executeTransaction<T>(db: SqliteDatabase, action: () => T): T {
  let delay = 4;
  for (let attempt = 0; ; attempt++) {
    try {
      db.exec("BEGIN IMMEDIATE");
    } catch (error) {
      if (attempt >= 4 || !String(error).toLowerCase().includes("busy")) throw error;
      const until = Date.now() + delay;
      while (Date.now() < until) {
        /* Synchronous worker API: bounded 4–64 ms backoff. */
      }
      delay *= 2;
      continue;
    }
    break;
  }
  try {
    const value = action();
    db.exec("COMMIT");
    return value;
  } catch (error) {
    try {
      db.exec("ROLLBACK");
    } catch {
      /* COMMIT may already have ended the transaction. */
    }
    throw error;
  }
}
function encodeCursor(value: string) {
  return btoa(unescape(encodeURIComponent(value)));
}
function decodeCursor(value?: string) {
  if (!value) return "";
  try {
    return decodeURIComponent(escape(atob(value)));
  } catch {
    throw Object.assign(new Error("Invalid cursor"), { code: "INVALID_ARGUMENT" });
  }
}
