import type { Node, Tree } from "web-tree-sitter";

export interface PythonImports {
  modules: string[];
  partial: boolean;
}

// 只解析语法树中的静态导入，不求值动态模块名。
export function pythonImports(tree: Tree): PythonImports {
  const names = new Set<string>();
  const pending = [tree.rootNode];
  let partial = false;
  function add(name: string) {
    if (!name || name.length > 512 || names.size >= 96) {
      partial = true;
      return;
    }
    names.add(name);
  }
  function imported(node: Node) {
    return (node.type === "aliased_import" ? node.childForFieldName("name") : node)?.text.replace(
      /\s+/g,
      "",
    );
  }
  while (pending.length) {
    const node = pending.pop()!;
    if (node.type === "import_statement" || node.type === "import_from_statement") {
      const base = node.childForFieldName("module_name")?.text.replace(/\s+/g, "") ?? "";
      if (base) add(base);
      for (const name of node.childrenForFieldName("name")) {
        const suffix = imported(name);
        if (suffix) add(base + (base && !base.endsWith(".") ? "." : "") + suffix);
      }
      continue;
    }
    if (node.type === "call") {
      const callee = node.childForFieldName("function")?.text;
      if (callee === "__import__" || callee?.endsWith("import_module")) partial = true;
    }
    for (const child of node.namedChildren) if (child) pending.push(child);
  }
  return { modules: [...names], partial };
}
