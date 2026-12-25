import { t } from "../locale";
import type {
  DesktopRedisKeyItem,
  RedisTreeFolderNode,
  RedisTreeLeafNode,
  RedisTreeNode,
} from "../definitions/types";

interface MutableFolder {
  name: string;
  prefix: string;
  folders: Map<string, MutableFolder>;
  leaves: RedisTreeLeafNode[];
  keyCount: number;
}

/**
 * Aggregates Redis keys into a hierarchical namespace tree split by `:` (or custom delimiter).
 * Preserves exact original keys in every leaf node so keys with consecutive/leading/trailing `:`
 * remain 100% addressable without loss.
 */
export function buildRedisKeyTree(
  items: readonly DesktopRedisKeyItem[],
  delimiter = ":",
): RedisTreeNode[] {
  const root: MutableFolder = {
    name: "",
    prefix: "",
    folders: new Map(),
    leaves: [],
    keyCount: 0,
  };

  for (const item of items) {
    const rawParts = delimiter ? item.key.split(delimiter) : [item.key];
    const hasValidHierarchy =
      rawParts.length > 1 && rawParts.every((segment) => segment.length > 0);

    if (!hasValidHierarchy) {
      root.leaves.push({
        kind: "key",
        id: `key:${item.key}`,
        label: item.key,
        item,
      });
      root.keyCount += 1;
      continue;
    }

    let current = root;
    current.keyCount += 1;
    for (let i = 0; i < rawParts.length - 1; i += 1) {
      const seg = rawParts[i]!;
      const nextPrefix = current.prefix ? `${current.prefix}${delimiter}${seg}` : seg;
      let folder = current.folders.get(seg);
      if (!folder) {
        folder = {
          name: seg,
          prefix: nextPrefix,
          folders: new Map(),
          leaves: [],
          keyCount: 0,
        };
        current.folders.set(seg, folder);
      }
      folder.keyCount += 1;
      current = folder;
    }

    const leafLabel = rawParts[rawParts.length - 1]!;
    current.leaves.push({
      kind: "key",
      id: `key:${item.key}`,
      label: leafLabel,
      item,
    });
  }

  function finalize(folder: MutableFolder): RedisTreeNode[] {
    const folderNodes: RedisTreeFolderNode[] = Array.from(folder.folders.values())
      .sort((a, b) => a.name.localeCompare(b.name))
      .map((child) => ({
        kind: "folder",
        id: `folder:${child.prefix}`,
        name: child.name,
        prefix: child.prefix,
        keyCount: child.keyCount,
        children: finalize(child),
      }));

    const leafNodes = [...folder.leaves].sort((a, b) => a.item.key.localeCompare(b.item.key));
    return [...folderNodes, ...leafNodes];
  }

  return finalize(root);
}

export function formatRedisTtl(ttlSeconds: number | null): string {
  if (ttlSeconds === null || ttlSeconds < 0) {
    return t("永不过期");
  }
  if (ttlSeconds < 60) {
    return `${ttlSeconds}s`;
  }
  if (ttlSeconds < 3600) {
    const mins = Math.floor(ttlSeconds / 60);
    const secs = ttlSeconds % 60;
    return secs > 0 ? `${mins}m ${secs}s` : `${mins}m`;
  }
  if (ttlSeconds < 86400) {
    const hours = Math.floor(ttlSeconds / 3600);
    const mins = Math.floor((ttlSeconds % 3600) / 60);
    return mins > 0 ? `${hours}h ${mins}m` : `${hours}h`;
  }
  const days = Math.floor(ttlSeconds / 86400);
  return `${days}d`;
}
