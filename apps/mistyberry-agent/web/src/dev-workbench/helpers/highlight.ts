import { createLowlight, common } from "lowlight";
const highlighter = createLowlight(common);
type HighlightNode = ReturnType<typeof highlighter.highlight>["children"][number];
export type HighlightPart = { text: string; className: string };
export function highlight(language: string, code: string): HighlightPart[] {
  const name = language.split(/\s+/u)[0]?.toLowerCase() ?? "";
  const plain = [{ text: code, className: "" }];
  if (!name || code.length > 24000 || !highlighter.registered(name)) return plain;
  const parts: HighlightPart[] = [];
  function visit(node: HighlightNode, inherited: string) {
    if (node.type === "text") {
      parts.push({ text: node.value, className: inherited });
    } else if (node.type === "element") {
      const names = node.properties.className;
      const tag = Array.isArray(names)
        ? names.find((entry) => typeof entry === "string" && /^hljs-[\w-]+$/u.test(entry))
        : undefined;
      for (const child of node.children) visit(child, typeof tag === "string" ? tag : inherited);
    }
  }
  try {
    for (const child of highlighter.highlight(name, code).children) visit(child, "");
    return parts.length > 4000 || parts.map((token) => token.text).join("") !== code
      ? plain
      : parts;
  } catch {
    return plain;
  }
}
