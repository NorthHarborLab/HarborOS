import type { DesktopBuckets, DesktopBucketsMethod } from "@desktop/contracts";

const defined = <T extends object>(value: T): T =>
  Object.fromEntries(Object.entries(value).filter(([, item]) => item !== undefined)) as T;

export function createBucketsClient(
  call: <T>(method: DesktopBucketsMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopBuckets {
  return {
    list: () => call("buckets.list", {}),
    listEntries: (query) => call("buckets.listEntries", { query: defined({ ...query }) }),
    tree: (bucketKey, parentId) => call("buckets.tree", defined({ bucketKey, parentId })),
    stat: (bucketKey, entryId) => call("buckets.stat", { bucketKey, entryId }),
    createFolder: (bucketKey, parentId, name) =>
      call("buckets.createFolder", { bucketKey, parentId, name }),
    upload: (input) => call("buckets.upload", { input: defined({ ...input }) }, 30 * 60_000),
    readText: (bucketKey, entryId) => call("buckets.readText", { bucketKey, entryId }, 60_000),
    writeText: (bucketKey, entryId, content, version) =>
      call("buckets.writeText", { bucketKey, entryId, content, version }, 60_000),
    readBlob: (bucketKey, entryId) => call("buckets.readBlob", { bucketKey, entryId }, 10 * 60_000),
    createMediaTicket: (bucketKey, entryId) =>
      call("buckets.createMediaTicket", { bucketKey, entryId }, 60_000),
    createDownloadTicket: (bucketKey, entryIds) =>
      call("buckets.createDownloadTicket", { bucketKey, entryIds }, 60_000),
    download: (bucketKey, entryIds) => call("buckets.download", { bucketKey, entryIds }, 60_000),
    rename: (bucketKey, entryId, name, version) =>
      call("buckets.rename", { bucketKey, entryId, name, version }),
    move: (bucketKey, entryIds, targetParentId) =>
      call("buckets.move", { bucketKey, entryIds, targetParentId }),
    copy: (input) => call("buckets.copy", { input: defined({ ...input }) }, 10 * 60_000),
    remove: (bucketKey, entryIds, recursive) =>
      call("buckets.remove", defined({ bucketKey, entryIds, recursive }), 5 * 60_000),
    createShareLink: (bucketKey, entryId, expiresInSeconds) =>
      call("buckets.createShareLink", defined({ bucketKey, entryId, expiresInSeconds })),
  };
}
