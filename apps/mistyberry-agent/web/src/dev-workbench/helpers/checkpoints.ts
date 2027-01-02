import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import type {
  DesktopDevCheckpoint,
  DesktopDevCheckpointPart,
  DesktopDevCheckpointPreview,
  DesktopDevGitFileStatus,
  DesktopDevRestoreScope,
} from "@mistyberry/desktop-sdk";

export function checkpointGroups(items: DesktopDevCheckpoint[]) {
  const groups = new Map<string, DesktopDevCheckpoint[]>();
  for (const item of items) {
    const group = groups.get(item.groupId);
    if (group) group.push(item);
    else groups.set(item.groupId, [item]);
  }
  return [...groups.entries()].map(([id, files]) => ({
    id,
    files,
    label: files[0]!.label,
    at: formatDesktopDateTime(files[0]!.createdAt, { includeZoneLabel: false }),
    head: files[0]!.head,
  }));
}
export function checkpointPaths(input: string) {
  const paths = input.split(/\r?\n/u).filter((p) => p.length > 0);
  if (paths.length === 0 || paths.length > 32 || new Set(paths).size !== paths.length)
    throw Error("每次选择 1 到 32 个不同的文件");
  for (const path of paths) {
    if (
      path.trim() !== path ||
      path.length > 1024 ||
      path.startsWith("-") ||
      /[:\\\p{Cc}\p{Cf}]/u.test(path) ||
      path
        .split("/")
        .some((part) => !part || part === "." || part === ".." || part.toLowerCase() === ".git")
    )
      throw Error("请逐行填写规范的工作区相对路径");
  }
  return paths;
}
export function changedPaths(files: DesktopDevGitFileStatus[]) {
  const paths = new Set<string>();
  for (const file of files) {
    for (const path of [file.path, file.originalPath]) {
      if (!path) continue;
      if (/[\r\n]/u.test(path)) throw Error("变更列表含换行路径，请手动填写其他文件");
      paths.add(path);
    }
  }
  return checkpointPaths([...paths].join("\n")).join("\n");
}
export function versionLabel(item: DesktopDevCheckpointPart, index: boolean) {
  if (!item.mode) return "不存在";
  const mode = index ? String(item.mode) : item.mode.toString(8);
  return mode + " · " + item.size + " B · " + (item.digest?.slice(0, 12) ?? "");
}
export function reviewLayers(view: DesktopDevCheckpointPreview, scope: DesktopDevRestoreScope) {
  const pairs = [
    { kind: "disk", label: "磁盘", current: view.currentDisk, saved: view.savedDisk },
    { kind: "index", label: "暂存区", current: view.currentIndex, saved: view.savedIndex },
  ] as const;
  return pairs
    .filter((item) => scope === "both" || scope === item.kind)
    .map((item) => {
      const { saved, current } = item;
      const changed = saved.mode !== current.mode || saved.digest !== current.digest;
      const action = !changed
        ? "保持原样"
        : !saved.mode
          ? "删除"
          : !current.mode
            ? "创建"
            : current.digest === saved.digest
              ? "改变权限"
              : "替换";
      return {
        ...item,
        changed,
        action,
        canCompare:
          changed &&
          (saved.text !== null || !saved.mode) &&
          (current.text !== null || !current.mode),
      };
    });
}
