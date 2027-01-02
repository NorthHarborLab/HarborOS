import type { DesktopDevEngineCatalog, DesktopDevExtensionCatalog } from "@mistyberry/desktop-sdk";
import type { ComposerToken, Suggestion } from "./composerSources";

function searchKey(value: string) {
  return value
    .toLowerCase()
    .replace(/[\s_.:-]+/gu, "")
    .replace(/^productiondesign/u, "productdesign");
}
export function mentions(
  position: ComposerToken,
  catalog?: DesktopDevEngineCatalog,
  plugins?: DesktopDevExtensionCatalog,
): Suggestion[] {
  if (
    position.marker !== "@" ||
    position.changedOnly ||
    position.lines ||
    catalog?.engine !== "codex"
  )
    return [];
  const query = searchKey(position.query);
  const choices: Suggestion[] = [];
  const names = new Set<string>();

  for (const item of plugins?.engine === "codex" && plugins.kind === "plugin"
    ? plugins.items
    : []) {
    if (
      !item.enabled ||
      item.transport !== "plugin" ||
      item.lifecycle === "install" ||
      !/^[-\w.]+@[-\w.]+$/u.test(item.name) ||
      names.has(item.name)
    )
      continue;
    names.add(item.name);
    const id = item.name.split("@")[0]!;
    if (!searchKey(id).includes(query)) continue;
    const label = id.replace(/[-_]/gu, " ").replace(/\b\w/gu, (c) => c.toUpperCase());

    choices.push({
      label: "@" + label,
      note: "插件 · " + item.name,
      mention: "[@" + label + "](plugin://" + item.name + ")",
    });
  }
  for (const command of catalog.commands) {
    if (!searchKey(command.name).includes(query) || !/^[-\w.:]+$/u.test(command.name)) continue;
    choices.push({
      label: "@" + command.name,
      note: "技能 · " + (command.description || command.scope),
      skill: command.name,
    });
  }
  return choices;
}

// 原生 Codex 只解析提示开头连续的 $技能。保留用户在光标两侧写好的文本。
export function insertMention(pos: ComposerToken, item: Suggestion) {
  const before = pos.text.slice(0, pos.start);
  const after = pos.text.slice(pos.caret);
  const text = before + after;
  const prefix = item.mention ?? (item.skill ? "$" + item.skill : "");
  const exists = item.mention
    ? text.startsWith(prefix + " ")
    : prefix &&
      text
        .match(/^(?:\$\S+\s+)+/u)?.[0]
        .split(/\s+/u)
        .includes(prefix);
  const lead = prefix && !exists ? prefix + " " : "";
  const left = lead + before;
  return { text: left + after, caret: left.length };
}
