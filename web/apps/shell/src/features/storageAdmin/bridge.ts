import type {
  DesktopStorageAdmin,
  DesktopStorageAdminKind,
  DesktopTasks,
  DesktopStorageBucket,
  DesktopStorageProvider,
  DesktopStorageProviderCreate,
  DesktopStorageProviderUpdate,
  DesktopStoragePageQuery,
  DesktopStorageTransferJob,
  DesktopLocalToBucketTransferInput,
  DesktopBucketToLocalTransferInput,
} from "@desktop/contracts";
import { canOpenApp, createSnowflakeId, type AppManifest } from "@desktop/core";
import { canUseModulePermission } from "../desktop/moduleAccess";
import { parseSecretRecordPaths } from "../secrets/recordPaths";
import { pageItems, required, unavailable } from "../hostServices/native";
import { localClient, uploadPath } from "./localClient";
import { requestUrl } from "../auth/requestUrl";
import { parseLocalDownloadTicket, parseLocalFileMediaTicket } from "./localFiles";
import { startLocalDownload } from "./localDownload";
import {
  bucketEntries,
  bucketConfigs,
  bucketRoot,
  baseName,
  downloadBlob,
  files,
  maxFileBytes,
  relative,
  workspace,
  type Bucket,
} from "./workspace";
export function canUseStorageAdmin(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  kind: DesktopStorageAdminKind,
  permission: string,
): boolean {
  const hasDirectKind = running.storageManagement === kind && installed?.storageManagement === kind;
  const hasHostSftpLocalRead =
    kind === "local-files" &&
    permission === "storage.local-file/read" &&
    running.hostSftp === true &&
    installed?.hostSftp === true &&
    canUseModulePermission(running, installed, permissions, "host.sftp/read");
  const hasEntryAccess =
    kind === "local-files"
      ? canUseModulePermission(running, installed, permissions, "storage.local-file/read")
      : canUseModulePermission(running, installed, permissions, "storage.bucket/read") ||
        canUseModulePermission(running, installed, permissions, "storage.provider/read");
  return Boolean(
    installed &&
    (hasDirectKind || hasHostSftpLocalRead) &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    hasEntryAccess &&
    canUseModulePermission(running, installed, permissions, permission),
  );
}

const bucketPath = files + "/buckets";
function bucket(b: Bucket): DesktopStorageBucket {
  const updatedAt = new Date(b.updatedAtMs).toISOString();
  return {
    id: b.id,
    key: b.bucketName,
    name: b.name,
    description: b.prefix || null,
    profileName: b.name,
    provider: b.provider,
    maxFileBytes: String(maxFileBytes),
    defaultGrantSeconds: 60,
    maximumGrantSeconds: 60,
    defaultAccess: "private",
    allowBackupTarget: false,
    permissionCount: 0,
    enabled: b.enabled,
    createdAt: updatedAt,
    updatedAt,
    version: String(b.updatedAtMs),
  };
}
function provider(b: Bucket): DesktopStorageProvider {
  const updatedAt = new Date(b.updatedAtMs).toISOString();
  return {
    id: b.id,
    key: b.provider === "local" ? b.bucketName : b.accessKeyId,
    name: b.name,
    kind:
      b.provider === "local"
        ? "local"
        : b.provider === "r2"
          ? "cloudflare-r2"
          : b.provider === "oss"
            ? "alibaba-oss"
            : "s3-compatible",
    endpoint: b.endpoint,
    region: b.region,
    bucket: b.bucketName,
    rootPath: b.prefix,
    forcePathStyle: b.provider === "minio",
    accessMode: "private",
    secretReference: b.secretKeyRef ?? null,
    credentialsConfigured: !!b.secretKeyRef,
    enabled: b.enabled,
    createdAt: updatedAt,
    updatedAt,
    version: String(b.updatedAtMs),
  };
}
function page<T extends { name: string; key: string }>(items: T[], q: DesktopStoragePageQuery) {
  return pageItems(
    items.filter(
      (i) => !q.search || [i.name, i.key].join(" ").toLowerCase().includes(q.search.toLowerCase()),
    ),
    q.page,
    q.pageSize,
  );
}
const archivePath = (id: string) => "archives/jobs/" + encodeURIComponent(id);

export function createStorageAdminBridge(options: {
  accountId: string;
  active(): boolean;
  can(permission: string): boolean;
  canListLocalEntries?(): boolean;
  kind: DesktopStorageAdminKind;
  onChanged(): Promise<void>;
  origin?(): string;
  registerTaskCancellation?(id: string, cancel: () => void): () => void;
  signal: AbortSignal;
  tasks?: DesktopTasks;
}): DesktopStorageAdmin {
  let saving = false;

  function requireKind(...kinds: DesktopStorageAdminKind[]): void {
    if (!kinds.includes(options.kind))
      throw Object.assign(new Error("模块未声明该存储管理能力"), {
        code: "FORBIDDEN",
        status: 403,
      });
  }

  function requireAccess(permissionOrCheck: string | (() => boolean)): void {
    const allowed =
      typeof permissionOrCheck === "function"
        ? permissionOrCheck()
        : options.can(permissionOrCheck);
    if (options.signal.aborted || !options.active() || !allowed)
      throw Object.assign(new Error("没有存储管理操作权限，或模块权限已撤销"), {
        code: "FORBIDDEN",
        status: 403,
      });
  }

  function local(action = "read") {
    requireKind("local-files");
    requireAccess("storage.local-file/" + action);
  }
  function object(permission: string) {
    requireKind("object-storage");
    requireAccess("storage." + permission);
  }
  const bucketFs = (permission: string) => workspace(options.signal, () => object(permission));
  async function mutate<T>(check: () => void, operation: () => Promise<T>) {
    check();
    if (saving) throw Object.assign(new Error("busy"), { code: "BUSY", status: 409 });
    saving = true;
    try {
      const result = await operation();
      check();
      await options.onChanged();
      check();
      return result;
    } finally {
      saving = false;
    }
  }
  const { localRequest, createFile } = localClient(options.signal);
  function read<T>(path: string, query?: object, check = () => local()): Promise<T> {
    return localRequest(requestUrl(path, query), check);
  }
  function change<T>(
    action: string,
    path: string,
    body?: object,
    method: "POST" | "PUT" | "DELETE" = "POST",
  ): Promise<T> {
    const check = () => local(action);
    return mutate(check, () => localRequest<T>(path, check, method, body));
  }
  async function configs(permission = "bucket/read") {
    return (await bucketFs(permission).send<{ items: Bucket[] }>(bucketPath)).items;
  }
  function saveConfig(permission: string, body: Omit<Bucket, "id" | "updatedAtMs">, id?: string) {
    return mutate(
      () => object(permission),
      () =>
        bucketFs(permission).send<Bucket>(
          id ? bucketPath + "/" + encodeURIComponent(id) : bucketPath,
          id ? "PUT" : "POST",
          body,
        ),
    );
  }
  async function saveProvider(
    i: DesktopStorageProviderCreate | DesktopStorageProviderUpdate,
    id?: string,
  ) {
    const permission = id ? "provider/edit" : "provider/create";
    object(permission);
    if (i.kind === "tencent-cos") return unavailable();
    const key =
      "key" in i
        ? i.key
        : required((await configs("provider/read")).find((b) => b.id === id)).accessKeyId;
    return provider(
      await saveConfig(
        permission,
        {
          name: i.name,
          provider:
            i.kind === "local"
              ? "local"
              : i.kind === "alibaba-oss"
                ? "oss"
                : i.kind === "cloudflare-r2"
                  ? "r2"
                  : i.forcePathStyle
                    ? "minio"
                    : "s3",
          endpoint: i.endpoint ?? "",
          bucketName: i.bucket ?? "",
          region: i.region || "auto",
          accessKeyId: key,
          secretKeyRef: i.secretReference,
          prefix: i.rootPath ?? "",
          enabled: i.enabled,
        },
        id,
      ),
    );
  }
  async function saveBucket(
    i: { name: string; profileName: string; enabled: boolean; key?: string },
    id?: string,
  ) {
    const permission = id ? "bucket/edit" : "bucket/create";
    object(permission);
    const list = await configs();
    const existing = list.find((b) => b.id === id);
    const profile = required(
      list.find((b) => b.name === i.profileName || b.id === i.profileName) ?? existing,
    );
    const { provider, endpoint, region, accessKeyId, secretKeyRef, prefix } = profile;
    return bucket(
      await saveConfig(
        permission,
        {
          name: i.name,
          provider,
          endpoint,
          bucketName: i.key ?? existing?.bucketName ?? profile.bucketName,
          region,
          accessKeyId,
          secretKeyRef: secretKeyRef ?? null,
          prefix,
          enabled: i.enabled,
        },
        id,
      ),
    );
  }
  function removeConfig(permission: string, id: string) {
    return mutate(
      () => object(permission),
      () => bucketFs(permission).send<void>(bucketPath + "/" + encodeURIComponent(id), "DELETE"),
    );
  }
  async function downloadTicket(paths: string[], sudo?: boolean) {
    return parseLocalDownloadTicket(
      await localRequest("download-tickets", () => local(), "POST", { paths, sudo }),
      options.origin?.(),
    );
  }
  const transfers = new Map<string, DesktopStorageTransferJob>();
  const { resolve } = bucketEntries(options.signal);
  async function transfer(
    i: DesktopLocalToBucketTransferInput | DesktopBucketToLocalTransferInput,
  ) {
    const toBucket = "targetBucketKey" in i;
    const check = () => {
      local(toBucket ? "read" : "create");
      requireAccess("storage.file/read");
    };
    check();
    // A workspace copy is bounded, and the kernel does not offer atomic cross-directory moves.
    if (i.moveSource) return unavailable();
    return mutate(check, async () => {
      const createdAtUtc = new Date().toISOString();
      const client = workspace(options.signal, check);
      const bucketKey = toBucket ? i.targetBucketKey : i.sourceBucketKey;
      const configs = bucketConfigs((await client.send<{ items: Bucket[] }>(bucketPath)).items);
      const bucket = required(configs.get(bucketKey));
      const root = bucketRoot(bucket);
      const objects = workspace(options.signal, check, bucket);
      const sources = toBucket ? i.localPaths : i.entryIds.map((id) => resolve(root, id));
      const dir = toBucket ? resolve(root, i.targetParentId) : i.targetLocalDirectory;
      let totalBytes = 0;
      for (const source of sources) {
        if (toBucket) {
          const target = relative(dir, baseName(source));
          await objects.requireVacant(target);
          const ticket = await downloadTicket([source], i.sudo);
          if (ticket.isArchiveStream) return unavailable();
          const blob = await downloadBlob(ticket.downloadUrl, options.signal, check);
          if (blob.size > maxFileBytes) throw new Error("file_too_large");
          totalBytes += (await objects.upload(target, new Uint8Array(await blob.arrayBuffer())))
            .sizeBytes;
        } else {
          const blob = await objects.download(source);
          totalBytes += (await createFile(dir, baseName(source), blob, check, i.sudo)).sizeBytes;
        }
      }
      const job: DesktopStorageTransferJob = {
        jobId: createSnowflakeId(),
        direction: toBucket ? "local-to-bucket" : "bucket-to-local",
        bucketKey,
        status: "completed",
        totalFiles: sources.length,
        completedFiles: sources.length,
        totalBytes,
        transferredBytes: totalBytes,
        currentItem: null,
        errorMessage: null,
        createdAtUtc,
        completedAtUtc: new Date().toISOString(),
      };
      transfers.set(job.jobId, job);
      return job;
    });
  }
  const disabled = {
    scheduleKind: "interval" as const,
    intervalSeconds: 86400,
    cronExpression: null,
    timeZoneId: "UTC",
    revision: "",
    updatedAtUtc: "",
    synced: false,
  };
  return {
    async maintenancePolicy() {
      object("file/read");
      return { ...disabled, sessionCleanupEnabled: false };
    },
    updateMaintenancePolicy: unavailable,
    async cacheStatus() {
      requireAccess("storage.bucket/read");
      return {
        enabled: false,
        blobCount: 0,
        blobBytes: "0",
        maxTotalBytes: "0",
        maxSingleFileBytes: "0",
        hitCount: 0,
        missCount: 0,
      };
    },
    clearCache: unavailable,
    async providers(q) {
      return page((await configs("provider/read")).map(provider), q);
    },
    async providerSecretRecords() {
      const check = () => {
        object("provider/read");
        requireAccess("secret.vault/read");
      };
      const { items } = await workspace(options.signal, check).send<{
        items: { secretKey: string }[];
      }>("/api/system/secrets");
      return parseSecretRecordPaths(items.map((s) => s.secretKey));
    },
    createProvider: (i) => saveProvider(i),
    updateProvider: (id, i) => saveProvider(i, id),
    deleteProvider: (id) => removeConfig("provider/delete", id),
    testProvider: unavailable,
    async profiles() {
      return (await configs()).map((b) => ({ name: b.name, provider: b.provider }));
    },
    async buckets(q) {
      return page((await configs()).map(bucket), q);
    },
    createBucket: (i) => saveBucket(i),
    updateBucket: (id, i) => saveBucket(i, id),
    deleteBucket: (id) => removeConfig("bucket/delete", id),
    async bucketAccountOptions() {
      object("bucket/read");
      return [];
    },
    async bucketPermissions(id) {
      const b = required((await configs()).find((b) => b.id === id));
      return {
        bucketId: id,
        bucketName: b.name,
        bucketKey: b.bucketName,
        defaultAccess: "private",
        version: String(b.updatedAtMs),
        rules: [],
      };
    },
    updateBucketPermissions: unavailable,
    transferLocalToBucket: transfer,
    transferBucketToLocal: transfer,
    async transferJobStatus(id) {
      requireKind("local-files");
      requireAccess("storage.file/read");
      return required(transfers.get(id));
    },
    cancelTransferJob: unavailable,
    localPlaces: (sudo) => read("places", { sudo }),
    async localEntries(q) {
      requireKind("local-files");
      return read("entries", q, () =>
        requireAccess(
          () =>
            options.can("storage.local-file/read") ||
            (!q.sudo && options.canListLocalEntries?.() === true),
        ),
      );
    },
    localTree: (path, showHidden, sudo) => read("tree", { path, showHidden, sudo }),
    localProperties: (path, sudo) => read("properties", { path, sudo }),
    localSearch: (q) => read("search", q),
    localCalculateSize: (path, sudo) =>
      localRequest("calculate-size", () => local(), "POST", { path, sudo }),
    localCreateDirectory: (parentPath, name, sudo) =>
      change("create", "directories", { parentPath, name, sudo }),
    localRename: (path, newName, sudo) => change("edit", "rename", { path, newName, sudo }),
    localCopy: (input) => change("copy", "copy", input),
    localMove: (input) => change("move", "move", input),
    localStartDelete: (paths, permanent, sudo) =>
      change("delete", "delete", { paths, permanent, sudo }),
    localDeleteStatus: (id) =>
      read("delete-jobs/" + encodeURIComponent(id), undefined, () => local("delete")),
    localTrashList: (page, pageSize) => read("trash", { page, pageSize }, () => local("delete")),
    localTrashPolicy: () => read("trash/policy"),
    updateLocalTrashPolicy: (input) => change("delete", "trash/policy", input, "PUT"),
    localStartPurge: (selection) => change("delete", "trash/purge", selection),
    localStartRestore: (selection) => change("delete", "trash/restore", selection),
    localSetPermissions: (input) => change("edit", "permissions", input),
    localReadContent: (path, sudo) => read("content", { path, sudo }),
    localWriteContent: (input) => change("edit", "content", input, "PUT"),
    async localCreateMediaTicket(path, sudo) {
      return parseLocalFileMediaTicket(
        await localRequest("media-tickets", () => local(), "POST", { path, sudo }),
        options.origin?.(),
      );
    },
    localIndexStatus: (sudo) => read("index/status", { sudo }),
    localUpdateIndexIgnoreRules: (input) => change("index", "index/ignore-rules", input, "PUT"),
    localScanIndex: (rootPath, watchEnabled, sudo) =>
      change("edit", "index/scan", { rootPath, watchEnabled, sudo }),
    localRemoveIndexRoot: (rootPath, sudo) =>
      change("edit", requestUrl("index/roots", { rootPath, sudo }), undefined, "DELETE"),
    localArchiveEntries: (path) => read("archives/entries", { path }),
    localCompress: (input) => change("create", "archives/compress", input),
    localExtract: (input) => change("create", "archives/extract", input),
    localArchiveJob: (id) => read(archivePath(id)),
    localCancelArchiveJob: (id) => change("create", archivePath(id) + "/cancel"),
    localCreateUploadSession: (input) =>
      localRequest("uploads", () => local("create"), "POST", input),
    localGetUploadSession: (id) => read(uploadPath(id)),
    localUploadPart: (id, partNumber, chunk) =>
      localRequest(uploadPath(id) + "/parts/" + partNumber, () => local("create"), "PUT", chunk),
    localCompleteUploadSession: (id) => change("create", uploadPath(id) + "/complete"),
    localAbortUploadSession: (id) => localRequest(uploadPath(id), () => local("create"), "DELETE"),
    async localDownload(paths) {
      local();
      const ticket = () => this.localCreateDownloadTicket(paths);
      if (options.tasks) {
        await startLocalDownload({
          paths,
          tasks: options.tasks,
          signal: options.signal,
          registerCancellation: options.registerTaskCancellation,
          checkAccess: () => local(),
          ticket,
        });
      } else {
        const t = await ticket();
        const a = document.createElement("a");
        a.href = t.downloadUrl;
        a.download = t.fileName;
        a.click();
      }
    },
    localCreateDownloadTicket: downloadTicket,
  };
}
