export type BrowserStorageEngineKind = "opfs-sqlite" | "indexeddb" | "memory";

export type SyncStatus = "idle" | "hydrating" | "syncing" | "synced" | "offline" | "error";

export interface StoredCacheEntry {
  readonly appId: string;
  readonly key: string;
  readonly valueJson: string;
  readonly revision: number;
  readonly updatedAtMs: number;
}

export interface StorageMutationItem {
  readonly appId: string;
  readonly key: string;
  readonly valueJson: string | null;
}

export interface AppStorageUsageRow {
  readonly appId: string;
  readonly count: number;
  readonly bytes: number;
}

export interface StorageEngineStatus {
  readonly engine: BrowserStorageEngineKind;
  readonly persistent: boolean;
  readonly reason?: string;
}

export interface LocalStorageEngine {
  readonly kind: BrowserStorageEngineKind;
  status(): StorageEngineStatus;
  getAll(): Promise<StoredCacheEntry[]>;
  set(appId: string, key: string, valueJson: string, revision: number, updatedAtMs: number): Promise<void>;
  remove(appId: string, key: string): Promise<void>;
  replaceAll(entries: readonly StoredCacheEntry[]): Promise<void>;
  deleteApp(appId: string): Promise<void>;
  clearAll(): Promise<void>;
  dispose(): void;
}
