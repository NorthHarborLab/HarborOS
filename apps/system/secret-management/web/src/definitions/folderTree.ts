export interface FolderTreeNode {
  path: string;
  name: string;
  depth: number;
  branch: boolean;
  expanded: boolean;
  isLast: boolean;
  ancestorGuides: boolean[];
}

export function buildFolderTreeNodes(
  paths: readonly string[],
  folded: ReadonlySet<string>,
  query: string,
  rootFolded = false,
): FolderTreeNode[] {
  const term = query.trim().toLowerCase();
  if (rootFolded && !term) return [];

  const allPaths = new Set<string>();
  for (const raw of paths) {
    const clean = raw.trim().replace(/^\/+|\/+$/g, "");
    if (!clean) continue;
    const segments = clean.split("/").filter(Boolean);
    let prefix = "";
    for (const segment of segments) {
      prefix = prefix ? `${prefix}/${segment}` : segment;
      allPaths.add(prefix);
    }
  }

  const ordered = [...allPaths].sort(
    (a, b) =>
      a.replaceAll("/", "\0").localeCompare(b.replaceAll("/", "\0"), "zh-CN", { numeric: true }) ||
      a.localeCompare(b),
  );

  const children = new Map<string, string[]>();
  for (const path of ordered) {
    const parent = path.slice(0, Math.max(0, path.lastIndexOf("/")));
    const items = children.get(parent) ?? [];
    items.push(path);
    children.set(parent, items);
  }

  const visible = new Set<string>();
  if (term) {
    for (const path of ordered) {
      if (path.toLowerCase().includes(term)) {
        const segments = path.split("/");
        while (segments.length) {
          visible.add(segments.join("/"));
          segments.pop();
        }
      }
    }
  }

  const result: FolderTreeNode[] = [];

  function append(parent: string, depth: number, ancestorGuides: boolean[]) {
    const list = (children.get(parent) ?? []).filter((path) => !term || visible.has(path));
    for (let index = 0; index < list.length; index += 1) {
      const path = list[index]!;
      const isLast = index === list.length - 1;
      const childPaths = (children.get(path) ?? []).filter((child) => !term || visible.has(child));
      const branch = children.has(path) && (!term || childPaths.length > 0);
      const expanded = Boolean(term) || !folded.has(path);
      result.push({
        path,
        name: path.split("/").at(-1)!,
        depth,
        branch,
        expanded,
        isLast,
        ancestorGuides,
      });
      if (branch && expanded) {
        append(path, depth + 1, [...ancestorGuides, !isLast]);
      }
    }
  }

  append("", 1, []);
  return result;
}
