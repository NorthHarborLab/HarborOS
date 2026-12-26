import type { DesktopDevGitFileStatus } from "@harbor/desktop-sdk";
import type { FlattenedTreeRow } from "../definitions/types";

export interface ExplorerRow extends FlattenedTreeRow {
  missing?: boolean;
}

// 目录接口只返回磁盘上的条目。已删除路径只用于展示，不进入可编辑文件索引。
export function explorerRows(
  rows: readonly FlattenedTreeRow[],
  files: readonly DesktopDevGitFileStatus[],
): readonly ExplorerRow[] {
  if (!files.length) return rows;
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
  if (!deleted.size && !conflicts.size) return rows;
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
    result.push(
      conflicts.has(row.entry.relativePath)
        ? { ...row, entry: { ...row.entry, gitStatus: "UU" } }
        : row,
    );
    if (row.expanded) stack.push(index);
  });
  finish(-1);
  return result;
}
