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
import { DEFAULT_TTL_MS, MAX_ITEM_BYTES, MAX_LIST_LIMIT, MAX_NAMESPACE_BYTES } from "./constants";
import { StorageError } from "./errors";
import { serializeJson } from "./json";

interface Row {
  json: string;
  revision: number;
  expiresAt: number | null;
  bytes: number;
}

export class MemoryStorageService implements StorageService {
  private readonly listeners = new Set<(event: StorageInvalidation) => void>();
  constructor(
    private readonly reason = "OPFS SQLite is unavailable",
    private readonly now: () => number = Date.now,
    private rows: Map<string, Row> = new Map(),
    private readonly reserve?: (bytes: number) => void,
  ) {}
  async get<T>(key: string): Promise<StorageValue<T> | null> {
    this.validateKey(key);
    const row = this.live(key);
    return row
      ? { value: JSON.parse(row.json) as T, revision: row.revision, expiresAt: row.expiresAt }
      : null;
  }
  async set(
    key: string,
    value: unknown,
    options: { ttlMs?: number | null; expectedRevision?: number | null } = {},
  ): Promise<StorageMutationResult> {
    const copy = new Map(this.rows);
    const revision = this.applySet(copy, key, value, options.ttlMs, options.expectedRevision);
    this.commit(copy);
    this.notify(key);
    return { revision };
  }
  async remove(key: string, options: { expectedRevision?: number | null } = {}): Promise<boolean> {
    this.validateKey(key);
    const current = this.live(key);
    this.assertRevision(current, options.expectedRevision);
    const removed = this.rows.delete(key);
    if (removed) {
      this.commit(this.rows);
      this.notify(key);
    }
    return removed;
  }
  async list<T>(options: StorageListOptions = {}): Promise<StorageListResult<T>> {
    const prefix = options.prefix ?? "";
    const limit = Math.min(Math.max(options.limit ?? 100, 1), MAX_LIST_LIMIT);
    const after = decodeCursor(options.cursor);
    this.cleanup();
    const keys = [...this.rows.keys()]
      .filter((key) => key.startsWith(prefix) && key > after)
      .sort();
    const page = keys.slice(0, limit);
    const items = page.map((key) => {
      const row = this.rows.get(key)!;
      return {
        key,
        value: JSON.parse(row.json) as T,
        revision: row.revision,
        expiresAt: row.expiresAt,
      };
    });
    return { items, cursor: keys.length > limit ? encodeCursor(page.at(-1)!) : null };
  }
  async batch(operations: StorageBatchOperation[]): Promise<void> {
    this.commit(this.prepareBatch(operations));
    for (const operation of operations) this.notify(operation.key);
  }
  /** Validate all namespaces and reserve their combined budget before changing any data. */
  static batchAcrossNamespaces(
    batches: Map<MemoryStorageService, StorageBatchOperation[]>,
    reserve: (sizes: ReadonlyMap<MemoryStorageService, number>) => void,
  ): void {
    const prepared = new Map<MemoryStorageService, Map<string, Row>>();
    const sizes = new Map<MemoryStorageService, number>();
    for (const [service, operations] of batches) {
      const rows = service.prepareBatch(operations);
      prepared.set(service, rows);
      sizes.set(
        service,
        [...rows.values()].reduce((sum, row) => sum + row.bytes, 0),
      );
    }
    // The shared reservation updates every namespace's accounting in one synchronous step.
    reserve(sizes);
    for (const [service, rows] of prepared) service.rows = rows;
    for (const [service, operations] of batches)
      for (const operation of operations) service.notify(operation.key);
  }
  async clear(): Promise<void> {
    this.commit(new Map());
    this.notify("*");
  }
  async status(): Promise<StorageStatus> {
    this.cleanup();
    return {
      persistent: false,
      backend: "memory",
      usedBytes: [...this.rows.values()].reduce((sum, row) => sum + row.bytes, 0),
      quotaBytes: MAX_NAMESPACE_BYTES,
      reason: this.reason,
    };
  }
  onChange(listener: (event: StorageInvalidation) => void): () => void {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }
  private commit(rows: Map<string, Row>): void {
    this.reserve?.([...rows.values()].reduce((sum, row) => sum + row.bytes, 0));
    this.rows = rows;
  }
  private prepareBatch(operations: StorageBatchOperation[]): Map<string, Row> {
    const copy = new Map(this.rows);
    for (const key of copy.keys()) this.live(key, copy);
    for (const operation of operations) {
      if (operation.type === "set")
        this.applySet(
          copy,
          operation.key,
          operation.value,
          operation.ttlMs,
          operation.expectedRevision,
        );
      else if (operation.type === "remove")
        this.applyRemove(copy, operation.key, operation.expectedRevision);
      else throw new StorageError("INVALID_ARGUMENT", "Unknown storage mutation");
    }
    return copy;
  }
  private notify(key: string | "*"): void {
    for (const listener of this.listeners) listener({ key, source: "local" });
  }
  private live(key: string, rows = this.rows): Row | undefined {
    const row = rows.get(key);
    if (row && row.expiresAt !== null && row.expiresAt <= this.now()) {
      rows.delete(key);
      if (rows === this.rows) this.commit(rows);
      return undefined;
    }
    return row;
  }
  private cleanup(): void {
    for (const key of this.rows.keys()) this.live(key);
  }
  private applySet(
    rows: Map<string, Row>,
    key: string,
    value: unknown,
    ttlMs?: number | null,
    expected?: number | null,
  ): number {
    this.validateKey(key);
    const json = serializeJson(value);
    const bytes = new TextEncoder().encode(json).byteLength;
    if (bytes > MAX_ITEM_BYTES) throw new StorageError("QUOTA_EXCEEDED", "Item exceeds 256 KiB");
    const current = this.live(key, rows);
    this.assertRevision(current, expected);
    const revision = (current?.revision ?? 0) + 1;
    const ttl = ttlMs === undefined ? DEFAULT_TTL_MS : ttlMs;
    if (ttl !== null && (!Number.isFinite(ttl) || ttl < 0))
      throw new StorageError(
        "INVALID_ARGUMENT",
        "ttlMs must be null or a non-negative finite number",
      );
    const next = { json, bytes, revision, expiresAt: ttl === null ? null : this.now() + ttl };
    rows.set(key, next);
    const total = [...rows.values()].reduce((sum, row) => sum + row.bytes, 0);
    if (total > MAX_NAMESPACE_BYTES)
      throw new StorageError("QUOTA_EXCEEDED", "Namespace exceeds 10 MiB");
    return revision;
  }
  private applyRemove(rows: Map<string, Row>, key: string, expected?: number | null): void {
    this.validateKey(key);
    const current = this.live(key, rows);
    this.assertRevision(current, expected);
    rows.delete(key);
  }
  private assertRevision(row: Row | undefined, expected?: number | null): void {
    if (expected === undefined) return;
    const actual = row?.revision ?? null;
    if (actual !== expected)
      throw new StorageError("CONFLICT", `Expected revision ${expected}, actual ${actual}`);
  }
  private validateKey(key: string): void {
    if (!key || key.length > 512)
      throw new StorageError("INVALID_ARGUMENT", "Key must contain 1 to 512 characters");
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
