import type {
  DesktopStorageAdmin,
  DesktopStorageAdminKind,
  DesktopTasks,
  DesktopLocalFileEntry,
  DesktopLocalDeleteJob,
  DesktopLocalArchiveJob,
  DesktopLocalUploadSession,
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
import { startLocalDownload } from "./localDownload";
import {
  absolute,
  bucketEntries,
  bucketConfigs,
  bucketRoot,
  baseName,
  blobTicket,
  files,
  leaf,
  maxFileBytes,
  parent,
  relative,
  workspace,
  type Bucket,
  type FileEntry,
  type FileList,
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
    key: b.accessKeyId,
    name: b.name,
    kind:
      b.provider === "r2"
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
function mediaType(path: string) {
  const ext = path.split(".").at(-1)?.toLowerCase() ?? "";
  const types: Record<string, string> = {
    jpg: "image/jpeg",
    jpeg: "image/jpeg",
    png: "image/png",
    gif: "image/gif",
    webp: "image/webp",
    mp3: "audio/mpeg",
    wav: "audio/wav",
    mp4: "video/mp4",
    webm: "video/webm",
    txt: "text/plain",
    json: "application/json",
  };
  return types[ext] ?? "application/octet-stream";
}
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
  const fs = workspace(options.signal, () => local());
  const actionFs = (action: string) => workspace(options.signal, () => local(action));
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
  function change<T>(
    action: string,
    operation: (client: ReturnType<typeof workspace>) => Promise<T>,
  ) {
    return mutate(
      () => local(action),
      () => operation(actionFs(action)),
    );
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
    if (i.kind === "local" || i.kind === "tencent-cos") return unavailable();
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
            i.kind === "alibaba-oss"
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
  const entry = (e: FileEntry): DesktopLocalFileEntry => {
    const writable = options.can("storage.local-file/edit");
    return {
      path: absolute(e.relativePath),
      parentPath: absolute(parent(e.relativePath)),
      name: e.name,
      extension: e.extension,
      entryKind: e.isDirectory ? "directory" : "file",
      sizeBytes: e.sizeBytes,
      sizeIndexed: false,
      recursiveFileCount: 0,
      recursiveDirectoryCount: 0,
      unixMode: null,
      modeText: "",
      modeOctal: "",
      ownerName: "",
      groupName: "",
      isHidden: e.name.startsWith("."),
      isReadOnly: !writable,
      writable,
      symlinkTarget: null,
      contentType: mediaType(e.name),
      modifiedAt: new Date(e.modifiedAtMs).toISOString(),
    };
  };
  async function stat(path: string) {
    return required(
      (await fs.list(parent(path))).items.find((e) => e.relativePath === relative(path)),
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
      const root = bucketRoot(required(configs.get(bucketKey)));
      const sources = toBucket ? i.localPaths : i.entryIds.map((id) => resolve(root, id));
      const dir = toBucket ? resolve(root, i.targetParentId) : i.targetLocalDirectory;
      let totalBytes = 0;
      for (const source of sources) {
        const item = await client.copy(source, relative(dir, baseName(source)));
        totalBytes += item.sizeBytes;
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
  const archives = new Map<string, DesktopLocalArchiveJob>();
  const deletions = new Map<string, DesktopLocalDeleteJob>();
  const uploads = new Map<
    string,
    { session: DesktopLocalUploadSession; bytes: Uint8Array; overwrite: boolean }
  >();
  options.signal.addEventListener("abort", () => uploads.clear(), { once: true });
  function upload(id: string) {
    const u = required(uploads.get(id));
    if (Date.parse(u.session.expiresAt) <= Date.now()) {
      uploads.delete(id);
      throw new Error("upload_expired");
    }
    return u;
  }
  function archive(operation: "compress" | "extract", targetPath: string, items: FileEntry[]) {
    const size = items.reduce((sum, i) => sum + i.sizeBytes, 0),
      now = new Date().toISOString();
    const job: DesktopLocalArchiveJob = {
      id: createSnowflakeId(),
      operation,
      status: "completed",
      targetPath: absolute(targetPath),
      processedEntries: items.length,
      totalEntries: items.length,
      processedBytes: size,
      totalBytes: size,
      error: null,
      createdAt: now,
      updatedAt: now,
    };
    archives.set(job.id, job);
    return job;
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
    async localPlaces() {
      local();
      return {
        hostName: options.origin?.() ?? "HarborOS",
        operatingSystem: "Linux",
        homePath: "/",
        supportsUnixMode: false,
        blockedReadPaths: [],
        blockedWritePaths: [],
        places: [{ id: "workspace", name: "/", path: "/", icon: "Folder" }],
        mounts: [],
      };
    },
    async localEntries(q) {
      requireKind("local-files");
      const picker = () =>
        requireAccess(
          () =>
            options.can("storage.local-file/read") ||
            (!q.sudo && options.canListLocalEntries?.() === true),
        );
      const data = await workspace(options.signal, picker).list(q.path);
      const path = relative(data.currentPath);
      const items = data.items
        .map(entry)
        .filter(
          (e) =>
            (q.showHidden || !e.isHidden) &&
            (!q.search || e.name.toLowerCase().includes(q.search.toLowerCase())),
        );
      const key = q.sortBy === "kind" ? "entryKind" : q.sortBy === "size" ? "sizeBytes" : q.sortBy;
      if (key)
        items.sort(
          (a, b) =>
            (key === "sizeBytes"
              ? a.sizeBytes - b.sizeBytes
              : String(a[key]).localeCompare(String(b[key]))) * (q.sortOrder === "desc" ? -1 : 1),
        );
      const breadcrumbs = path
        .split("/")
        .filter(Boolean)
        .map((name, i, parts) => ({ name, path: "/" + parts.slice(0, i + 1).join("/") }));
      breadcrumbs.unshift({ name: "/", path: "/" });
      return {
        currentPath: absolute(path),
        parentPath: path ? absolute(parent(path)) : null,
        writable: options.can("storage.local-file/create"),
        blockedReason: null,
        indexed: false,
        breadcrumbs,
        ...pageItems(items, q.page, q.pageSize),
      };
    },
    async localTree(path, showHidden) {
      return (await fs.list(path)).items
        .filter((e) => e.isDirectory && (showHidden || !e.name.startsWith(".")))
        .map((e) => ({
          name: e.name,
          path: absolute(e.relativePath),
          hasChildren: true,
          isHidden: e.name.startsWith("."),
          isSymlink: false,
          writable: options.can("storage.local-file/create"),
        }));
    },
    async localProperties(path) {
      const item = entry(await stat(path));
      return {
        entry: item,
        accessedAt: item.modifiedAt,
        blockedWriteReason: null,
        supportsUnixMode: false,
        directChildCount: item.entryKind === "directory" ? (await fs.list(path)).items.length : 0,
      };
    },
    async localSearch(q) {
      const items = (await fs.list(q.rootPath)).items
        .map(entry)
        .filter(
          (e) =>
            (!q.query || e.name.toLowerCase().includes(q.query.toLowerCase())) &&
            (q.showHidden || !e.isHidden) &&
            (!q.entryKind || e.entryKind === q.entryKind) &&
            (!q.extension || q.extension === e.extension) &&
            e.sizeBytes >= (q.minBytes ?? 0) &&
            e.sizeBytes <= (q.maxBytes ?? Infinity),
        );
      return {
        query: q.query ?? "",
        rootPath: q.rootPath ?? "/",
        ...pageItems(items, q.page, q.pageSize),
      };
    },
    async localCalculateSize(path) {
      const pending = [await stat(path)];
      let fileCount = 0,
        directoryCount = 0,
        totalBytes = 0;
      while (pending.length) {
        const e = required(pending.pop());
        if (e.isDirectory) {
          directoryCount++;
          for (const child of (await fs.list(e.relativePath)).items) pending.push(child);
        } else {
          fileCount++;
          totalBytes += e.sizeBytes;
        }
      }
      return {
        path,
        totalBytes,
        fileCount,
        directoryCount,
        skippedCount: 0,
        calculatedAt: new Date().toISOString(),
      };
    },
    localCreateDirectory: (path, name) =>
      change("create", async (c) => entry(await c.mkdir(relative(path, leaf(name))))),
    localRename: (path, name) => change("edit", async (c) => entry(await c.rename(path, name))),
    localCopy: (i) =>
      change("copy", async (c) => {
        const targetPaths = [];
        for (const path of i.sourcePaths) {
          const e = await c.copy(
            path,
            relative(i.destinationDirectory, baseName(path)),
            i.conflictPolicy === "overwrite",
          );
          targetPaths.push(absolute(e.relativePath));
        }
        return { affectedCount: targetPaths.length, targetPaths };
      }),
    localMove: unavailable,
    async localStartDelete(paths, permanent) {
      local("delete");
      if (!permanent) return unavailable();
      return change("delete", async (c) => {
        const createdAt = new Date().toISOString();
        for (const path of paths) await c.remove(path);
        const job: DesktopLocalDeleteJob = {
          id: createSnowflakeId(),
          status: "succeeded",
          permanent,
          total: paths.length,
          deletedCount: paths.length,
          failedCount: 0,
          error: null,
          createdAt,
          completedAt: new Date().toISOString(),
        };
        deletions.set(job.id, job);
        return job;
      });
    },
    async localDeleteStatus(id) {
      local("delete");
      return required(deletions.get(id));
    },
    async localTrashList() {
      local("delete");
      return { items: [], total: 0 };
    },
    async localTrashPolicy() {
      local();
      return { ...disabled, enabled: false, retentionDays: 0 };
    },
    updateLocalTrashPolicy: unavailable,
    localStartPurge: unavailable,
    localStartRestore: unavailable,
    localSetPermissions: unavailable,
    async localReadContent(path) {
      const t = await fs.read(path),
        name = baseName(t.relativePath),
        extension = name.includes(".") ? name.slice(name.lastIndexOf(".")) : "",
        writable = options.can("storage.local-file/edit");
      return {
        path: absolute(t.relativePath),
        name,
        extension,
        language: extension.slice(1) || "plaintext",
        sizeBytes: t.sizeBytes,
        truncated: false,
        isBinary: false,
        editable: writable,
        writable,
        canSudoWrite: false,
        modeOctal: "",
        ownerName: "",
        groupName: "",
        modifiedAt: new Date(t.modifiedAtMs).toISOString(),
        sha256: null,
        content: t.content,
      };
    },
    localWriteContent: (i) =>
      change("edit", async (c) => {
        if (i.expectedSha256) return unavailable();
        const e = entry(await c.write(i.path, i.content));
        return {
          path: e.path,
          sizeBytes: e.sizeBytes,
          modifiedAt: e.modifiedAt,
          sha256: "",
          entry: e,
        };
      }),
    async localCreateMediaTicket(path) {
      const blob = await fs.download(path),
        contentType = mediaType(path);
      const { downloadUrl, expiresAt } = blobTicket(
        blob.slice(0, blob.size, contentType),
        options.signal,
      );
      return {
        url: downloadUrl,
        mediaKind: contentType.startsWith("audio")
          ? "audio"
          : contentType.startsWith("video")
            ? "video"
            : "image",
        contentType,
        sizeBytes: blob.size,
        name: baseName(path),
        expiresAt,
      };
    },
    async localIndexStatus() {
      local();
      return { databasePath: "", databaseBytes: 0, totalEntries: 0, scanningCount: 0, roots: [] };
    },
    localScanIndex: unavailable,
    localRemoveIndexRoot: unavailable,
    localArchiveEntries: unavailable,
    localCompress: (i) =>
      change("create", async (c) => {
        if (i.format !== "zip" || i.sourcePaths.length !== 1) return unavailable();
        const sourcePath = relative(i.sourcePaths[0]),
          targetPath = relative(i.targetPath);
        if (
          !sourcePath ||
          !targetPath ||
          sourcePath === targetPath ||
          targetPath.startsWith(sourcePath + "/")
        )
          throw new Error("invalid_archive_path");
        const archivePath = /\.zip$/i.test(targetPath) ? targetPath : targetPath + ".zip";
        if (sourcePath === archivePath) throw new Error("invalid_archive_path");
        if (!i.overwrite) await c.requireVacant(archivePath);
        const item = await c.send<FileEntry>(files + "/zip", "POST", { sourcePath, targetPath });
        return archive("compress", item.relativePath, [item]);
      }),
    localExtract: (i) =>
      change("create", async (c) => {
        if (i.conflictPolicy !== "overwrite" && (await c.existing(i.targetDirectory)).length)
          return unavailable();
        const d = await c.send<FileList>(files + "/unzip", "POST", {
          sourcePath: relative(i.archivePath),
          targetPath: relative(i.targetDirectory),
        });
        return archive("extract", d.currentPath, d.items);
      }),
    async localArchiveJob(id) {
      local();
      return required(archives.get(id));
    },
    localCancelArchiveJob: unavailable,

    async localCreateUploadSession(i) {
      local("create");
      const chunkSizeBytes = i.chunkSizeBytes ?? maxFileBytes;
      if (
        !Number.isSafeInteger(i.totalBytes) ||
        i.totalBytes < 0 ||
        i.totalBytes > maxFileBytes ||
        !Number.isSafeInteger(chunkSizeBytes) ||
        chunkSizeBytes < 1
      )
        throw new Error("invalid_upload_size");
      for (const [id, u] of uploads)
        if (Date.parse(u.session.expiresAt) <= Date.now()) uploads.delete(id);
      const session: DesktopLocalUploadSession = {
        sessionId: createSnowflakeId(),
        targetPath: absolute(relative(i.directoryPath, i.relativePath)),
        totalBytes: i.totalBytes,
        chunkSizeBytes,
        totalParts: Math.ceil(i.totalBytes / chunkSizeBytes),
        uploadedParts: [],
        expiresAt: new Date(Date.now() + 3600000).toISOString(),
      };
      uploads.set(session.sessionId, {
        session,
        bytes: new Uint8Array(i.totalBytes),
        overwrite: i.overwrite === true,
      });
      return { ...session };
    },
    async localGetUploadSession(id) {
      local();
      return { ...upload(id).session };
    },
    async localUploadPart(sessionId, partNumber, chunk) {
      local("create");
      const { session, bytes } = upload(sessionId);
      const offset = (partNumber - 1) * session.chunkSizeBytes;
      if (
        !Number.isInteger(partNumber) ||
        partNumber < 1 ||
        partNumber > session.totalParts ||
        chunk.length !== Math.min(session.chunkSizeBytes, bytes.length - offset)
      )
        throw new Error("invalid_part");
      bytes.set(chunk, offset);
      if (!session.uploadedParts.includes(partNumber))
        session.uploadedParts = [...session.uploadedParts, partNumber].sort((a, b) => a - b);
      return { sessionId, partNumber, uploadedParts: session.uploadedParts };
    },
    localCompleteUploadSession: (id) =>
      change("create", async (c) => {
        const { session, bytes, overwrite } = upload(id);
        if (session.uploadedParts.length !== session.totalParts) throw new Error("missing_parts");
        if (!overwrite) await c.requireVacant(session.targetPath);
        if (!uploads.has(id)) throw new DOMException("cancelled", "AbortError");
        const e = await c.upload(session.targetPath, bytes);
        uploads.delete(id);
        return { targetPath: absolute(e.relativePath), sizeBytes: e.sizeBytes };
      }),
    async localAbortUploadSession(id) {
      local("create");
      return { aborted: uploads.delete(id) };
    },
    async localDownload(paths) {
      local();
      for (const path of paths) {
        if (options.tasks)
          await startLocalDownload({
            paths: [path],
            tasks: options.tasks,
            signal: options.signal,
            registerCancellation: options.registerTaskCancellation,
            checkAccess: () => local(),
            ticket: () => this.localCreateDownloadTicket([path]),
          });
        else {
          const t = await this.localCreateDownloadTicket([path]);
          const a = document.createElement("a");
          a.href = t.downloadUrl;
          a.download = t.fileName;
          a.click();
        }
      }
    },
    async localCreateDownloadTicket(paths) {
      if (paths.length !== 1) return unavailable();
      const path = required(paths[0]);
      return {
        ...blobTicket(await fs.download(path), options.signal),
        fileName: baseName(path),
        isArchiveStream: false,
      };
    },
  };
}
