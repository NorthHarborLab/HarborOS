import type { DesktopLocalFileEntry, DesktopStorageAdmin } from "@mistyberry/desktop-sdk";
import { reactive } from "vue";
import { splitPosixParentAndBase } from "./intents";

export type TransferSource = Pick<
  DesktopLocalFileEntry,
  "path" | "name" | "entryKind" | "sizeBytes"
>;

export interface TransferTarget extends TransferSource {
  parentPath: string;
  extension: string;
  progress: number | null;
  operation: string;
  measurement?: string;
}

export type FileRow = DesktopLocalFileEntry | TransferTarget;

export function transferTarget(
  path: string,
  entryKind: TransferSource["entryKind"],
  operation: string,
  sizeBytes = 0,
): TransferTarget {
  const { baseName: name, parentPath } = splitPosixParentAndBase(path);
  const dot = name.lastIndexOf(".");
  return reactive({
    path,
    parentPath: parentPath ?? "/",
    name,
    entryKind,
    sizeBytes,
    operation,
    extension: dot > 0 && entryKind === "file" ? name.slice(dot) : "",
    progress: null,
  });
}

export function destinationPath(directory: string, name: string): string {
  return directory.replace(/\/+$/, "") + "/" + name;
}

// Match HostLocalFileExecutor.ResolveTransferTarget while the final targetPaths are pending.
export function planTargets(
  sources: TransferSource[],
  directory: string,
  operation: string,
  occupied?: Set<string>,
): TransferTarget[] {
  return sources.map((source) => {
    let name = source.name;
    const dot = source.entryKind === "directory" ? -1 : name.lastIndexOf(".");
    const stem = dot < 0 ? name : name.slice(0, dot);
    const ext = dot < 0 ? "" : name.slice(dot);
    for (let i = 1; occupied?.has(name) && i <= 500; i++) {
      name = stem + (i === 1 ? " (副本)" : ` (副本 ${i})`) + ext;
    }
    occupied?.add(name);
    return transferTarget(
      destinationPath(directory, name),
      source.entryKind,
      operation,
      source.sizeBytes,
    );
  });
}

export function mergeTargets(rows: DesktopLocalFileEntry[], targets: TransferTarget[]): FileRow[] {
  const unique = new Map(targets.map((target) => [target.path, target]));
  return [...unique.values(), ...rows.filter((row) => !unique.has(row.path))];
}

// Copy/move is a single ordered host operation. Sample only the current target, never scan a tree.
export function observeTransfer(
  api: Pick<DesktopStorageAdmin, "localProperties">,
  sources: TransferSource[],
  targets: TransferTarget[],
  sudo: boolean,
  update: (progress: number | null, detail: string) => void,
): () => void {
  let stopped = false;
  let index = 0;
  let childCount: number | undefined;
  let timer: ReturnType<typeof setTimeout>;
  async function sample() {
    const target = targets[index];
    const source = sources[index];
    if (stopped || !target || !source) return;
    try {
      const directory = target.entryKind === "directory";
      if (directory && childCount === undefined) {
        childCount = (await api.localProperties(source.path, sudo)).directChildCount;
        if (stopped) return;
      }
      const current = await api.localProperties(target.path, sudo);
      if (stopped) return;
      const total = directory ? (childCount ?? 0) : source.sizeBytes;
      const done = directory ? current.directChildCount : current.entry.sizeBytes;
      const fraction = total > 0 ? Math.min(1, done / total) : null;
      target.progress = fraction === null ? null : Math.min(99, Math.floor(fraction * 100));
      if (directory && total) target.measurement = `直属项 ${done}/${total}`;
      update(
        fraction === null && !index
          ? null
          : Math.min(99, Math.floor((100 * (index + (fraction ?? 0))) / targets.length)),
        target.measurement ? `${target.measurement} · ${target.path}` : target.path,
      );
      if (index + 1 < targets.length && (fraction === 1 || total === 0)) {
        index++;
        childCount = undefined;
      }
    } catch {
      // A not-yet-created target or missing read permission must not interrupt the write.
    }
    if (!stopped) timer = setTimeout(sample, 850);
  }
  timer = setTimeout(sample, 500);
  return () => {
    stopped = true;
    clearTimeout(timer);
  };
}
