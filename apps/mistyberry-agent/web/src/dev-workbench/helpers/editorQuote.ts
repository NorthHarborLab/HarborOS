import type { EditorSelection } from "@mistyberry/dev-editor/helpers/selection";

export interface EditorTarget {
  id: string;
  root: string;
  key: string;
}

export function appendEditorQuote(draft: string, selection: EditorSelection): string | null {
  const { path, start, end, dirty, text } = selection;
  const title =
    JSON.stringify(path) + " L" + start + "–" + end + (dirty ? " （未保存）" : " （编辑器选区）");
  const longest =
    text.match(/\x60+/gu)?.reduce((size, marks) => Math.max(size, marks.length), 2) ?? 2;
  const fence = "\x60".repeat(longest + 1);
  const result = [draft ? draft + "\n" : "", title, fence, text, fence, ""]
    .filter((part, i) => i !== 0 || !!part)
    .join("\n");
  return result.length <= 64000 ? result : null;
}
