import type { editor, IDisposable, IPosition, IRange } from "monaco-editor";

export interface CursorContext {
  line: number;
  column: number;
  changedLines: number[];
}

export interface NextPatch {
  range: IRange;
  before: string;
  replacement: string;
}

// 以整行为边界取上下文，避免截断 UTF-16 代理对，也不将已删除的原文带给模型。
export function cursorWindow(
  model: Pick<editor.ITextModel, "getLineCount" | "getLineContent" | "getLineLength" | "getEOL">,
  position: IPosition,
  saved: string,
  dirty: boolean,
) {
  const { lineNumber: line, column } = position;
  let start = line;
  let end = line;
  let budget = 8192 - model.getLineLength(line);
  if (budget < 0) return null;
  const eol = model.getEOL().length;
  const count = model.getLineCount();
  for (let distance = 1; distance <= 30; distance++) {
    if (start > 1 && start === line - distance + 1) {
      const size = model.getLineLength(start - 1) + eol;
      if (size <= budget) {
        budget -= size;
        start--;
      }
    }
    if (end < count && end === line + distance - 1) {
      const size = model.getLineLength(end + 1) + eol;
      if (size <= budget) {
        budget -= size;
        end++;
      }
    }
  }
  const changedLines: number[] = [];
  if (dirty) {
    const old = saved.split(/\r\n?|\n/u, end);
    for (let i = start; i <= end; i++)
      if (old[i - 1] !== model.getLineContent(i)) changedLines.push(i);
  }
  const range: IRange = {
    startLineNumber: start,
    startColumn: 1,
    endLineNumber: end,
    endColumn: model.getLineLength(end) + 1,
  };
  return { range, cursor: { line, column, changedLines } };
}

// 建议只在用户主动定位后占用 Tab 和 Esc，不修改缓冲、选区或撤销栈。
export function stageNextEdit(
  editor: editor.ICodeEditor,
  patch: NextPatch,
  accept: () => void,
  cancel: () => void,
): IDisposable | null {
  const host = editor.getDomNode();
  const model = editor.getModel();
  if (
    !host ||
    !model ||
    model.getValueInRange(patch.range).replace(/\r\n?/gu, "\n") !== patch.before
  )
    return null;
  const range = patch.range;
  editor.setPosition({ lineNumber: range.startLineNumber, column: range.startColumn });
  editor.revealRangeInCenter(range);
  editor.focus();
  const ghost = patch.replacement.split("\n", 1)[0]?.slice(0, 180) ?? "";
  const changed = editor.createDecorationsCollection([
    {
      range,
      options: {
        inlineClassName: patch.before ? "cs-next-before" : undefined,
        className: "cs-next-target",
        after: ghost ? { content: ghost, inlineClassName: "cs-next-after" } : undefined,
      },
    },
  ]);
  const key = (event: KeyboardEvent) => {
    if (
      !editor.hasTextFocus() ||
      event.isComposing ||
      event.ctrlKey ||
      event.altKey ||
      event.metaKey ||
      event.shiftKey
    )
      return;
    if (event.key !== "Tab" && event.key !== "Escape") return;
    event.preventDefault();
    event.stopImmediatePropagation();
    if (event.repeat) return;
    if (event.key === "Tab") accept();
    else cancel();
  };
  host.addEventListener("keydown", key, true);
  const subs = [
    editor.onDidChangeCursorSelection(cancel),
    editor.onDidChangeModelContent(cancel),
    editor.onDidChangeModel(cancel),
    editor.onDidDispose(cancel),
  ];
  return {
    dispose() {
      host.removeEventListener("keydown", key, true);
      subs.forEach((sub) => sub.dispose());
      if (editor.getModel() === model && !model.isDisposed()) changed.clear();
    },
  };
}
