import { parse } from "@babel/parser";
import { inspectVue } from "./vueScript";
import { object } from "./projectConfig";

export function projectImports(path: string, text: string) {
  const names = new Set<string>();
  let incomplete = false;
  function record(literal: unknown) {
    if (!object(literal) || literal.type !== "StringLiteral" || typeof literal.value !== "string")
      return;
    if (names.size >= 96 || literal.value.length > 512) {
      incomplete = true;
      return;
    }
    names.add(literal.value);
  }
  function visit(root: unknown) {
    const pending = [root];
    while (pending.length) {
      const node = pending.pop();
      if (Array.isArray(node)) {
        pending.push(...node);
        continue;
      }
      if (!object(node) || !node.type) continue;
      switch (node.type) {
        case "ImportDeclaration":
        case "ExportNamedDeclaration":
        case "ExportAllDeclaration":
        case "ImportExpression":
          record(node.source);
          break;
        case "TSImportType":
          record(node.argument);
          break;
        case "TSExternalModuleReference":
          record(node.expression);
          break;
        case "CallExpression":
          if (
            object(node.callee) &&
            (node.callee.type === "Import" ||
              (node.callee.type === "Identifier" && node.callee.name === "require")) &&
            Array.isArray(node.arguments)
          )
            record(node.arguments[0]);
          break;
      }
      for (const item of Object.values(node))
        if (typeof item === "object" && item !== null) pending.push(item);
    }
  }
  try {
    const scripts = path.endsWith(".vue")
      ? inspectVue(text).scripts
      : [{ start: 0, end: text.length, extension: path.split(".").pop()! }];
    for (const { start, end, extension } of scripts) {
      const ast = parse(text.slice(start, end), {
        sourceType: "unambiguous",
        errorRecovery: true,
        attachComment: false,
        plugins: [
          "decorators-legacy",
          ["typescript", { dts: /\.d\.[cm]?ts$/.test(path) }],
          ...(extension.endsWith("x") || extension === "js" ? ["jsx" as const] : []),
        ],
      });
      visit(ast.program);
    }
  } catch {
    incomplete = true;
  }
  return { names: [...names], incomplete };
}
