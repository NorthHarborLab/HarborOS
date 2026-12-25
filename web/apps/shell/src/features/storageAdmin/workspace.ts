import { createSnowflakeId } from "@desktop/core";
import { request, requestBlob } from "../auth/api";
import { requestUrl } from "../auth/requestUrl";

export const files = "/api/system/files";
export const maxFileBytes = 4 * 1024 * 1024;
export interface FileEntry {
  name: string;
  relativePath: string;
  isDirectory: boolean;
  sizeBytes: number;
  modifiedAtMs: number;
  extension: string;
}
export interface FileList {
  currentPath: string;
  rootPath: string;
  items: FileEntry[];
}
export interface FileText {
  relativePath: string;
  content: string;
  sizeBytes: number;
  modifiedAtMs: number;
}
export interface Bucket {
  id: string;
  name: string;
  provider: "local" | "s3" | "minio" | "r2" | "oss";
  endpoint: string;
  bucketName: string;
  region: string;
  accessKeyId: string;
  secretKeyRef?: string | null;
  prefix: string;
  enabled: boolean;
  updatedAtMs: number;
}

// The SDK accepts decimal entry IDs. Bind them to paths only for the lifetime of one app window.
const windows = new WeakMap<AbortSignal, Map<string, string>>();
export function bucketEntries(signal: AbortSignal) {
  const paths = windows.get(signal) ?? new Map<string, string>();
  windows.set(signal, paths);
  const ids = new Map<string, string>();
  function identify(value: string) {
    const id = ids.get(value) ?? createSnowflakeId();
    ids.set(value, id);
    paths.set(id, value);
    return id;
  }
  function resolve(root: string, id?: string | null) {
    if (!id) return root;
    const value = paths.get(id);
    if (!value?.startsWith(root + "/")) throw new Error("path_forbidden");
    return value;
  }
  return { identify, resolve };
}
export function bucketConfigs(items: Bucket[]) {
  const configs = new Map<string, Bucket>();
  for (const b of items) {
    if (!b.enabled) continue;
    const key =
      /^[a-z0-9][a-z0-9-]{1,79}$/.test(b.bucketName) && !configs.has(b.bucketName)
        ? b.bucketName
        : b.id;
    configs.set(key, b);
  }
  return configs;
}
export function bucketRoot(b: Bucket, appId?: string) {
  return relative(
    "buckets",
    leaf(b.provider === "local" ? b.bucketName : b.id),
    appId === undefined ? "" : "apps/" + leaf(appId),
  );
}

export function relative(...parts: (string | undefined | null)[]) {
  const segments = parts.flatMap((p) => p?.split("/") ?? []).filter(Boolean);
  if (segments.some((s) => s === "." || s === ".." || /[\\:\0]/.test(s) || s !== s.trim()))
    throw new Error("path_forbidden");
  return segments.join("/");
}
export function leaf(name: string) {
  if (!name || name.includes("/") || relative(name) !== name) throw new Error("invalid_file_name");
  return name;
}
export const parent = (path: string) => relative(path).split("/").slice(0, -1).join("/");
export const baseName = (path: string) => relative(path).split("/").at(-1) ?? "";
export const absolute = (path: string) => "/" + relative(path);
export function base64(bytes: Uint8Array) {
  if (bytes.length > maxFileBytes) throw new Error("file_too_large");
  let raw = "";
  for (let i = 0; i < bytes.length; i += 8192)
    raw += String.fromCharCode(...bytes.subarray(i, i + 8192));
  return btoa(raw);
}

// Native downloads require the shell session. Only expose a short-lived blob URL to clients.
export async function downloadBlob(path: string, signal: AbortSignal, check: () => void) {
  check();
  const blob = await requestBlob(path, { method: "GET", signal }, "application/octet-stream");
  check();
  return blob;
}
export function blobTicket(blob: Blob, signal: AbortSignal) {
  const url = URL.createObjectURL(blob);
  function release() {
    clearTimeout(timer);
    signal.removeEventListener("abort", release);
    URL.revokeObjectURL(url);
  }
  const timer = setTimeout(release, 60000);
  signal.addEventListener("abort", release, { once: true });
  return {
    ticket: url.slice(url.lastIndexOf("/") + 1),
    downloadUrl: url,
    expiresAt: new Date(Date.now() + 60000).toISOString(),
  };
}
export function workspace(signal: AbortSignal, check: () => void, bucket?: Bucket) {
  const local = bucket?.provider === "local" ? bucket : undefined;
  const endpoint = local ? files + "/buckets/" + encodeURIComponent(local.id) : files;
  function scopedPath(path: string) {
    const value = relative(path);
    if (!local) return value;
    const root = bucketRoot(local);
    if (value === root) return "";
    if (!value.startsWith(root + "/")) throw new Error("path_forbidden");
    return value.slice(root.length + 1);
  }
  async function send<T>(path: string, method = "GET", body?: object) {
    check();
    const value = await request<T>(
      path,
      { method, signal, ...(body ? { body: JSON.stringify(body) } : {}) },
      (text) => JSON.parse(text),
    );
    check();
    return value;
  }
  const url = (action: string, path: string) =>
    requestUrl(endpoint + action, { path: scopedPath(path) });
  const list = (path = "") => send<FileList>(url("/list", path));
  async function existing(path: string) {
    try {
      return (await list(path)).items;
    } catch (e) {
      if (e instanceof Error && "status" in e && e.status === 404) return [];
      throw e;
    }
  }
  async function requireVacant(path: string) {
    if ((await existing(parent(path))).some((e) => e.name === baseName(path)))
      throw new Error("duplicate_key");
  }
  const download = (path: string) => downloadBlob(url("/download", path), signal, check);
  return {
    send,
    list,
    existing,
    requireVacant,
    download,
    read: (path: string) => send<FileText>(url("/text", path)),
    write: (path: string, content: string) =>
      send<FileEntry>(files + "/text", "PUT", { relativePath: relative(path), content }),
    mkdir: (path: string) =>
      send<FileEntry>(files + "/mkdir", "POST", { relativePath: relative(path) }),
    rename: (path: string, name: string) =>
      send<FileEntry>(files + "/rename", "POST", {
        sourcePath: relative(path),
        targetName: leaf(name),
      }),
    remove: (path: string) => send<void>(requestUrl(files, { path: relative(path) }), "DELETE"),
    upload: (path: string, bytes: Uint8Array) =>
      send<FileEntry>(endpoint + "/upload", "POST", {
        directoryPath: scopedPath(parent(path)),
        fileName: leaf(baseName(path)),
        contentBase64: base64(bytes),
      }),
    async copy(source: string, target: string, overwrite = false) {
      if (relative(source) === relative(target)) throw new Error("duplicate_key");
      if (!overwrite) await requireVacant(target);
      const blob = await download(source);
      if (blob.size > maxFileBytes) throw new Error("file_too_large");
      return this.upload(target, new Uint8Array(await blob.arrayBuffer()));
    },
  };
}
