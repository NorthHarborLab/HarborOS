import { NodeTypes, parse } from "@vue/compiler-dom";

export interface VueScript {
  start: number;
  end: number;
  setup: boolean;
  extension: "js" | "ts" | "jsx" | "tsx";
}

export interface VueIssue {
  message: string;
  start: number;
  end: number;
}

// SFC 的偏移与 Monaco 一样使用 UTF-16 代码单元。不要对脚本做 trim 或换行转换。
export function inspectVue(source: string) {
  const issues: VueIssue[] = [];
  const scripts: VueScript[] = [];
  const root = parse(source, {
    parseMode: "sfc",
    onError(error) {
      const start = error.loc?.start.offset ?? 0;
      issues.push({ message: error.message, start, end: error.loc?.end.offset ?? start });
    },
  });
  for (const block of root.children) {
    if (block.type !== NodeTypes.ELEMENT || block.tag !== "script" || block.isSelfClosing) continue;
    const attributes = block.props.filter((prop) => prop.type === NodeTypes.ATTRIBUTE);
    if (attributes.some((attr) => attr.name === "src")) continue;
    const extension = attributes.find((attr) => attr.name === "lang")?.value?.content ?? "js";
    if (extension !== "js" && extension !== "ts" && extension !== "jsx" && extension !== "tsx")
      continue;
    const content = block.children[0];
    if (!content || content.type !== NodeTypes.TEXT) continue;
    scripts.push({
      setup: attributes.some((attr) => attr.name === "setup"),
      start: content.loc.start.offset,
      end: content.loc.end.offset,
      extension,
    });
  }
  const template = root.children.find(
    (child) => child.type === NodeTypes.ELEMENT && child.tag === "template",
  );
  const inline =
    template?.type === NodeTypes.ELEMENT &&
    !template.props.some(
      (prop) =>
        prop.type === NodeTypes.ATTRIBUTE &&
        (prop.name === "src" || (prop.name === "lang" && prop.value?.content !== "html")),
    );
  return { issues, scripts, template: inline ? template.children : undefined };
}

export function scriptAt<T extends VueScript>(scripts: readonly T[], offset: number) {
  return scripts.find((script) => offset >= script.start && offset <= script.end);
}

const macros = new Set([
  "defineProps",
  "defineEmits",
  "defineExpose",
  "defineOptions",
  "defineSlots",
  "defineModel",
  "withDefaults",
]);
export function isVueMacro(code: string | undefined, word: string) {
  return code === "2304" && macros.has(word);
}
