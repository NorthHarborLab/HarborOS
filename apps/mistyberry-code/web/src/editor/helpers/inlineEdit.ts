import { cursorWindow, stageNextEdit, type CursorContext, type NextPatch } from "./nextEdit";
import type { editor, IDisposable } from "monaco-editor";
import type { EditorTabItem } from "../definitions/types";
import { readSelection, type EditorSelection } from "./selection";

export interface InlineEdit extends EditorSelection {
  etag: string;
  language: string;
  valid(): boolean;
  cursor?: CursorContext;
  stage?(patch: NextPatch, accept: () => void, cancel: () => void): IDisposable | null;
  apply(text: string, patch?: NextPatch): boolean;
}

export function captureInlineEdit(
  editor: editor.ICodeEditor,
  active: () => EditorTabItem | null,
  editable: () => boolean,
  next = false,
): InlineEdit | null {
  const tab = active();
  const model = editor.getModel();
  const position = editor.getPosition();
  if (!tab || !model || !tab.etag || !position) return null;
  const context = next ? cursorWindow(model, position, tab.savedContent, tab.dirty) : null;
  const selection = editor.getSelection();
  const range = next ? context?.range : selection;
  if (!range || (!next && selection?.isEmpty())) return null;
  const selected = next
    ? {
        path: tab.relativePath,
        dirty: tab.dirty,
        text: model.getValueInRange(range),
        start: range.startLineNumber,
        end: range.endLineNumber,
      }
    : readSelection(tab.relativePath, tab.dirty, range, model);
  if (!selected) return null;
  const version = model.getVersionId();
  const { key, etag, lineEnding } = tab;
  const valid = () => {
    const now = active();
    return (
      !!now &&
      now.key === key &&
      now.etag === etag &&
      now.viewMode === "code" &&
      !now.saving &&
      !now.conflict &&
      now.lineEnding === lineEnding &&
      editable() &&
      !model.isDisposed() &&
      editor.getModel() === model &&
      model.getVersionId() === version &&
      model.getValueInRange(range) === selected.text
    );
  };
  if (!valid()) return null;
  return {
    ...selected,
    etag,
    language: model.getLanguageId(),
    valid,
    cursor: context?.cursor,
    stage(patch, accept, cancel) {
      return context && valid() ? stageNextEdit(editor, patch, accept, cancel) : null;
    },
    apply(text, patch) {
      if (!valid() || Boolean(context) !== Boolean(patch)) return false;
      const target = patch?.range ?? range;
      if (
        patch &&
        (patch.replacement !== text ||
          target.startLineNumber < range.startLineNumber ||
          target.endLineNumber > range.endLineNumber ||
          model.getValueInRange(target).replace(/\r\n?/gu, "\n") !== patch.before)
      )
        return false;
      editor.pushUndoStop();
      const applied = editor.executeEdits("mistyberry.inlineEdit", [
        { range: target, text, forceMoveMarkers: true },
      ]);
      editor.pushUndoStop();
      return applied;
    },
  };
}
