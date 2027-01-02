import type { IRange } from "monaco-editor";

export interface EditorSelection {
  path: string;
  start: number;
  end: number;
  dirty: boolean;
  text: string;
}

export function readSelection(
  path: string,
  dirty: boolean,
  range: IRange,
  model: { getValueInRange(range: IRange): string; getValueLengthInRange(range: IRange): number },
): EditorSelection | null {
  const start = range.startLineNumber;
  const end =
    range.endColumn === 1 && range.endLineNumber > start
      ? range.endLineNumber - 1
      : range.endLineNumber;
  if (end - start >= 120 || model.getValueLengthInRange(range) > 8192) return null;
  const text = model.getValueInRange(range);
  if (!text.trim() || text.length > 8192) return null;
  return { path, start, end, dirty, text };
}
