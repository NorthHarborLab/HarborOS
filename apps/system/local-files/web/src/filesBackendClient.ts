import {
  createDesktopClient,
  type DesktopBucketEntry,
  type DesktopLocalDownloadTicket,
  type DesktopLocalFileMediaTicket,
  type DesktopLocalUploadSession,
  type DesktopOpenParams,
} from "@mistyberry/desktop-sdk";

type Client = ReturnType<typeof createDesktopClient>;
type Query = Record<string, string | number | boolean | null | undefined>;

function base64(chunk: Uint8Array): string {
  const parts: string[] = [];
  for (let i = 0; i < chunk.length; i += 0x4000) {
    parts.push(String.fromCharCode(...chunk.subarray(i, i + 0x4000)));
  }
  return btoa(parts.join(""));
}

function download(url: string, name: string) {
  const link = document.createElement("a");
  link.href = url;
  link.download = name;
  link.click();
}

function reveal(params?: DesktopOpenParams) {
  if (params?.intent !== "reveal-path") return params;
  const payload: unknown = params.payload;
  const path =
    typeof payload === "string"
      ? payload
      : payload && typeof payload === "object" && "path" in payload
        ? payload.path
        : params.path;
  return typeof path === "string" ? { ...params, path } : params;
}

export function createFilesHostClient(): Client {
  const base = createDesktopClient();
  async function request<T>(
    method: "GET" | "POST" | "PUT" | "DELETE",
    path: string,
    body?: unknown,
    query?: Query,
  ): Promise<T> {
    const res = await base.appBackend.request({ method, path, body, query });
    const text = res.bodyText.trim();
    let result;
    try {
      result = text ? JSON.parse(text) : undefined;
    } catch (error) {
      if (res.status >= 200 && res.status < 300) throw error;
    }
    if (res.status < 200 || res.status >= 300) {
      throw Object.assign(new Error(result?.message ?? "HTTP " + res.status), {
        status: res.status,
        code: result?.code ?? "http_" + res.status,
      });
    }
    return result as T;
  }
  const read = <T>(path: string, query?: Query) => request<T>("GET", path, undefined, query);
  const post = <T>(path: string, body?: unknown) => request<T>("POST", path, body);
  function location(params?: DesktopOpenParams) {
    const payload: unknown = params?.payload;
    if (
      params?.intent !== "reveal-path" ||
      !payload ||
      typeof payload !== "object" ||
      !("reference" in payload)
    )
      return reveal(params);
    const reference = payload.reference;
    if (typeof reference !== "string" || !/^[a-f0-9]{32}$/.test(reference)) return;
    return post<{ path: string }>("/discovery/reveal", { reference })
      .then(({ path }) => ({ intent: "reveal-path", path }) as DesktopOpenParams)
      .catch(() => undefined);
  }
  const uploadPath = (id: string) => "/uploads/" + encodeURIComponent(id);
  const part = (id: string, partNumber: number, chunk: Uint8Array) =>
    request<Awaited<ReturnType<Client["storageAdmin"]["localUploadPart"]>>>(
      "PUT",
      uploadPath(id) + "/parts/" + partNumber,
      { dataBase64: base64(chunk) },
    );
  const stream = async (kind: "media" | "download", ticket: string) =>
    (
      await base.appBackend.createStreamTicket({
        path: "/" + kind + "/" + encodeURIComponent(ticket),
      })
    ).directUrl;

  const storageAdmin: Client["storageAdmin"] = {
    ...base.storageAdmin,
    localPlaces: (sudo) => read("/places", { sudo }),
    localEntries: (q) => read("/entries", { ...q }),
    localTree: (path, showHidden, sudo) => read("/tree", { path, showHidden, sudo }),
    localProperties: (path, sudo) => read("/properties", { path, sudo }),
    localSearch: (q) => read("/search", { ...q }),
    localCalculateSize: (path, sudo) => post("/calculate-size", { path, sudo }),
    localCreateDirectory: (parentPath, name, sudo) =>
      post("/directories", { parentPath, name, sudo }),
    localRename: (path, newName, sudo) => post("/rename", { path, newName, sudo }),
    localCopy: (input) => post("/copy", input),
    localMove: (input) => post("/move", input),
    localSetPermissions: (input) => post("/permissions", input),
    localStartDelete: (paths, permanent, sudo) => post("/delete", { paths, permanent, sudo }),
    localDeleteStatus: (id) => read("/delete-jobs/" + encodeURIComponent(id)),
    localTrashList: (page, pageSize) => read("/trash", { page, pageSize }),
    localTrashPolicy: () => read("/trash/policy"),
    updateLocalTrashPolicy: (input) => request("PUT", "/trash/policy", input),
    localStartPurge: (input) => post("/trash/purge", input),
    localStartRestore: (input) => post("/trash/restore", input),
    localReadContent: (path, sudo) => read("/content", { path, sudo }),
    localWriteContent: (input) => request("PUT", "/content", input),
    localIndexStatus: (sudo) => read("/index/status", { sudo }),
    localScanIndex: (rootPath, watchEnabled, sudo) =>
      post("/index/scan", { rootPath, watchEnabled, sudo }),
    localUpdateIndexIgnoreRules: (input) => request("PUT", "/index/ignore-rules", input),
    localRemoveIndexRoot: (rootPath, sudo) =>
      request("DELETE", "/index/roots", undefined, { rootPath, sudo }),
    localArchiveEntries: (path) => read("/archives/entries", { path }),
    localCompress: (input) => post("/archives/compress", input),
    localExtract: (input) => post("/archives/extract", input),
    localArchiveJob: (id) => read("/archives/jobs/" + encodeURIComponent(id)),
    localCancelArchiveJob: (id) => post("/archives/jobs/" + encodeURIComponent(id) + "/cancel"),
    localCreateUploadSession: (input) => post("/uploads", input),
    localGetUploadSession: (id) => read(uploadPath(id)),
    localUploadPart: part,
    localCompleteUploadSession: (id) => post(uploadPath(id) + "/complete"),
    localAbortUploadSession: (id) => request("DELETE", uploadPath(id)),
    async localCreateDownloadTicket(paths) {
      const t = await post<DesktopLocalDownloadTicket>("/download-tickets", { paths });
      return { ...t, downloadUrl: await stream("download", t.ticket) };
    },
    async localCreateMediaTicket(path, sudo) {
      const t = await post<DesktopLocalFileMediaTicket & { ticket: string }>("/media-tickets", {
        path,
        sudo,
      });
      return { ...t, url: await stream("media", t.ticket) };
    },
    async localDownload(paths) {
      const t = await storageAdmin.localCreateDownloadTicket(paths);
      download(t.downloadUrl, t.fileName);
    },
    transferLocalToBucket: (input) => post("/buckets/from-local", input),
    transferBucketToLocal: (input) => post("/buckets/to-local", input),
    transferJobStatus: (id) => read("/buckets/jobs/" + encodeURIComponent(id)),
    cancelTransferJob: (id) => post("/buckets/jobs/" + encodeURIComponent(id) + "/cancel"),
  };

  const buckets: Client["buckets"] = {
    list: () => read("/buckets"),
    listEntries: (q) => read("/buckets/entries", { ...q }),
    tree: (bucketKey, parentId) => read("/buckets/tree", { bucketKey, parentId }),
    stat: (bucketKey, entryId) => read("/buckets/stat", { bucketKey, entryId }),
    createFolder: (bucketKey, parentId, name) =>
      post("/buckets/directories", { bucketKey, parentId, name }),
    readText: (bucketKey, entryId) => read("/buckets/text", { bucketKey, entryId }),
    writeText: (bucketKey, entryId, content, version) =>
      request("PUT", "/buckets/text", { bucketKey, entryId, content, version }),
    rename: (bucketKey, entryId, name, version) =>
      post("/buckets/rename", { bucketKey, entryId, name, version }),
    move: (bucketKey, entryIds, targetParentId) =>
      post("/buckets/move", { bucketKey, entryIds, targetParentId }),
    copy: (input) => post("/buckets/copy", input),
    remove: (bucketKey, entryIds, recursive) =>
      post("/buckets/delete", { bucketKey, entryIds, recursive }),
    async upload({ bucketKey, parentId, file, name, relativePath }) {
      const session = await post<DesktopLocalUploadSession>("/buckets/uploads", {
        bucketKey,
        parentId,
        relativePath: relativePath || name || (file instanceof File ? file.name : "untitled"),
        totalBytes: file.size,
      });
      const { sessionId, chunkSizeBytes } = session;
      try {
        for (let n = 1; n <= session.totalParts; n++) {
          const chunk = file.slice((n - 1) * chunkSizeBytes, n * chunkSizeBytes);
          await part(sessionId, n, new Uint8Array(await chunk.arrayBuffer()));
        }
        return await post<DesktopBucketEntry>(uploadPath(sessionId) + "/complete");
      } catch (error) {
        await storageAdmin.localAbortUploadSession(sessionId).catch(() => undefined);
        throw error;
      }
    },
    async createMediaTicket(bucketKey, entryId) {
      const t = await post<Awaited<ReturnType<Client["buckets"]["createMediaTicket"]>>>(
        "/buckets/media-tickets",
        { bucketKey, entryId },
      );
      return { ...t, url: await stream("media", t.ticket) };
    },
    async createDownloadTicket(bucketKey, entryIds) {
      const t = await post<Awaited<ReturnType<Client["buckets"]["createDownloadTicket"]>>>(
        "/buckets/download-tickets",
        { bucketKey, entryIds },
      );
      return { ...t, url: await stream("download", t.ticket) };
    },
    async download(key, ids) {
      const t = await buckets.createDownloadTicket(key, ids);
      download(t.url, t.fileName);
    },
    async readBlob(key, id) {
      const t = await buckets.createDownloadTicket(key, [id]);
      const res = await fetch(t.url);
      if (!res.ok) throw new Error("HTTP " + res.status);
      const blob = await res.blob();
      return { blob, contentType: blob.type, name: t.fileName };
    },
    async createShareLink(bucketKey, entryId, expiresInSeconds) {
      const t = await post<Awaited<ReturnType<Client["buckets"]["createShareLink"]>>>(
        "/buckets/share-links",
        { bucketKey, entryId, expiresInSeconds },
      );
      return { ...t, url: await stream("download", t.token) };
    },
  };
  return {
    ...base,
    storageAdmin,
    buckets,
    permissions: { ...base.permissions, can: () => Promise.resolve(true) },
    async ready() {
      const ctx = await base.ready();
      return { ...ctx, params: await location(ctx.params) };
    },
    onWindowOpened(listener) {
      function receive(params: DesktopOpenParams) {
        const target = location(params);
        if (target instanceof Promise) void target.then((next) => next && listener(next));
        else if (target) listener(target);
      }
      const opened = base.onWindowOpened(receive);
      const received = base.intents.onReceive(({ intent, payload }) => {
        if (intent === "reveal-path" || intent === "review-files")
          receive({ intent, payload } as DesktopOpenParams);
      });
      return () => {
        opened();
        received();
      };
    },
  };
}
