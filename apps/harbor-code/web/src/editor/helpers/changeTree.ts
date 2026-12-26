export interface ChangedPath {
  key: string;
  path: string;
  badge: string;
}

export interface ChangeGroup<T> {
  id: string;
  label: string;
  staged?: boolean;
  files: T[];
}

interface Folder<T> {
  key: string;
  label: string;
  files: T[];
  direct: T[];
  children: Map<string, Folder<T>>;
}

export function changeRows<T extends ChangedPath>(
  groups: ChangeGroup<T>[],
  search: string,
  flat: boolean,
) {
  const query = search.trim().toLowerCase();
  const rows: {
    key: string;
    label: string;
    level: number;
    parents: string[];
    staged: boolean;
    files: T[];
    file?: T;
  }[] = [];
  function folder(key: string, label: string): Folder<T> {
    return { key, label, files: [], direct: [], children: new Map() };
  }
  for (const group of groups) {
    const root = folder(group.id, group.label);
    for (const file of group.files) {
      if (!file.path.toLowerCase().includes(query)) continue;
      let node = root;
      node.files.push(file);
      if (!flat)
        for (const part of file.path.split("/").slice(0, -1)) {
          let child = node.children.get(part);
          if (!child) {
            child = folder(node.key + "/" + part, part);
            node.children.set(part, child);
          }
          node = child;
          node.files.push(file);
        }
      node.direct.push(file);
    }
    const staged = !!group.staged;
    function walk(node: Folder<T>, parents: string[]) {
      let label = node.label;
      while (node !== root && node.children.size === 1 && !node.direct.length) {
        node = node.children.values().next().value!;
        label += "/" + node.label;
      }
      rows.push({
        key: node.key,
        label,
        level: parents.length,
        parents,
        staged,
        files: node.files,
      });
      const ancestors = [...parents, node.key];
      for (const child of node.children.values()) walk(child, ancestors);
      for (const file of node.direct)
        rows.push({
          key: "file:" + file.key,
          label: flat ? file.path : file.path.split("/").pop()!,
          level: ancestors.length,
          parents: ancestors,
          staged,
          files: [file],
          file,
        });
    }
    if (root.files.length) walk(root, []);
  }
  return rows;
}
