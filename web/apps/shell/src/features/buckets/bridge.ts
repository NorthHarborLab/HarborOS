import type {
  DesktopBuckets,
  DesktopBucketStorageMode,
  DesktopTasks,
  DesktopBucketEntry,
} from "@desktop/contracts";
import { canOpenApp, type AppManifest } from "@desktop/core";
import { canUseModulePermission } from "../desktop/moduleAccess";
import { pageItems, required, unavailable } from "../hostServices/native";
import {
  baseName,
  bucketEntries,
  bucketConfigs,
  bucketRoot,
  blobTicket,
  files,
  leaf,
  maxFileBytes,
  parent,
  relative,
  workspace,
  type FileEntry,
  type Bucket,
} from "../storageAdmin/workspace";
import { startLocalDownload } from "../storageAdmin/localDownload";

const access = {
  accessLevel: "read-write" as const,
  canRead: true,
  canWrite: true,
  canDelete: true,
  writeOnlyDropBox: false,
};
export function canUseBuckets(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
): boolean {
  const mode = running.bucketStorage;
  return Boolean(
    mode &&
    installed &&
    installed.bucketStorage === mode &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    canUseModulePermission(running, installed, permissions, "storage.file/read"),
  );
}

export function createBucketsBridge(options: {
  appId: string;
  mode: DesktopBucketStorageMode;
  active(): boolean;
  can(): boolean;
  origin?(): string;
  signal: AbortSignal;
  tasks?: DesktopTasks;
  registerTaskCancellation?(id: string, cancel: () => void): () => void;
}): DesktopBuckets {
  function requireAccess(): void {
    if (options.signal.aborted || !options.active() || !options.can())
      throw Object.assign(new Error("没有访问逻辑桶文件的权限，或模块权限已撤销"), {
        code: "FORBIDDEN",
        status: 403,
      });
  }

  // The local provider exposes a bucket-scoped list, read, upload and download API.
  const fs = workspace(options.signal, requireAccess);
  let configs = new Map<string, Bucket>();
  const { identify, resolve } = bucketEntries(options.signal);
  async function load() {
    configs = bucketConfigs((await fs.send<{ items: Bucket[] }>(files + "/buckets")).items);
  }
  async function config(key: string) {
    requireAccess();
    if (!configs.has(key)) await load();
    return required(configs.get(key));
  }
  const root = (b: Bucket) => bucketRoot(b, options.mode === "app-dir" ? options.appId : undefined);
  const path = (b: Bucket, id?: string | null) => resolve(root(b), id);
  function entry(key: string, b: Bucket, e: FileEntry): DesktopBucketEntry {
    const path = relative(e.relativePath),
      dir = parent(path);
    if (!path.startsWith(root(b) + "/")) throw new Error("path_forbidden");
    const updatedAt = new Date(e.modifiedAtMs).toISOString();
    return {
      id: identify(path),
      bucketId: b.id,
      bucketKey: key,
      parentId: dir === root(b) ? null : identify(dir),
      name: e.name,
      kind: e.isDirectory ? "folder" : "file",
      contentType: null,
      size: e.isDirectory ? null : String(e.sizeBytes),
      sha256: null,
      managedSource: null,
      createdByAccountId: null,
      status: "ready",
      createdAt: updatedAt,
      updatedAt,
      version: String(e.modifiedAtMs),
    };
  }
  async function listing(key: string, b: Bucket, dir: string) {
    const client = workspace(options.signal, requireAccess, b);
    const items = dir === root(b) ? await client.existing(dir) : (await client.list(dir)).items;
    return items.map((e) => entry(key, b, e));
  }
  async function stat(key: string, id: string, version?: string) {
    const b = await config(key);
    const item = required((await listing(key, b, parent(path(b, id)))).find((e) => e.id === id));
    if (version && version !== item.version)
      throw Object.assign(new Error("conflict"), { status: 409 });
    return item;
  }
  return {
    async list() {
      await load();
      return Array.from(configs, ([key, b]) => ({
        ...access,
        key,
        id: b.id,
        name: b.name,
        description: b.prefix || null,
        providerKind: b.provider,
        ...(b.provider === "local" ? { kind: "local" as const } : {}),
        maxFileBytes: String(maxFileBytes),
        defaultGrantSeconds: 60,
        maximumGrantSeconds: 60,
      }));
    },
    async listEntries(q) {
      const b = await config(q.bucketKey),
        dir = path(b, q.parentId);
      const items = (await listing(q.bucketKey, b, dir)).filter(
        (i) =>
          (!q.search || i.name.toLowerCase().includes(q.search.toLowerCase())) &&
          (!q.kind || i.kind === q.kind),
      );
      const field = q.sortBy;
      const direction = q.sortOrder === "desc" ? -1 : 1;
      const extOf = (name: string) => {
        const dot = name.lastIndexOf(".");
        return dot > 0 ? name.slice(dot + 1).toLowerCase() : "";
      };
      if (field) {
        items.sort((a, b) => {
          if (a.kind !== b.kind) return a.kind === "folder" ? -1 : 1;
          if (field === "size") {
            return (
              (Number(a.size ?? 0) - Number(b.size ?? 0)) * direction ||
              a.name.localeCompare(b.name, undefined, { numeric: true, sensitivity: "base" })
            );
          }
          if (field === "kind") {
            return (
              extOf(a.name).localeCompare(extOf(b.name), undefined, { sensitivity: "base" }) *
                direction ||
              a.name.localeCompare(b.name, undefined, { numeric: true, sensitivity: "base" })
            );
          }
          if (field === "updatedAt") {
            return (
              a.updatedAt.localeCompare(b.updatedAt) * direction ||
              a.name.localeCompare(b.name, undefined, { numeric: true, sensitivity: "base" })
            );
          }
          return (
            a.name.localeCompare(b.name, undefined, { numeric: true, sensitivity: "base" }) *
            direction
          );
        });
      }
      const breadcrumbs = [];
      for (let p = dir; p !== root(b); p = parent(p))
        breadcrumbs.unshift({ id: identify(p), name: baseName(p) });
      return {
        bucketKey: q.bucketKey,
        bucketName: b.name,
        access,
        breadcrumbs,
        ...pageItems(items, q.page, q.pageSize),
      };
    },
    async tree(key, parentId) {
      const b = await config(key);
      return (await listing(key, b, path(b, parentId)))
        .filter((i) => i.kind === "folder")
        .map((i) => ({ id: i.id, name: i.name, parentId: i.parentId, hasChildren: true }));
    },
    stat,
    async createFolder(key, parentId, name) {
      const b = await config(key);
      return entry(key, b, await fs.mkdir(relative(path(b, parentId), leaf(name))));
    },
    async upload(i) {
      const b = await config(i.bucketKey);
      if (i.file.size > maxFileBytes) throw new Error("file_too_large");
      const name = leaf(
        i.name || ("name" in i.file && typeof i.file.name === "string" ? i.file.name : "untitled"),
      );
      const target = relative(path(b, i.parentId), i.relativePath || name);
      const controller = new AbortController();
      const signal = AbortSignal.any([options.signal, controller.signal]);
      const task = await options.tasks?.create({ title: name.slice(0, 160), detail: i.bucketKey });
      const unregister = task
        ? options.registerTaskCancellation?.(task.id, () => controller.abort())
        : undefined;
      try {
        const data = new Uint8Array(await i.file.arrayBuffer());
        signal.throwIfAborted();
        const client = workspace(
          signal,
          () => {
            signal.throwIfAborted();
            requireAccess();
          },
          b,
        );
        await client.requireVacant(target);
        const result = entry(i.bucketKey, b, await client.upload(target, data));
        if (task) {
          await options.tasks?.update(task.id, { progress: 100 }).catch(() => undefined);
          await options.tasks?.complete(task.id).catch(() => undefined);
        }
        return result;
      } catch (error) {
        if (task)
          await options.tasks
            ?.fail(task.id, error instanceof Error ? error.message : "upload_failed")
            .catch(() => undefined);
        throw error;
      } finally {
        unregister?.();
      }
    },
    async readText(key, id) {
      const b = await config(key);
      const file = path(b, id),
        t = await workspace(options.signal, requireAccess, b).read(file);
      return {
        id,
        name: baseName(file),
        contentType: "text/plain",
        size: String(t.sizeBytes),
        content: t.content,
        version: String(t.modifiedAtMs),
        cacheHit: false,
      };
    },
    async writeText(key, id, content, version) {
      await stat(key, id, version);
      const b = await config(key);
      return entry(key, b, await fs.write(path(b, id), content));
    },
    async readBlob(key, id) {
      const b = await config(key);
      const file = path(b, id),
        blob = await workspace(options.signal, requireAccess, b).download(file);
      return { blob, contentType: blob.type || "application/octet-stream", name: baseName(file) };
    },
    async createMediaTicket(key, id) {
      const { blob, name, contentType } = await this.readBlob(key, id);
      const t = blobTicket(blob, options.signal);
      return {
        ticket: t.ticket,
        url: t.downloadUrl,
        contentType,
        size: String(blob.size),
        name,
        expiresAtUtc: t.expiresAt,
      };
    },
    async createDownloadTicket(key, entryIds) {
      if (entryIds.length !== 1) return unavailable();
      const { blob, name } = await this.readBlob(key, required(entryIds[0]));
      const t = blobTicket(blob, options.signal);
      return {
        ticket: t.ticket,
        url: t.downloadUrl,
        fileName: name,
        isArchive: false,
        totalBytes: String(blob.size),
        expiresAtUtc: t.expiresAt,
      };
    },
    async download(key, entryIds) {
      for (const id of entryIds) {
        const ticket = async () => {
          const t = await this.createDownloadTicket(key, [id]);
          return {
            ticket: t.ticket,
            downloadUrl: t.url,
            fileName: t.fileName,
            isArchiveStream: false,
            expiresAt: t.expiresAtUtc,
          };
        };
        if (options.tasks)
          await startLocalDownload({
            paths: [path(await config(key), id)],
            tasks: options.tasks,
            signal: options.signal,
            checkAccess: requireAccess,
            registerCancellation: options.registerTaskCancellation,
            ticket,
          });
        else {
          const t = await ticket();
          const a = document.createElement("a");
          a.href = t.downloadUrl;
          a.download = t.fileName;
          a.click();
        }
      }
    },
    async rename(key, id, name, version) {
      await stat(key, id, version);
      const b = await config(key);
      return entry(key, b, await fs.rename(path(b, id), name));
    },
    move: unavailable,
    async copy(i) {
      const item = await stat(i.bucketKey, i.entryId, i.version);
      if (item.kind === "folder") return unavailable();
      const key = i.targetBucketKey ?? i.bucketKey,
        b = await config(key);
      const target = relative(path(b, i.targetParentId), leaf(i.name || item.name));
      return entry(key, b, await fs.copy(path(await config(i.bucketKey), i.entryId), target));
    },
    async remove(key, entryIds, recursive) {
      const b = await config(key);
      for (const id of entryIds) {
        if (!recursive && (await stat(key, id)).kind === "folder") return unavailable();
        await fs.remove(path(b, id));
      }
      return { deletedCount: entryIds.length };
    },
    createShareLink: unavailable,
  };
}
