export type StorageJson =
  | null
  | boolean
  | number
  | string
  | StorageJson[]
  | { [key: string]: StorageJson };
export interface AccountStorageEntry {
  appId: string;
  key: string;
  value: StorageJson;
  revision: number;
  expiresAt?: number | null;
}
export interface AccountStorageMutation {
  appId: string;
  key: string;
  type: "set" | "remove";
  value?: StorageJson;
  expectedRevision: number | null;
}
