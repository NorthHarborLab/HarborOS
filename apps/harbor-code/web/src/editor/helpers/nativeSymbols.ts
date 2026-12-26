import type { Node, Tree } from "web-tree-sitter";
import type {
  LocalKind,
  LocalSymbol,
  SyntaxLanguage,
  SyntaxSnapshot,
} from "../definitions/nativeSyntax";

const classes = new Set([
  "class_definition",
  "class_declaration",
  "record_declaration",
  "interface_declaration",
  "struct_declaration",
  "enum_declaration",
]);
const functions = new Set([
  "function_definition",
  "method_declaration",
  "local_function_statement",
  "constructor_declaration",
]);
const ignored = new Set([
  "comment",
  "string",
  "string_literal",
  "raw_string_literal",
  "verbatim_string_literal",
  "character_literal",
]);

// 每个作用域保留源码偏移，补全只查当前文件和可见的父级。以类声明位置区分同名类型。
export function collectSyntax(tree: Tree, language: SyntaxLanguage): SyntaxSnapshot {
  const result: SyntaxSnapshot = { symbols: [], issues: [] };
  const root = tree.rootNode;
  const python = language === "python";
  const scopes = [{ node: root, owner: undefined as number | undefined }];
  const cursor = tree.walk();
  const add = (
    name: Node | null | undefined,
    kind: LocalKind,
    scope: Node,
    typeName?: string,
    owner?: number,
  ) => {
    if (
      !name ||
      name.isMissing ||
      name.endIndex <= name.startIndex ||
      name.endIndex - name.startIndex > 256
    )
      return;
    result.symbols.push({
      name: name.text,
      kind,
      start: name.startIndex,
      end: name.endIndex,
      from: scope.startIndex,
      to: scope.endIndex,
      typeName: typeName?.slice(0, 256),
      owner,
    });
  };
  try {
    let done = false;
    while (!done) {
      const node = cursor.currentNode;
      const tag = node.type;
      const scope = scopes.at(-1)!;
      const inClass = classes.has(scope.node.type);
      if (python && tag === "block" && node.namedChildCount === 0 && result.issues.length < 80) {
        result.issues.push({
          start: Math.max(0, node.startIndex - 1),
          end: node.startIndex,
          message: "需要缩进的语句块",
        });
      } else if (node.isError || node.isMissing) {
        if (result.issues.length < 80) {
          result.issues.push({
            start: node.startIndex,
            end: Math.min(node.endIndex, node.startIndex + 96),
            message: node.isMissing ? "缺少 " + tag : "无法解析这段代码，请检查语法",
          });
        }
      } else if (result.symbols.length < 6000) {
        if (classes.has(tag)) {
          const name = node.childForFieldName("name");
          add(name, "class", scope.node, undefined, inClass ? scope.owner : undefined);
          scopes.push({ node, owner: name?.startIndex });
        } else if (functions.has(tag)) {
          if (tag !== "constructor_declaration")
            add(
              node.childForFieldName("name"),
              inClass ? "method" : "function",
              scope.node,
              undefined,
              inClass ? scope.owner : undefined,
            );
          scopes.push({ node, owner: scope.owner });
        } else if (tag === "block" && !python) {
          scopes.push({ node, owner: scope.owner });
        } else if (tag === "property_declaration" || tag === "enum_member_declaration") {
          add(
            node.childForFieldName("name"),
            "property",
            scope.node,
            node.childForFieldName("type")?.text,
            scope.owner,
          );
        } else if (tag === "variable_declarator") {
          const declared = node.parent?.childForFieldName("type");
          const type =
            declared?.type === "implicit_type"
              ? node.lastNamedChild?.childForFieldName("type")
              : declared;
          add(
            node.childForFieldName("name"),
            inClass ? "property" : "variable",
            scope.node,
            type?.text,
            inClass ? scope.owner : undefined,
          );
        } else if (
          tag === "parameter" ||
          tag === "typed_parameter" ||
          tag === "default_parameter" ||
          tag === "typed_default_parameter"
        ) {
          add(
            node.childForFieldName("name") ?? node.firstNamedChild,
            "parameter",
            scope.node,
            node.childForFieldName("type")?.text,
          );
        } else if (python && tag === "identifier" && node.parent?.type === "parameters") {
          add(node, "parameter", scope.node);
        } else if (python && tag === "assignment") {
          const left = node.childForFieldName("left");
          const right = node.childForFieldName("right");
          const type =
            node.childForFieldName("type") ??
            (right?.type === "call" ? right.childForFieldName("function") : null);
          if (left?.type === "identifier")
            add(
              left,
              inClass ? "property" : "variable",
              scope.node,
              type?.text,
              inClass ? scope.owner : undefined,
            );
          if (left?.type === "attribute" && left.childForFieldName("object")?.text === "self") {
            const cls = [...scopes].reverse().find((item) => classes.has(item.node.type));
            if (cls)
              add(left.childForFieldName("attribute"), "property", cls.node, type?.text, cls.owner);
          }
        }
      }
      if (!ignored.has(tag) && cursor.gotoFirstChild()) continue;
      for (;;) {
        if (scopes.length > 1 && cursor.currentNode.id === scopes.at(-1)!.node.id) scopes.pop();
        if (cursor.gotoNextSibling()) break;
        if (!cursor.gotoParent()) {
          done = true;
          break;
        }
      }
    }
  } finally {
    cursor.delete();
  }
  return result;
}

// 仅解析简单接收者，未知表达式不猜测类型，也不合并其他类的成员。
export function visibleSymbols(
  symbols: readonly LocalSymbol[],
  offset: number,
  receiver?: string,
): LocalSymbol[] {
  const visible = symbols
    .filter(
      (sym) =>
        sym.from <= offset && offset <= sym.to && (sym.kind !== "variable" || sym.start <= offset),
    )
    .sort((a, b) => b.from - a.from || a.to - b.to || b.start - a.start);
  let available = visible;
  if (receiver !== undefined) {
    let owner: number | undefined;
    if (receiver === "self" || receiver === "this" || receiver === "cls") {
      owner = visible.find((sym) => sym.owner !== undefined)?.owner;
    } else {
      const target = visible.find((sym) => sym.name === receiver);
      owner =
        target?.kind === "class"
          ? target.start
          : visible.find((sym) => sym.kind === "class" && sym.name === target?.typeName)?.start;
    }
    available = owner === undefined ? [] : symbols.filter((sym) => sym.owner === owner);
  }
  const names = new Set<string>();
  return available.filter((item) => {
    if (names.has(item.name)) return false;
    names.add(item.name);
    return true;
  });
}
