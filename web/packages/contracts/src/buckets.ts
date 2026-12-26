export type DesktopBucketStorageMode = "app-dir" | "full";
export type DesktopBucketAccessLevel = "none" | "read" | "write" | "read-write";
export type DesktopBucketEntryKind = "file" | "folder";
export type DesktopBucketEntryStatus = "ready" | "pending" | "deleting";

export interface DesktopBucketAccessSummary {
  accessLevel: DesktopBucketAccessLevel;
  canRead: boolean;
  canWrite: boolean;
  canDelete: boolean;
  writeOnlyDropBox: boolean;
}

export interface DesktopBucketSummary extends DesktopBucketAccessSummary {
  id: string;
  key: string;
  name: string;
  description: string | null;
  providerKind: string;
  maxFileBytes: string;
  defaultGrantSeconds: number;
  maximumGrantSeconds: number;
}

export interface DesktopBucketEntry {
  id: string;
  bucketId: string;
  bucketKey: string | null;
  parentId: string | null;
  name: string;
  kind: DesktopBucketEntryKind;
  contentType: string | null;
  size: string | null;
  sha256: string | null;
  managedSource: string | null;
  createdByAccountId: string | null;
  status: DesktopBucketEntryStatus;
  createdAt: string;
  updatedAt: string;
  version: string;
}

export interface DesktopBucketBreadcrumb {
  id: string;
  name: string;
}

export interface DesktopBucketEntriesQuery {
  bucketKey: string;
  parentId?: string | null;
  search?: string;
  kind?: DesktopBucketEntryKind;
  sortBy?: "name" | "size" | "updatedAt" | "kind";
  sortOrder?: "asc" | "desc";
  page?: number;
  pageSize?: number;
}

export interface DesktopBucketEntryPage {
  bucketKey: string;
  bucketName: string;
  access: DesktopBucketAccessSummary;
  items: DesktopBucketEntry[];
  total: number;
  page: number;
  pageSize: number;
  breadcrumbs: DesktopBucketBreadcrumb[];
}

export interface DesktopBucketTreeNode {
  id: string;
  name: string;
  parentId: string | null;
  hasChildren: boolean;
}

export interface DesktopBucketTextContent {
  id: string;
  name: string;
  contentType: string | null;
  size: string | null;
  version: string;
  content: string;
  cacheHit: boolean;
}

export interface DesktopBucketBlobContent {
  blob: Blob;
  contentType: string;
  name: string;
}

export interface DesktopBucketMediaTicket {
  ticket: string;
  url: string;
  contentType: string | null;
  size: string | null;
  name: string;
  expiresAtUtc: string;
}

export interface DesktopBucketDownloadTicket {
  ticket: string;
  url: string;
  fileName: string;
  isArchive: boolean;
  totalBytes: string | null;
  expiresAtUtc: string;
}

export interface DesktopBucketShareLink {
  token: string;
  url: string;
  fileName: string;
  expiresAtUtc: string;
}

export interface DesktopBucketUploadInput {
  bucketKey: string;
  parentId?: string | null;
  file: Blob;
  name?: string;
  relativePath?: string | null;
}

export interface DesktopBucketCopyInput {
  bucketKey: string;
  entryId: string;
  targetParentId: string | null;
  name?: string | null;
  version: string;
  targetBucketKey?: string | null;
}

export interface DesktopBuckets {
  list(): Promise<DesktopBucketSummary[]>;
  listEntries(query: DesktopBucketEntriesQuery): Promise<DesktopBucketEntryPage>;
  tree(bucketKey: string, parentId?: string | null): Promise<DesktopBucketTreeNode[]>;
  stat(bucketKey: string, entryId: string): Promise<DesktopBucketEntry>;
  createFolder(
    bucketKey: string,
    parentId: string | null,
    name: string,
  ): Promise<DesktopBucketEntry>;
  upload(input: DesktopBucketUploadInput): Promise<DesktopBucketEntry>;
  readText(bucketKey: string, entryId: string): Promise<DesktopBucketTextContent>;
  writeText(
    bucketKey: string,
    entryId: string,
    content: string,
    version: string,
  ): Promise<DesktopBucketEntry>;
  readBlob(bucketKey: string, entryId: string): Promise<DesktopBucketBlobContent>;
  createMediaTicket(bucketKey: string, entryId: string): Promise<DesktopBucketMediaTicket>;
  createDownloadTicket(bucketKey: string, entryIds: string[]): Promise<DesktopBucketDownloadTicket>;
  download(bucketKey: string, entryIds: string[]): Promise<void>;
  rename(
    bucketKey: string,
    entryId: string,
    name: string,
    version: string,
  ): Promise<DesktopBucketEntry>;
  move(
    bucketKey: string,
    entryIds: string[],
    targetParentId: string | null,
  ): Promise<DesktopBucketEntry[]>;
  copy(input: DesktopBucketCopyInput): Promise<DesktopBucketEntry>;
  remove(
    bucketKey: string,
    entryIds: string[],
    recursive?: boolean,
  ): Promise<{ deletedCount: number }>;
  createShareLink(
    bucketKey: string,
    entryId: string,
    expiresInSeconds?: number,
  ): Promise<DesktopBucketShareLink>;
}

export type DesktopBucketsMethod = `buckets.${keyof DesktopBuckets}`;
