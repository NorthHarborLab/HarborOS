import type { DesktopStorageAdmin, DesktopStorageAdminMethod } from "@desktop/contracts";

const defined = <T extends object>(value: T): T =>
  Object.fromEntries(Object.entries(value).filter(([, item]) => item !== undefined)) as T;

export function createStorageAdminClient(
  call: <T>(method: DesktopStorageAdminMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopStorageAdmin {
  return {
    maintenancePolicy: () => call("storageAdmin.maintenancePolicy", {}),
    updateMaintenancePolicy: (input) =>
      call("storageAdmin.updateMaintenancePolicy", { input: defined({ ...input }) }),
    cacheStatus: () => call("storageAdmin.cacheStatus", {}),
    clearCache: () => call("storageAdmin.clearCache", {}, 60_000),
    providers: (query) => call("storageAdmin.providers", { query: defined({ ...query }) }),
    providerSecretRecords: () => call("storageAdmin.providerSecretRecords", {}),
    createProvider: (input) => call("storageAdmin.createProvider", { input }),
    updateProvider: (id, input) =>
      call("storageAdmin.updateProvider", { id, input: defined({ ...input }) }),
    deleteProvider: (id, version) => call("storageAdmin.deleteProvider", { id, version }),
    testProvider: (id) => call("storageAdmin.testProvider", { id }, 60_000),
    profiles: () => call("storageAdmin.profiles", {}),
    buckets: (query) => call("storageAdmin.buckets", { query: defined({ ...query }) }),
    createBucket: (input) => call("storageAdmin.createBucket", { input: defined({ ...input }) }),
    updateBucket: (id, input) =>
      call("storageAdmin.updateBucket", { id, input: defined({ ...input }) }),
    deleteBucket: (id, version) => call("storageAdmin.deleteBucket", { id, version }),
    bucketAccountOptions: () => call("storageAdmin.bucketAccountOptions", {}),
    bucketPermissions: (bucketId) => call("storageAdmin.bucketPermissions", { bucketId }),
    updateBucketPermissions: (bucketId, input) =>
      call("storageAdmin.updateBucketPermissions", { bucketId, input }),
    transferLocalToBucket: (input) =>
      call("storageAdmin.transferLocalToBucket", { input: defined({ ...input }) }, 60_000),
    transferBucketToLocal: (input) =>
      call("storageAdmin.transferBucketToLocal", { input: defined({ ...input }) }, 60_000),
    transferJobStatus: (jobId) => call("storageAdmin.transferJobStatus", { jobId }),
    cancelTransferJob: (jobId) => call("storageAdmin.cancelTransferJob", { jobId }),
    localPlaces: (sudo) => call("storageAdmin.localPlaces", defined({ sudo })),
    localEntries: (query) => call("storageAdmin.localEntries", { query: defined({ ...query }) }),
    localTree: (path, showHidden, sudo) =>
      call("storageAdmin.localTree", defined({ path, showHidden, sudo })),
    localProperties: (path, sudo) => call("storageAdmin.localProperties", defined({ path, sudo })),
    localSearch: (query) => call("storageAdmin.localSearch", { query: defined({ ...query }) }),
    localCalculateSize: (path, sudo) =>
      call("storageAdmin.localCalculateSize", defined({ path, sudo }), 5 * 60_000),
    localCreateDirectory: (parentPath, name, sudo) =>
      call("storageAdmin.localCreateDirectory", defined({ parentPath, name, sudo })),
    localCopy: (input) =>
      call("storageAdmin.localCopy", { input: defined({ ...input }) }, 10 * 60_000),
    localMove: (input) =>
      call("storageAdmin.localMove", { input: defined({ ...input }) }, 10 * 60_000),
    localRename: (path, newName, sudo) =>
      call("storageAdmin.localRename", defined({ path, newName, sudo })),
    localStartDelete: (paths, permanent, sudo) =>
      call("storageAdmin.localStartDelete", { paths, permanent, sudo }),
    localDeleteStatus: (jobId) => call("storageAdmin.localDeleteStatus", { jobId }),
    localTrashList: (page, pageSize) => call("storageAdmin.localTrashList", { page, pageSize }),
    localTrashPolicy: () => call("storageAdmin.localTrashPolicy", {}),
    updateLocalTrashPolicy: (input) =>
      call("storageAdmin.updateLocalTrashPolicy", { input: defined({ ...input }) }),
    localStartPurge: (selection) => call("storageAdmin.localStartPurge", selection),
    localStartRestore: (selection) => call("storageAdmin.localStartRestore", selection),
    localSetPermissions: (input) =>
      call("storageAdmin.localSetPermissions", { input: defined({ ...input }) }, 5 * 60_000),
    localReadContent: (path, sudo) =>
      call("storageAdmin.localReadContent", defined({ path, sudo }), 60_000),
    localWriteContent: (input) =>
      call("storageAdmin.localWriteContent", { input: defined({ ...input }) }, 60_000),
    localCreateMediaTicket: (path, sudo) =>
      call("storageAdmin.localCreateMediaTicket", defined({ path, sudo }), 60_000),
    localIndexStatus: (sudo) => call("storageAdmin.localIndexStatus", defined({ sudo })),
    localUpdateIndexIgnoreRules: (input) =>
      call("storageAdmin.localUpdateIndexIgnoreRules", { input: defined({ ...input }) }),
    localScanIndex: (rootPath, watchEnabled, sudo) =>
      call("storageAdmin.localScanIndex", defined({ rootPath, watchEnabled, sudo })),
    localRemoveIndexRoot: (rootPath, sudo) =>
      call("storageAdmin.localRemoveIndexRoot", defined({ rootPath, sudo })),
    localArchiveEntries: (path) => call("storageAdmin.localArchiveEntries", { path }, 60_000),
    localCompress: (input) =>
      call("storageAdmin.localCompress", { input: defined({ ...input }) }, 60_000),
    localExtract: (input) =>
      call("storageAdmin.localExtract", { input: defined({ ...input }) }, 60_000),
    localArchiveJob: (jobId) => call("storageAdmin.localArchiveJob", { jobId }),
    localCancelArchiveJob: (jobId) => call("storageAdmin.localCancelArchiveJob", { jobId }),
    localCreateUploadSession: (input) =>
      call("storageAdmin.localCreateUploadSession", { input: defined({ ...input }) }, 60_000),
    localGetUploadSession: (sessionId) => call("storageAdmin.localGetUploadSession", { sessionId }),
    localUploadPart: (sessionId, partNumber, chunk) =>
      call("storageAdmin.localUploadPart", { sessionId, partNumber, chunk }, 5 * 60_000),
    localCompleteUploadSession: (sessionId) =>
      call("storageAdmin.localCompleteUploadSession", { sessionId }, 5 * 60_000),
    localAbortUploadSession: (sessionId) =>
      call("storageAdmin.localAbortUploadSession", { sessionId }, 60_000),
    localDownload: (paths) => call("storageAdmin.localDownload", { paths }, 60_000),
    localCreateDownloadTicket: (paths) =>
      call("storageAdmin.localCreateDownloadTicket", { paths }, 60_000),
  };
}
