import type {
  DesktopDevSourceReference,
  DesktopDevSourceTarget,
  DesktopDevWorkbench,
  DesktopDevEngineCatalog,
} from "@mistyberry/desktop-sdk";
export type SourceApi = Pick<DesktopDevWorkbench, "sourceCandidates" | "previewSource">;
export type DraftSource = { reference: DesktopDevSourceReference; size: number };
export type Suggestion = {
  label: string;
  note: string;
  target?: DesktopDevSourceTarget;
  compact?: boolean;
  skill?: string;
  mention?: string;
};
export function sourceLabel(ref: DesktopDevSourceTarget) {
  return (
    "@" +
    ref.path +
    (ref.kind === "directory" ? "/" : ref.startLine ? `:L${ref.startLine}-L${ref.endLine}` : "")
  );
}
export function eventSources(raw: unknown): string[] {
  if (!Array.isArray(raw)) return [];
  return raw.slice(0, 8).flatMap((item) => {
    if (
      !item ||
      typeof item.path !== "string" ||
      (item.kind !== "file" && item.kind !== "directory")
    )
      return [];
    return [
      sourceLabel({
        path: item.path,
        kind: item.kind,
        startLine: typeof item.startLine === "number" ? item.startLine : undefined,
        endLine: typeof item.endLine === "number" ? item.endLine : undefined,
      }),
    ];
  });
}
export function composerToken(text: string, caret: number) {
  const left = text.slice(0, caret);
  const found = /(?:^|\s)(@)[ \t]([^\s@]*)$/u.exec(left) ?? /(?:^|\s)([@/$])([^\s@]*)$/u.exec(left);
  if (!found || (caret < text.length && !/\s/u.test(text.charAt(caret)))) return;
  const marker = found[1]!;
  const raw = found[2]!;
  const start = left.lastIndexOf(marker, caret - raw.length - 1);
  if (marker !== "@" && text.slice(0, start).trim()) return;
  const changedOnly = marker === "@" && raw.startsWith("git:");
  const token = changedOnly ? raw.slice(4) : raw;
  const range = marker === "@" ? /:L?(\d+)(?:-L?(\d+))?$/iu.exec(token) : null;
  return {
    text,
    caret,
    start,
    marker,
    changedOnly,
    query: range ? token.slice(0, range.index) : token,
    lines: range
      ? { startLine: Number(range[1]), endLine: Number(range[2] ?? range[1]) }
      : undefined,
  };
}
export type ComposerToken = NonNullable<ReturnType<typeof composerToken>>;
export function commandOptions(
  token: ComposerToken,
  catalog: DesktopDevEngineCatalog,
  compact: boolean,
): Suggestion[] {
  if (token.marker === "$" && catalog.engine !== "codex") return [];
  const prefix = catalog.protocol === "acp" ? "/" : "$";
  const result: Suggestion[] = catalog.commands
    .filter((c) => prefix != "/" || c.name !== "compact")
    .map((c) => ({
      label: prefix + c.name,
      note: [c.scope, c.description].filter(Boolean).join(" · "),
    }));
  if (compact && token.marker === "/" && !token.text.slice(token.caret).trim())
    result.unshift({ label: "/compact", note: "确认后压缩当前会话", compact: true });
  return result.filter((entry) =>
    entry.label.slice(1).toLowerCase().includes(token.query.toLowerCase()),
  );
}
export function checkSourceLimit(existing: readonly DraftSource[], next: DraftSource) {
  if (existing.some((item) => sourceLabel(item.reference) === sourceLabel(next.reference)))
    return "已引用该范围，请先移除原引用";
  if (existing.length >= 8) return "每轮最多引用 8 项";
  if (existing.reduce((sum, item) => sum + item.size, next.size) > 32000)
    return "引用合计超过 32000 个字符，请缩小范围";
  return "";
}
