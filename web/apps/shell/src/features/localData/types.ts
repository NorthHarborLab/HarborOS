import type { StorageJson } from "@desktop/storage";

export interface DesktopStorageItem {
  appId: string;
  key: string;
  value: StorageJson;
  revision: number;
  expiresAt?: number | null;
}

export interface DesktopStorageSnapshot {
  entries: DesktopStorageItem[];
  updatedAt: string | null;
}

export type DesktopStorageMutation =
  | {
      type: "set";
      appId: string;
      key: string;
      value: StorageJson;
      expiresAt?: number | null;
      expectedRevision?: number | null;
    }
  | {
      type: "remove";
      appId: string;
      key: string;
      expectedRevision?: number | null;
    }
  | {
      type: "clearApp";
      appId: string;
    }
  | {
      type: "clearAccount";
      appId: "__desktop__";
    };

export interface DesktopStorageMutateResponse {
  applied: number;
  updatedAt: string;
}

export type DesktopStorageSyncState = "idle" | "loading" | "synced" | "syncing" | "error";
