import type { DesktopDevEditor, DesktopDevEditorTreeEntry } from "@mistyberry/desktop-sdk";
import { parent, within } from "./projectConfig";

export interface ProjectBuffer {
  rootPath: string;
  relativePath: string;
  content: string;
  isBinary: boolean;
  isTooLarge: boolean;
}

export type ProjectReader = Pick<DesktopDevEditor, "tree" | "readFile">;
export const byteLimit = 256 * 1024 * 1024;
export const fileByteLimit = 16 * 1024 * 1024;
export const fileCountLimit = 10_000;
export const directoryLimit = 4_096;
export const entryScanLimit = 500_000;

export interface ProjectFileLimits {
  byteLimit?: number;
  fileByteLimit?: number;
  fileCountLimit?: number;
  directoryLimit?: number;
  entryScanLimit?: number;
}

const encoder = new TextEncoder();
export function projectFiles(
  api: ProjectReader,
  entry: ProjectBuffer,
  tabs: readonly ProjectBuffer[],
  alive: () => boolean,
  accepts: (path: string) => boolean,
  allowNodeModules = false,
  limits?: ProjectFileLimits,
) {
  const maxTotalBytes = limits?.byteLimit ?? byteLimit;
  const maxSingleFileBytes = limits?.fileByteLimit ?? fileByteLimit;
  const maxFiles = limits?.fileCountLimit ?? fileCountLimit;
  const maxDirectories = limits?.directoryLimit ?? directoryLimit;
  const maxEntries = limits?.entryScanLimit ?? entryScanLimit;
  const { rootPath, relativePath } = entry;
  const buffers = new Map(
    tabs.filter((t) => t.rootPath === rootPath).map((t) => [t.relativePath, t]),
  );
  buffers.set(relativePath, entry);
  const listings = new Map<string, Map<string, DesktopDevEditorTreeEntry>>();
  const texts = new Map<string, string>();

  const missed = new Set<string>();
  let bytes = 0,
    limited = false,
    entries = 0;
  function check() {
    if (!alive()) throw new Error("项目分析已取消");
  }
  async function list(
    dir: string,
  ): Promise<ReadonlyMap<string, DesktopDevEditorTreeEntry> | undefined> {
    check();
    if (dir && within("", dir) !== dir) return;
    let items = listings.get(dir);
    if (!items) {
      if (dir && (await find(dir))?.kind !== "directory") return;
      if (listings.size >= maxDirectories || entries >= maxEntries) {
        limited = true;
        return;
      }
      const tree = await api.tree({ rootPath, relativePath: dir, includeIgnored: false });
      check();
      if (tree.rootPath !== rootPath || tree.relativePath !== dir)
        throw new Error("项目目录响应与工作区不符");
      items = new Map();
      for (const item of tree.items) {
        if (++entries > maxEntries) {
          limited = true;
          break;
        }
        if (
          item.relativePath !== (dir ? dir + "/" : "") + item.name ||
          item.name.includes("/") ||
          within("", item.relativePath) !== item.relativePath ||
          (item.isIgnored &&
            !(allowNodeModules && item.relativePath.split("/").includes("node_modules")))
        )
          continue;
        items.set(item.relativePath, item);
      }
      listings.set(dir, items);
    }
    return items;
  }
  async function find(path: string): Promise<DesktopDevEditorTreeEntry | undefined> {
    return (await list(parent(path)))?.get(path);
  }
  async function read(path: string): Promise<string | undefined> {
    check();
    if (texts.has(path)) return texts.get(path);
    if (!path || within("", path) !== path || missed.has(path)) return;
    if (!accepts(path)) return;
    if (texts.size >= maxFiles || bytes >= maxTotalBytes) {
      limited = true;
      return;
    }
    const tab = buffers.get(path);
    const row = tab ? undefined : await find(path);
    if (!tab && row?.kind !== "file") return;
    const max = Math.min(maxSingleFileBytes, maxTotalBytes - bytes);
    if ((row?.sizeBytes ?? 0) > max) {
      limited = true;
      missed.add(path);
      return;
    }
    const file = tab ?? (await api.readFile(rootPath, path));
    check();
    if (file.rootPath !== rootPath || file.relativePath !== path)
      throw new Error("依赖文件响应与请求不符");
    const size = encoder.encode(file.content).length;
    if (file.isTooLarge || file.isBinary || size > max) {
      limited = true;
      missed.add(path);
      return;
    }
    bytes += size;
    texts.set(path, file.content);
    return file.content;
  }
  return {
    find,
    list,
    read,
    check,
    texts,
    get bytes() {
      return bytes;
    },
    get limited() {
      return limited;
    },
    get full() {
      return bytes >= maxTotalBytes;
    },
  };
}
