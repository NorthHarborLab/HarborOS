import type { DesktopDevGitFileStatus } from "@mistyberry/desktop-sdk";
import type { FlattenedTreeRow } from "../definitions/types";

export interface ExplorerRow extends FlattenedTreeRow {
  missing?: boolean;
}

function statusPriority(badge: string): number {
  const upper = badge.trim().toUpperCase();
  if (["UU", "AA", "DD", "AU", "UA", "DU", "UD"].includes(upper)) return 5;
  if (upper === "M") return 4;
  if (upper === "R") return 3;
  if (upper === "D") return 2;
  if (upper === "A" || upper === "U" || upper === "?" || upper === "??") return 1;
  return 0;
}

export function gitFileBadge(file: DesktopDevGitFileStatus): string | null {
  if (file.conflicted) return "UU";
  if (file.untracked) return "??";
  const idx = (file.indexStatus ?? "").trim().toUpperCase();
  const wt = (file.worktreeStatus ?? "").trim().toUpperCase();
  if (idx === "D" || wt === "D") return "D";
  if (idx === "A") return "A";
  if (idx === "R") return "R";
  if (idx === "M" || wt === "M" || file.staged || file.unstaged) return "M";
  return null;
}

export function buildGitStatusMap(files: readonly DesktopDevGitFileStatus[]): Map<string, string> {
  const map = new Map<string, string>();
  const merge = (path: string, badge: string) => {
    const existing = map.get(path);
    if (!existing || statusPriority(badge) > statusPriority(existing)) {
      map.set(path, badge);
    }
  };
  for (const file of files) {
    const badge = gitFileBadge(file);
    if (!badge) continue;
    const normalized = file.path.replaceAll("\\", "/").replace(/^\/+|\/+$/g, "");
    if (!normalized) continue;
    merge(normalized, badge);
    let slash = normalized.lastIndexOf("/");
    while (slash > 0) {
      const ancestor = normalized.slice(0, slash);
      merge(ancestor, badge);
      slash = ancestor.lastIndexOf("/");
    }
  }
  return map;
}

// 目录接口只返回磁盘上的条目。已删除路径只用于展示，不进入可编辑文件索引。
export function explorerRows(
  rows: readonly FlattenedTreeRow[],
  files: readonly DesktopDevGitFileStatus[],
): readonly ExplorerRow[] {
  if (!files.length) return rows;
  const statusMap = buildGitStatusMap(files);
  const visible = new Map(rows.map((row, index) => [row.entry.relativePath, index]));
  const deleted = new Map<number, ExplorerRow[]>();
  const conflicts = new Set<string>();
  for (const file of files) {
    if (file.conflicted) {
      conflicts.add(file.path);
      continue;
    }
    if (file.indexStatus !== "D" && file.worktreeStatus !== "D") continue;
    const path = file.path.replaceAll("\\", "/");
    if (visible.has(path)) continue;
    let parent = path;
    let index = -1;
    while (parent.includes("/")) {
      parent = parent.slice(0, parent.lastIndexOf("/"));
      const found = visible.get(parent);
      if (found !== undefined) {
        index = found;
        break;
      }
    }
    const folder = rows[index];
    if (folder && (!folder.expanded || folder.loading)) continue;
    const group = deleted.get(index) ?? [];
    group.push({
      missing: true,
      expanded: false,
      loading: false,
      depth: folder ? folder.depth + 1 : 0,
      entry: {
        relativePath: path,
        name: folder ? path.slice(parent.length + 1) : path,
        gitStatus: "D",
        kind: "file",
        sizeBytes: 0,
        updatedAt: "",
        isIgnored: false,
        hasChildren: false,
      },
    });
    deleted.set(index, group);
  }
  if (!deleted.size && !conflicts.size && !statusMap.size) return rows;
  const result: ExplorerRow[] = [];
  // 删除项排在同级现有文件之后。整个子目录移除时，以相对路径显示。
  const stack: number[] = [-1];
  function finish(depth: number) {
    while (stack.length > depth + 1) {
      const pending = deleted.get(stack.pop()!);
      if (pending) result.push(...pending);
    }
  }
  rows.forEach((row, index) => {
    finish(row.depth);
    const normalized = row.entry.relativePath.replaceAll("\\", "/").replace(/^\/+|\/+$/g, "");
    const resolvedStatus = conflicts.has(row.entry.relativePath)
      ? "UU"
      : row.entry.isIgnored
        ? row.entry.gitStatus
        : (statusMap.get(normalized) ?? row.entry.gitStatus);
    result.push(
      resolvedStatus !== row.entry.gitStatus
        ? { ...row, entry: { ...row.entry, gitStatus: resolvedStatus } }
        : row,
    );
    if (row.expanded) stack.push(index);
  });
  finish(-1);
  return result;
}
