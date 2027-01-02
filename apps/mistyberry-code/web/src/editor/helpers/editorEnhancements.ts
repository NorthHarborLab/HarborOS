import { parse } from "@babel/parser";
import type { CallExpression, Node } from "@babel/types";
import type * as Monaco from "monaco-editor";
import { toRaw } from "vue";
import { toFileUri } from "./lspClient";

export const MAX_GUTTER_DIFF_LINES = 15_000;
const MAX_MYERS_EDIT_DISTANCE = 2_400;
const ENHANCEMENTS_STYLE_ELEMENT_ID = "mistyberry-editor-enhancements-styles";

function t(zh: string, en: string): string {
  return typeof document !== "undefined" && /^en(?:-|$)/i.test(document.documentElement.lang)
    ? en
    : zh;
}

export type GitDiffHunkKind = "added" | "modified" | "deleted";

export interface GitDiffHunk {
  id: string;
  kind: GitDiffHunkKind;
  oldStartLine: number;
  oldLines: string[];
  newStartLine: number;
  newEndLine: number;
  newLines: string[];
  /** Records whether HEAD ended with a trailing newline for exact EOF rollback restoration. */
  oldHasTrailingNewline?: boolean;
  /** Set for the EOF hunk so the preview can show a changed final line terminator. */
  newHasTrailingNewline?: boolean;
}

export interface ComputeGitHunksOptions {
  maxLines?: number;
  existsInHead?: boolean;
}

export interface GitHeadContentResponse {
  path: string;
  isGitRepository: boolean;
  existsInHead: boolean;
  isTooLarge?: boolean;
  content: string;
}

export interface LspInlayBridgeLike {
  readonly currentState: string;
  sendCustomRequest(method: string, params: unknown): Promise<unknown>;
}

export interface ParsedInlayHintLabelPart {
  label: string;
  tooltip?: string | { kind: "markdown" | "plaintext"; value: string };
}

export interface ParsedInlayHintTextEdit {
  range: {
    startLineNumber: number;
    startColumn: number;
    endLineNumber: number;
    endColumn: number;
  };
  text: string;
}

export interface ParsedInlayHint {
  position: {
    lineNumber: number;
    column: number;
  };
  label: string | ParsedInlayHintLabelPart[];
  tooltip?: string | { kind: "markdown" | "plaintext"; value: string };
  kind?: 1 | 2;
  paddingLeft?: boolean;
  paddingRight?: boolean;
  textEdits?: ParsedInlayHintTextEdit[];
}

export type UnitTestRunStatus = "idle" | "running" | "passed" | "failed";

export interface DiscoveredUnitTest {
  id: string;
  framework: "csharp" | "js";
  attributeOrCall: string;
  name: string;
  namespaceName: string | null;
  className: string | null;
  fullyQualifiedName: string;
  filter: string;
  attributeLine: number;
  declarationLine: number;
  isParameterized?: boolean;
}

export interface ActiveTabEnhancementContext {
  rootPath: string;
  relativePath: string;
  languageId: string;
  readOnly?: boolean;
  workspaceId?: string;
}

export interface GutterHunkPopoverPayload {
  hunk: GitDiffHunk;
  hunkIndex: number;
  totalHunks: number;
  anchor: {
    x: number;
    y: number;
    lineNumber: number;
  };
  readOnly: boolean;
}

/** Fixed viewport coordinates. Prefer the space below the line, then above it. */
export function computeHunkPopoverPosition(
  anchor: { x: number; y: number } | null,
  size: { width: number; height: number },
  viewport: { width: number; height: number },
): { left: number; top: number } {
  const margin = 10;
  const x = anchor?.x ?? 72;
  const y = anchor?.y ?? 72;
  const maxLeft = viewport.width - size.width - margin;
  const maxTop = viewport.height - size.height - margin;
  const above = y - size.height - 28;
  const top = y > maxTop && above >= margin ? above : y;
  return {
    left: Math.round(Math.max(margin, Math.min(x, maxLeft))),
    top: Math.round(Math.max(margin, Math.min(top, maxTop))),
  };
}

export function hunkPopoverKeyAction(
  event: Pick<
    KeyboardEvent,
    "key" | "defaultPrevented" | "isComposing" | "ctrlKey" | "metaKey" | "altKey" | "shiftKey"
  >,
  allowNavigation: boolean,
): "prev" | "next" | "close" | null {
  if (
    event.defaultPrevented ||
    event.isComposing ||
    event.ctrlKey ||
    event.metaKey ||
    event.altKey ||
    event.shiftKey
  )
    return null;
  if (event.key === "Escape") return "close";
  if (allowNavigation && event.key === "ArrowUp") return "prev";
  if (allowNavigation && event.key === "ArrowDown") return "next";
  return null;
}

export interface BindEditorEnhancementsOptions {
  getActiveContext: () => ActiveTabEnhancementContext | null;
  resolveModelContext?: (model: Monaco.editor.ITextModel) => {
    rootPath: string;
    relativePath: string;
    bridge?: LspInlayBridgeLike | null;
  } | null;
  fetchHeadContent?: (ctx: ActiveTabEnhancementContext) => Promise<GitHeadContentResponse | null>;
  stickyScrollEnabled?: () => boolean;
  inlayHintsEnabled?: () => boolean;
  unitTestGutterEnabled?: () => boolean;
  getActiveBreakpointLines?: () => ReadonlySet<number> | readonly number[];
  onOpenHunkPopover?: (payload: GutterHunkPopoverPayload) => void;
  onCloseHunkPopover?: () => void;
  onRunUnitTest?: (
    test: DiscoveredUnitTest,
    ctx: ActiveTabEnhancementContext,
  ) => unknown | Promise<unknown>;
  editDebounceMs?: number;
}

export interface EditorEnhancementsController extends Monaco.IDisposable {
  refresh(options?: { reloadHead?: boolean }): Promise<void>;
  invalidateHeadCache(relativePath?: string): void;
  syncPreferences(): void;
  navigateHunk(direction: "prev" | "next", openPopover?: boolean): GitDiffHunk | null;
  rollbackActiveHunk(hunk: GitDiffHunk): boolean;
  setUnitTestStatus(testId: string, status: UnitTestRunStatus): void;
  getUnitTestStatus(testId: string): UnitTestRunStatus;
  getCurrentHunks(): readonly GitDiffHunk[];
  getCurrentUnitTests(): readonly DiscoveredUnitTest[];
}

export interface RollbackRangeCoords {
  startLineNumber: number;
  startColumn: number;
  endLineNumber: number;
  endColumn: number;
}

export interface RollbackModelLike {
  getValue(): string;
  getEOL(): string;
  getLineCount(): number;
  getLineMaxColumn(lineNumber: number): number;
}

export interface RollbackMonacoApiLike<TRange = Monaco.IRange> {
  Range: new (
    startLineNumber: number,
    startColumn: number,
    endLineNumber: number,
    endColumn: number,
  ) => TRange;
}

export interface RollbackEditorLike<TRange = Monaco.IRange> {
  pushUndoStop?: () => boolean | void;
  executeEdits(
    source: string | null | undefined,
    edits: Array<{ range: TRange; text: string | null; forceMoveMarkers?: boolean }>,
  ): boolean;
}

interface ParsedDocumentLines {
  lines: string[];
  hasTrailingNewline: boolean;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

function countLogicalLinesBounded(text: string, limit: number): number {
  if (text.length === 0) {
    return 0;
  }
  let count = 1;
  for (let i = 0; i < text.length; i++) {
    const code = text.charCodeAt(i);
    if (code === 10) {
      if (i + 1 < text.length) {
        count++;
        if (count > limit) {
          return count;
        }
      }
    } else if (code === 13 && text.charCodeAt(i + 1) !== 10) {
      if (i + 1 < text.length) {
        count++;
        if (count > limit) {
          return count;
        }
      }
    }
  }
  return count;
}

export function parseDocumentLines(text: string): ParsedDocumentLines {
  if (text.length === 0) {
    return { lines: [], hasTrailingNewline: false };
  }
  const normalized = text.replace(/\r\n/g, "\n").replace(/\r/g, "\n");
  const hasTrailingNewline = normalized.endsWith("\n");
  const body = hasTrailingNewline ? normalized.slice(0, -1) : normalized;
  return {
    lines: body.split("\n"),
    hasTrailingNewline,
  };
}

type DiffOp = "equal" | "delete" | "insert";

function runMyersLineDiff(oldMid: readonly string[], newMid: readonly string[]): DiffOp[] | null {
  const n = oldMid.length;
  const m = newMid.length;
  const maxD = n + m;
  if (maxD === 0) {
    return [];
  }
  if (Math.abs(n - m) > MAX_MYERS_EDIT_DISTANCE) {
    return null;
  }

  const limitD = Math.min(maxD, MAX_MYERS_EDIT_DISTANCE);
  const vOffset = limitD + 2;
  const v = new Int32Array(2 * vOffset + 1);
  const snapshots: Int32Array[] = [];
  let reachedD = -1;

  for (let d = 0; d <= limitD; d++) {
    // Snapshot k in [-(d + 1) .. +(d + 1)] before step d mutates v.
    const snap = v.slice(vOffset - d - 1, vOffset + d + 2);
    snapshots.push(snap);

    for (let k = -d; k <= d; k += 2) {
      let x: number;
      if (k === -d || (k !== d && v[vOffset + k - 1]! < v[vOffset + k + 1]!)) {
        x = v[vOffset + k + 1]!;
      } else {
        x = v[vOffset + k - 1]! + 1;
      }
      let y = x - k;
      while (x < n && y < m && oldMid[x] === newMid[y]) {
        x++;
        y++;
      }
      v[vOffset + k] = x;
      if (x >= n && y >= m) {
        reachedD = d;
        break;
      }
    }
    if (reachedD !== -1) {
      break;
    }
  }

  if (reachedD === -1) {
    return null;
  }

  const reversedOps: DiffOp[] = [];
  let x = n;
  let y = m;

  for (let d = reachedD; d > 0; d--) {
    const snap = snapshots[d]!;
    const snapOffset = d + 1;
    const readSnap = (diag: number): number => snap[snapOffset + diag]!;
    const k = x - y;

    const moveDown = k === -d || (k !== d && readSnap(k - 1) < readSnap(k + 1));
    const prevK = moveDown ? k + 1 : k - 1;
    const prevX = readSnap(prevK);
    const prevY = prevX - prevK;

    // Walk the diagonal back to the insertion or deletion at distance d.
    while (x > prevX && y > prevY) {
      x--;
      y--;
      reversedOps.push("equal");
    }
    if (moveDown) {
      y--;
      reversedOps.push("insert");
    } else {
      x--;
      reversedOps.push("delete");
    }
  }

  while (x > 0 && y > 0) {
    x--;
    y--;
    reversedOps.push("equal");
  }

  reversedOps.reverse();
  return reversedOps;
}

/**
 * Computes line-level Git diff hunks between `headText` and `currentText` using Myers shortest-edit-script.
 * Gracefully returns `[]` if either document exceeds `maxLines` (default: 15,000 lines).
 */
export function computeGitHunks(
  headText: string,
  currentText: string,
  options?: ComputeGitHunksOptions,
): GitDiffHunk[] {
  const maxLines = Math.min(options?.maxLines ?? MAX_GUTTER_DIFF_LINES, MAX_GUTTER_DIFF_LINES);
  const original = options?.existsInHead === false ? "" : headText;
  if (
    original === currentText ||
    !(maxLines > 0) ||
    countLogicalLinesBounded(original, maxLines) > maxLines ||
    countLogicalLinesBounded(currentText, maxLines) > maxLines
  ) {
    return [];
  }

  const oldDoc = parseDocumentLines(original);
  const newDoc = parseDocumentLines(currentText);
  const oldLines = oldDoc.lines;
  const newLines = newDoc.lines;
  let prefix = 0;
  while (
    prefix < Math.min(oldLines.length, newLines.length) &&
    oldLines[prefix] === newLines[prefix]
  ) {
    prefix++;
  }
  let oldEnd = oldLines.length;
  let newEnd = newLines.length;
  while (oldEnd > prefix && newEnd > prefix && oldLines[oldEnd - 1] === newLines[newEnd - 1]) {
    oldEnd--;
    newEnd--;
  }

  const hunks: GitDiffHunk[] = [];
  function addHunk(oldStart: number, oldStop: number, newStart: number, newStop: number): void {
    if (oldStart === oldStop && newStart === newStop) return;
    const kind = oldStart === oldStop ? "added" : newStart === newStop ? "deleted" : "modified";
    hunks.push({
      id: `hunk-${hunks.length}-${kind}-${oldStart + 1}-${newStart + 1}-${newStop}`,
      kind,
      oldStartLine: oldStart + 1,
      oldLines: oldLines.slice(oldStart, oldStop),
      newStartLine: newStart + 1,
      newEndLine: newStop,
      newLines: newLines.slice(newStart, newStop),
      oldHasTrailingNewline: oldDoc.hasTrailingNewline,
      newHasTrailingNewline: newStop === newLines.length ? newDoc.hasTrailingNewline : undefined,
    });
  }

  // Pure insertions/deletions and edits beyond the Myers budget use one bounded replacement.
  const ops =
    oldEnd > prefix && newEnd > prefix
      ? runMyersLineDiff(oldLines.slice(prefix, oldEnd), newLines.slice(prefix, newEnd))
      : null;
  let oldStart = prefix;
  let newStart = prefix;
  let x = prefix;
  let y = prefix;
  for (const op of ops ?? []) {
    if (op === "equal") {
      addHunk(oldStart, x, newStart, y);
      oldStart = ++x;
      newStart = ++y;
    } else if (op === "delete") {
      x++;
    } else {
      y++;
    }
  }
  addHunk(oldStart, oldEnd, newStart, newEnd);

  // A changed final terminator belongs to the EOF edit. If the last line itself
  // was unchanged, give it an independently reversible marker.
  if (
    oldDoc.hasTrailingNewline !== newDoc.hasTrailingNewline &&
    hunks.at(-1)?.newEndLine !== newLines.length
  ) {
    addHunk(oldLines.length - 1, oldLines.length, newLines.length - 1, newLines.length);
  }
  return hunks;
}

/**
 * Returns the 1-based editor line number where a hunk's gutter indicator is anchored.
 */
export function getHunkAnchorLine(hunk: GitDiffHunk, modelLineCount?: number): number {
  const raw =
    hunk.kind === "deleted" ? Math.max(1, hunk.newEndLine) : Math.max(1, hunk.newStartLine);
  if (modelLineCount !== undefined && modelLineCount >= 1) {
    return Math.min(raw, modelLineCount);
  }
  return raw;
}

/**
 * Finds the Git diff hunk matching a clicked 1-based gutter line number.
 */
export function findHunkAtLine(
  hunks: readonly GitDiffHunk[],
  lineNumber: number,
  modelLineCount?: number,
): { hunk: GitDiffHunk; index: number } | null {
  for (let i = 0; i < hunks.length; i++) {
    const hunk = hunks[i]!;
    if (hunk.kind === "deleted") {
      const anchor = getHunkAnchorLine(hunk, modelLineCount);
      if (lineNumber === anchor) {
        return { hunk, index: i };
      }
    } else if (lineNumber >= hunk.newStartLine && lineNumber <= hunk.newEndLine) {
      return { hunk, index: i };
    }
  }
  // Secondary check: allow clicking the line immediately below a mid-file deletion marker triangle.
  for (let i = 0; i < hunks.length; i++) {
    const hunk = hunks[i]!;
    if (hunk.kind === "deleted" && hunk.newStartLine === lineNumber) {
      return { hunk, index: i };
    }
  }
  return null;
}

/**
 * Builds Monaco `IModelDeltaDecoration[]` for `computeGitHunks` results using `linesDecorationsClassName`.
 */
export function buildGutterDiffDecorations<TRange = Monaco.IRange>(
  api: RollbackMonacoApiLike<TRange>,
  hunks: readonly GitDiffHunk[],
  modelLineCount: number,
): Array<{
  range: TRange;
  options: Monaco.editor.IModelDecorationOptions;
}> {
  const safeMaxLine = Math.max(1, modelLineCount);
  const items: Array<{
    range: TRange;
    options: Monaco.editor.IModelDecorationOptions;
  }> = [];

  for (const hunk of hunks) {
    if (hunk.kind === "added") {
      const start = Math.min(Math.max(1, hunk.newStartLine), safeMaxLine);
      const end = Math.min(Math.max(start, hunk.newEndLine), safeMaxLine);
      items.push({
        range: new api.Range(start, 1, end, 1),
        options: {
          isWholeLine: true,
          linesDecorationsClassName: "cs-gutter-diff-added",
          linesDecorationsTooltip: t(
            `新增 ${hunk.newLines.length} 行（点击预览或回滚）`,
            `Added ${hunk.newLines.length} lines (click to preview or roll back)`,
          ),
        },
      });
    } else if (hunk.kind === "modified") {
      const start = Math.min(Math.max(1, hunk.newStartLine), safeMaxLine);
      const end = Math.min(Math.max(start, hunk.newEndLine), safeMaxLine);
      items.push({
        range: new api.Range(start, 1, end, 1),
        options: {
          isWholeLine: true,
          linesDecorationsClassName: "cs-gutter-diff-modified",
          linesDecorationsTooltip: t(
            `修改 -${hunk.oldLines.length} / +${hunk.newLines.length} 行（点击预览或回滚）`,
            `Modified -${hunk.oldLines.length} / +${hunk.newLines.length} lines (click to preview or roll back)`,
          ),
        },
      });
    } else {
      const isTopDeletion = hunk.newEndLine <= 0;
      const anchor = getHunkAnchorLine(hunk, safeMaxLine);
      items.push({
        range: new api.Range(anchor, 1, anchor, 1),
        options: {
          isWholeLine: false,
          linesDecorationsClassName: isTopDeletion
            ? "cs-gutter-diff-deleted cs-gutter-diff-deleted-top"
            : "cs-gutter-diff-deleted",
          linesDecorationsTooltip: t(
            `删除 ${hunk.oldLines.length} 行（点击预览或回滚）`,
            `Deleted ${hunk.oldLines.length} lines (click to preview or roll back)`,
          ),
        },
      });
    }
  }

  return items;
}

/**
 * Computes the exact single edit `{ range, text }` needed to roll back `hunk` on `model`,
 * preserving `model.getEOL()` (`\n` vs `\r\n`) and BOF/EOF newline structure.
 */
export function buildRollbackHunkEdit(
  model: RollbackModelLike,
  hunk: GitDiffHunk,
): { range: RollbackRangeCoords; text: string } | null {
  const eol = model.getEOL();
  const { lines, hasTrailingNewline } = parseDocumentLines(model.getValue());
  const { newStartLine: start, newEndLine: end, oldLines, newLines } = hunk;
  // Never clamp a stale edit onto unrelated text.
  if (
    !Number.isInteger(start) ||
    start < 1 ||
    end !== start - 1 + newLines.length ||
    end > lines.length ||
    (oldLines.length === 0 && newLines.length === 0) ||
    newLines.some((line, i) => lines[start - 1 + i] !== line) ||
    (hunk.newHasTrailingNewline !== undefined &&
      (end !== lines.length || hunk.newHasTrailingNewline !== hasTrailingNewline))
  ) {
    return null;
  }

  if (end < lines.length) {
    // Include the separator before the following line, even for a single blank line.
    return {
      range: { startLineNumber: start, startColumn: 1, endLineNumber: end + 1, endColumn: 1 },
      text: oldLines.length ? oldLines.join(eol) + eol : "",
    };
  }

  // At EOF the separator before the changed block may itself need to be added
  // or removed. Start at the end of the last retained line (if there is one).
  const last = model.getLineCount();
  const trailing = hunk.oldHasTrailingNewline ?? hasTrailingNewline;
  const separator = start > 1 && oldLines.length > 0 ? eol : "";
  const terminator = trailing && (start > 1 || oldLines.length > 0) ? eol : "";
  return {
    range: {
      startLineNumber: Math.max(1, start - 1),
      startColumn: start > 1 ? model.getLineMaxColumn(start - 1) : 1,
      endLineNumber: last,
      endColumn: model.getLineMaxColumn(last),
    },
    text: separator + oldLines.join(eol) + terminator,
  };
}

/**
 * Restores `hunk.oldLines` into `model` via `editor.executeEdits("mistyberry.rollbackHunk", [...])`
 * wrapped in undo stops so `Ctrl+Z` cleanly undoes the rollback.
 */
export function rollbackHunk<TRange = Monaco.IRange>(
  api: RollbackMonacoApiLike<TRange>,
  editor: RollbackEditorLike<TRange>,
  model: RollbackModelLike,
  hunk: GitDiffHunk,
): boolean {
  const edit = buildRollbackHunkEdit(model, hunk);
  if (!edit) {
    return false;
  }
  const range = new api.Range(
    edit.range.startLineNumber,
    edit.range.startColumn,
    edit.range.endLineNumber,
    edit.range.endColumn,
  );
  editor.pushUndoStop?.();
  const applied = editor.executeEdits("mistyberry.rollbackHunk", [
    {
      range,
      text: edit.text,
      forceMoveMarkers: true,
    },
  ]);
  editor.pushUndoStop?.();
  return applied;
}

/**
 * Applies Rider-style Sticky Scroll configuration (`maxLineCount: 4`) to a Monaco editor instance.
 */
export function applyStickyScrollOption(
  editor: Pick<Monaco.editor.ICodeEditor, "updateOptions">,
  enabled: boolean,
): void {
  editor.updateOptions({
    stickyScroll: {
      enabled,
      maxLineCount: 4,
    },
  });
}

/**
 * Applies Inlay Hints visibility option to a Monaco editor instance.
 */
export function applyInlayHintsOption(
  editor: Pick<Monaco.editor.ICodeEditor, "updateOptions">,
  enabled: boolean,
): void {
  editor.updateOptions({
    inlayHints: {
      enabled: enabled ? "on" : "off",
    },
  });
}

function parseInlayTooltip(
  raw: unknown,
): string | { kind: "markdown" | "plaintext"; value: string } | undefined {
  if (typeof raw === "string") {
    return raw.length > 0 ? raw : undefined;
  }
  if (isRecord(raw) && typeof raw.value === "string" && raw.value.length > 0) {
    const kind = raw.kind === "markdown" ? "markdown" : "plaintext";
    return { kind, value: raw.value };
  }
  return undefined;
}

function parseInlayTextEdits(raw: unknown): ParsedInlayHintTextEdit[] | undefined {
  if (!Array.isArray(raw) || raw.length === 0) {
    return undefined;
  }
  const edits: ParsedInlayHintTextEdit[] = [];
  for (const item of raw) {
    if (!isRecord(item) || typeof item.newText !== "string" || !isRecord(item.range)) {
      continue;
    }
    const start = item.range.start;
    const end = item.range.end;
    if (
      !isRecord(start) ||
      !isRecord(end) ||
      typeof start.line !== "number" ||
      typeof start.character !== "number" ||
      typeof end.line !== "number" ||
      typeof end.character !== "number" ||
      ![start.line, start.character, end.line, end.character].every(Number.isFinite) ||
      end.line < start.line ||
      (start.line === end.line && end.character < start.character)
    ) {
      continue;
    }
    edits.push({
      range: {
        startLineNumber: Math.max(1, Math.floor(start.line) + 1),
        startColumn: Math.max(1, Math.floor(start.character) + 1),
        endLineNumber: Math.max(1, Math.floor(end.line) + 1),
        endColumn: Math.max(1, Math.floor(end.character) + 1),
      },
      text: item.newText,
    });
  }
  return edits.length > 0 ? edits : undefined;
}

/**
 * Parses an LSP `textDocument/inlayHint` response (`InlayHint[] | null`) into normalized 1-based hints.
 */
export function parseLspInlayHints(raw: unknown): ParsedInlayHint[] {
  if (!Array.isArray(raw)) {
    return [];
  }
  const hints: ParsedInlayHint[] = [];

  for (const entry of raw) {
    if (!isRecord(entry) || !isRecord(entry.position)) {
      continue;
    }
    const rawLine = entry.position.line;
    const rawChar = entry.position.character;
    if (
      typeof rawLine !== "number" ||
      typeof rawChar !== "number" ||
      !Number.isFinite(rawLine) ||
      !Number.isFinite(rawChar)
    ) {
      continue;
    }

    let parsedLabel: string | ParsedInlayHintLabelPart[] | null = null;
    if (typeof entry.label === "string") {
      if (entry.label.length === 0) {
        continue;
      }
      parsedLabel = entry.label;
    } else if (Array.isArray(entry.label)) {
      const parts: ParsedInlayHintLabelPart[] = [];
      for (const part of entry.label) {
        if (!isRecord(part)) {
          continue;
        }
        const text =
          typeof part.value === "string"
            ? part.value
            : typeof part.label === "string"
              ? part.label
              : null;
        if (text === null || text.length === 0) {
          continue;
        }
        const labelPart: ParsedInlayHintLabelPart = { label: text };
        const partTooltip = parseInlayTooltip(part.tooltip);
        if (partTooltip !== undefined) {
          labelPart.tooltip = partTooltip;
        }
        parts.push(labelPart);
      }
      if (parts.length === 0) {
        continue;
      }
      parsedLabel = parts;
    }

    if (parsedLabel === null) {
      continue;
    }

    const hint: ParsedInlayHint = {
      position: {
        lineNumber: Math.max(1, Math.floor(rawLine) + 1),
        column: Math.max(1, Math.floor(rawChar) + 1),
      },
      label: parsedLabel,
    };

    if (entry.kind === 1 || entry.kind === 2) {
      hint.kind = entry.kind;
    }
    const tooltip = parseInlayTooltip(entry.tooltip);
    if (tooltip !== undefined) {
      hint.tooltip = tooltip;
    }
    if (typeof entry.paddingLeft === "boolean") {
      hint.paddingLeft = entry.paddingLeft;
    }
    if (typeof entry.paddingRight === "boolean") {
      hint.paddingRight = entry.paddingRight;
    }
    const textEdits = parseInlayTextEdits(entry.textEdits);
    if (textEdits !== undefined) {
      hint.textEdits = textEdits;
    }

    hints.push(hint);
  }

  return hints;
}

function toMonacoMarkdownOrString(
  tooltip: string | { kind: "markdown" | "plaintext"; value: string } | undefined,
): string | Monaco.IMarkdownString | undefined {
  if (tooltip === undefined) {
    return undefined;
  }
  if (typeof tooltip === "string") {
    return tooltip;
  }
  if (tooltip.kind === "markdown") {
    return { value: tooltip.value, isTrusted: false };
  }
  return tooltip.value;
}

/**
 * Mask complete C# literals, including code inside interpolations. Each expression
 * gets its own brace counter so nested quotes, comments and chars cannot close
 * the outer string or change the surrounding class/namespace depth.
 */
function maskCSharpLiterals(source: string): string {
  type Frame =
    | { kind: "expression"; depth: number }
    | { kind: "string"; quote: string; verbatim: boolean; interpolated: boolean };
  const stack: Frame[] = [];
  const out = source.split("");
  const mask = (start: number, end: number) => {
    for (let i = start; i < end; i++) {
      if (source[i] !== "\n") out[i] = " ";
    }
  };

  let i = 0;
  while (i < source.length) {
    const start = i;
    const frame = stack.at(-1);
    const ch = source[i++]!;
    const next = source[i];
    if (frame?.kind === "string") {
      if (frame.verbatim && ch === '"' && next === '"') {
        i++;
      } else if (!frame.verbatim && ch === "\\" && next && next !== "\n") {
        i++;
      } else if (ch === frame.quote || (!frame.verbatim && ch === "\n")) {
        stack.pop();
      } else if (frame.interpolated && ch === "{") {
        if (next === "{") i++;
        else stack.push({ kind: "expression", depth: 1 });
      }
    } else if (ch === "/" && (next === "/" || next === "*")) {
      const single = next === "/";
      const end = source.indexOf(single ? "\n" : "*/", i + 1);
      i = end < 0 ? source.length : end + (single ? 0 : 2);
    } else if (source.startsWith('"""', start)) {
      while (source[i] === '"') i++;
      const quotes = source.slice(start, i);
      const end = source.indexOf(quotes, i);
      i = end < 0 ? source.length : end + quotes.length;
    } else if (ch === '"' || ch === "'") {
      const verbatim =
        ch === '"' && (source[start - 1] === "@" || source.startsWith('@$"', start - 2));
      const interpolated =
        ch === '"' && (source[start - 1] === "$" || source.startsWith('$@"', start - 2));
      stack.push({ kind: "string", quote: ch, verbatim, interpolated });
    } else if (frame?.kind === "expression") {
      if (ch === "{") frame.depth++;
      if (ch === "}" && --frame.depth === 0) stack.pop();
    } else {
      continue;
    }
    mask(start, i);
  }
  return out.join("");
}

function findCSharpTestAttribute(list: string): string | undefined {
  // Only top-level commas separate attributes. An argument named Test is not a test marker.
  const pattern =
    /^\s*(?:global::)?(?:[\w.]+\.)?(Fact|Theory|Test|TestCase|TestMethod)(?:Attribute)?\s*(?=[(,]|$)/;
  for (let start = 0; start < list.length; start++) {
    const match = pattern.exec(list.slice(start));
    if (match) return match[1];
    while (start < list.length && list[start] !== ",") {
      if (list[start] === "(") start = skipBalancedForward(list, start, "(", ")");
      start++;
    }
  }
  return undefined;
}

const CSHARP_MODIFIERS = new Set([
  "public",
  "private",
  "protected",
  "internal",
  "static",
  "virtual",
  "override",
  "sealed",
  "abstract",
  "async",
  "extern",
  "unsafe",
  "new",
  "partial",
  "readonly",
]);

const CSHARP_NON_METHOD_KEYWORDS = new Set([
  "class",
  "struct",
  "interface",
  "enum",
  "record",
  "namespace",
  "delegate",
  "event",
  "if",
  "for",
  "foreach",
  "while",
  "switch",
  "catch",
  "using",
  "lock",
  "return",
  "nameof",
  "typeof",
  "sizeof",
]);

function buildLineStartOffsets(text: string): number[] {
  const starts = [0];
  for (let i = 0; i < text.length; i++) {
    if (text.charCodeAt(i) === 10) {
      starts.push(i + 1);
    }
  }
  return starts;
}

function offsetToLineNumber(lineStarts: readonly number[], offset: number): number {
  let low = 0;
  let high = lineStarts.length - 1;
  while (low <= high) {
    const mid = (low + high) >>> 1;
    const start = lineStarts[mid]!;
    if (start <= offset) {
      low = mid + 1;
    } else {
      high = mid - 1;
    }
  }
  return Math.max(1, high + 1);
}

function skipBalancedForward(
  text: string,
  openIndex: number,
  openChar: string,
  closeChar: string,
): number {
  let depth = 0;
  for (let i = openIndex; i < text.length; i++) {
    const ch = text[i];
    if (ch === openChar) {
      depth++;
    } else if (ch === closeChar) {
      depth--;
      if (depth === 0) {
        return i;
      }
    }
  }
  return text.length - 1;
}

function skipBalancedBackward(
  text: string,
  closeIndex: number,
  openChar: string,
  closeChar: string,
): number {
  let depth = 0;
  for (let i = closeIndex; i >= 0; i--) {
    const ch = text[i];
    if (ch === closeChar) {
      depth++;
    } else if (ch === openChar) {
      depth--;
      if (depth === 0) {
        return i;
      }
    }
  }
  return 0;
}

function extractCSharpMethodBeforeParen(
  headerSlice: string,
  parenIndexInSlice: number,
): { name: string; nameOffsetInSlice: number } | null {
  let cursor = parenIndexInSlice - 1;
  while (cursor >= 0 && /\s/.test(headerSlice[cursor]!)) {
    cursor--;
  }
  if (cursor < 0) {
    return null;
  }

  // Generic test method e.g. RoundTrip<T>(T input)
  if (headerSlice[cursor] === ">") {
    cursor = skipBalancedBackward(headerSlice, cursor, "<", ">") - 1;
    while (cursor >= 0 && /\s/.test(headerSlice[cursor]!)) {
      cursor--;
    }
  }

  const end = cursor + 1;
  while (cursor >= 0 && /[@\w]/.test(headerSlice[cursor]!)) {
    cursor--;
  }
  const start = cursor + 1;
  if (start >= end) {
    return null;
  }
  const rawIdent = headerSlice.slice(start, end);
  const cleanIdent = rawIdent.startsWith("@") ? rawIdent.slice(1) : rawIdent;
  if (!cleanIdent || /^\d/.test(cleanIdent)) {
    return null;
  }
  if (CSHARP_MODIFIERS.has(cleanIdent) || CSHARP_NON_METHOD_KEYWORDS.has(cleanIdent)) {
    return null;
  }
  return { name: cleanIdent, nameOffsetInSlice: start };
}

function discoverCSharpUnitTests(sourceText: string): DiscoveredUnitTest[] {
  const normalized = sourceText.replace(/\r\n/g, "\n").replace(/\r/g, "\n");
  const stripped = maskCSharpLiterals(normalized);
  const lineStarts = buildLineStartOffsets(stripped);
  const tests: DiscoveredUnitTest[] = [];
  const seenIds = new Set<string>();

  let fileScopedNamespace: string | null = null;
  const blockScopes: Array<{ kind: "namespace" | "type"; name: string; depth: number }> = [];
  let braceDepth = 0;

  let pendingTestAttr: { attr: string; line: number } | null = null;
  const len = stripped.length;
  let i = 0;

  const currentNamespace = (): string | null => {
    const parts: string[] = [];
    if (fileScopedNamespace) {
      parts.push(fileScopedNamespace);
    }
    for (const s of blockScopes) {
      if (s.kind === "namespace" && s.name) {
        parts.push(s.name);
      }
    }
    return parts.length > 0 ? parts.join(".") : null;
  };

  const currentClassName = (): string | null => {
    const parts: string[] = [];
    for (const s of blockScopes) {
      if (s.kind === "type" && s.name) {
        parts.push(s.name);
      }
    }
    return parts.length > 0 ? parts.join(".") : null;
  };

  while (i < len) {
    const ch = stripped[i]!;

    if (/\s/.test(ch)) {
      i++;
      continue;
    }

    if (ch === "{") {
      pendingTestAttr = null;
      braceDepth++;
      i++;
      continue;
    }

    if (ch === "}") {
      while (blockScopes.length > 0 && blockScopes[blockScopes.length - 1]!.depth >= braceDepth) {
        blockScopes.pop();
      }
      braceDepth = Math.max(0, braceDepth - 1);
      pendingTestAttr = null;
      i++;
      continue;
    }

    // Attributes apply to declarations, not array expressions inside method bodies.
    if (braceDepth > blockScopes.length) {
      i++;
      continue;
    }
    if (ch === "[") {
      const closeBracket = skipBalancedForward(stripped, i, "[", "]");
      const attrContent = stripped.slice(i + 1, closeBracket);
      const name = findCSharpTestAttribute(attrContent);
      if (name && !pendingTestAttr) {
        const normalizedAttr = name === "TestCase" ? "Test" : name;
        pendingTestAttr = {
          attr: normalizedAttr,
          line: offsetToLineNumber(lineStarts, i),
        };
      }
      i = closeBracket + 1;
      continue;
    }

    // Check for namespace or type declaration keywords at word boundaries
    const rest = stripped.slice(i);
    const nsMatch = /^namespace\s+([A-Za-z_][\w.]*)\s*(;|(?=\{))/.exec(rest);
    if (nsMatch) {
      const nsName = nsMatch[1]!;
      const terminator = nsMatch[2]!;
      pendingTestAttr = null;
      if (terminator === ";") {
        fileScopedNamespace = nsName;
        i += nsMatch[0].length;
      } else {
        const openBraceIdx = i + nsMatch[0].length;
        braceDepth++;
        blockScopes.push({ kind: "namespace", name: nsName, depth: braceDepth });
        i = openBraceIdx + 1;
      }
      continue;
    }

    // Match class / struct / record declarations
    const typeMatch =
      /^(?:(?:public|private|protected|internal|static|sealed|abstract|partial|readonly|unsafe|new|file)\s+)*(?:record\s+(?:class\s+|struct\s+)?|class\s+|struct\s+)@?([A-Za-z_]\w*)/.exec(
        rest,
      );
    if (typeMatch) {
      const typeName = typeMatch[1]!;
      pendingTestAttr = null;
      let scan = i + typeMatch[0].length;
      while (scan < len && stripped[scan] !== "{" && stripped[scan] !== ";") {
        if (stripped[scan] === "(") {
          scan = skipBalancedForward(stripped, scan, "(", ")") + 1;
        } else if (stripped[scan] === "<") {
          scan = skipBalancedForward(stripped, scan, "<", ">") + 1;
        } else {
          scan++;
        }
      }
      if (scan < len && stripped[scan] === "{") {
        braceDepth++;
        blockScopes.push({ kind: "type", name: typeName, depth: braceDepth });
        i = scan + 1;
      } else {
        i = scan + 1;
      }
      continue;
    }

    // If we have a pending [Fact]/[Theory]/[Test]/[TestMethod], parse the method signature!
    if (pendingTestAttr) {
      const attrInfo = pendingTestAttr;
      let scan = i;
      let foundMethod = false;

      while (scan < len) {
        const c = stripped[scan]!;
        if (c === "[") {
          // Another attribute block between [Theory] and method declaration (e.g. [InlineData(...)])
          scan = skipBalancedForward(stripped, scan, "[", "]") + 1;
          i = scan;
          continue;
        }
        if (c === "{" || c === "}" || c === "=" || c === ";") {
          pendingTestAttr = null;
          i = c === ";" ? scan + 1 : scan;
          break;
        }
        if (c === "(") {
          const headerSlice = stripped.slice(i, scan);
          const extracted = extractCSharpMethodBeforeParen(headerSlice, headerSlice.length);
          if (!extracted) {
            // Could be a tuple return type like `public (int A, int B) MyTest()` -> skip balanced `(...)`
            scan = skipBalancedForward(stripped, scan, "(", ")") + 1;
            continue;
          }
          const methodAbsOffset = i + extracted.nameOffsetInSlice;
          const declarationLine = offsetToLineNumber(lineStarts, methodAbsOffset);
          const nsName = currentNamespace();
          const clsName = currentClassName();
          const fqnParts = [nsName, clsName, extracted.name].filter((part): part is string =>
            Boolean(part && part.length > 0),
          );
          const fullyQualifiedName = fqnParts.join(".");
          const id = `csharp:${fullyQualifiedName}:${declarationLine}`;
          if (!seenIds.has(id)) {
            seenIds.add(id);
            tests.push({
              id,
              framework: "csharp",
              attributeOrCall: attrInfo.attr,
              name: extracted.name,
              namespaceName: nsName,
              className: clsName,
              fullyQualifiedName,
              filter: fullyQualifiedName,
              attributeLine: attrInfo.line,
              declarationLine,
            });
          }
          pendingTestAttr = null;
          const afterParams = skipBalancedForward(stripped, scan, "(", ")") + 1;
          i = afterParams;
          foundMethod = true;
          break;
        }
        scan++;
      }

      if (!foundMethod && pendingTestAttr) break;
      continue;
    }

    // Advance past current statement token or identifier
    if (/[@\w]/.test(ch)) {
      while (i < len && /[@\w.]/.test(stripped[i]!)) {
        i++;
      }
      continue;
    }

    i++;
  }

  return tests;
}

function testCallInfo(
  call: CallExpression,
): { name: "describe" | "it" | "test"; isEach: boolean } | null {
  let callee = call.callee;
  let isEach = false;
  while (
    callee.type === "MemberExpression" &&
    !callee.computed &&
    callee.property.type === "Identifier" &&
    ["only", "concurrent"].includes(callee.property.name)
  ) {
    callee = callee.object;
  }
  if (callee.type === "CallExpression") {
    const each = callee.callee;
    if (
      each.type !== "MemberExpression" ||
      each.computed ||
      each.property.type !== "Identifier" ||
      each.property.name !== "each"
    )
      return null;
    isEach = true;
    callee = each.object;
  }
  while (
    callee.type === "MemberExpression" &&
    !callee.computed &&
    callee.property.type === "Identifier" &&
    ["only", "concurrent"].includes(callee.property.name)
  ) {
    callee = callee.object;
  }
  return callee.type === "Identifier" &&
    (callee.name === "describe" || callee.name === "it" || callee.name === "test")
    ? { name: callee.name, isEach }
    : null;
}

function discoverJsTsUnitTests(
  source: string,
  jsx: boolean,
  relativePath?: string,
): DiscoveredUnitTest[] {
  if (!/\b(?:it|test)\b/.test(source)) return [];
  const tests: DiscoveredUnitTest[] = [];
  let root: Node;
  try {
    // Let the JS grammar distinguish regexes (including character classes)
    // from division and comments, and scope suites to their callback bodies.
    root = parse(source, {
      sourceType: "unambiguous",
      errorRecovery: true,
      attachComment: false,
      plugins: ["decorators-legacy", "typescript", ...(jsx ? ["jsx" as const] : [])],
    }).program;
  } catch {
    // Incomplete syntax during typing can prevent parser recovery.
    return [];
  }

  // Traverse only parser nodes. Keep @babel/types type-only in the browser bundle.
  const callbacks = new Map<Node, { suites: string[]; parameterized: boolean }>();
  const pending: Array<{ node: Node; suites: string[]; parameterized: boolean }> = [
    { node: root, suites: [], parameterized: false },
  ];
  const isNode = (value: unknown): value is Node =>
    isRecord(value) && typeof value.type === "string";
  while (pending.length) {
    const item = pending.pop()!;
    const node = item.node;
    const scoped = callbacks.get(node);
    const suites = scoped?.suites ?? item.suites;
    const parameterized = scoped?.parameterized ?? item.parameterized;
    const children: unknown[] = Object.values(node);
    for (const child of children.reverse()) {
      if (Array.isArray(child)) {
        for (let i = child.length - 1; i >= 0; i--) {
          const entry: unknown = child[i];
          if (isNode(entry)) pending.push({ node: entry, suites, parameterized });
        }
      } else if (isNode(child)) {
        pending.push({ node: child, suites, parameterized });
      }
    }
    if (node.type !== "CallExpression" || !node.loc) continue;
    const call = testCallInfo(node);
    if (!call) continue;
    const arg = node.arguments[0];
    const title = (
      arg?.type === "StringLiteral"
        ? arg.value
        : arg?.type === "TemplateLiteral" && !arg.expressions.length
          ? arg.quasis[0]?.value.cooked
          : null
    )?.trim();
    if (!title) continue;
    const isParameterized = parameterized || call.isEach;
    if (call.name === "describe") {
      const callback = node.arguments[1];
      if (callback) {
        callbacks.set(callback, {
          suites: [...suites, title],
          parameterized: isParameterized,
        });
      }
      continue;
    }

    const line = node.loc.start.line;
    const fullyQualifiedName = [...suites, title].join(" ");
    const filePrefix = relativePath ? `${relativePath}:` : "";
    tests.push({
      id: `js:${filePrefix}${fullyQualifiedName}:${line}:${node.loc.start.column}`,
      framework: "js",
      attributeOrCall: call.name,
      name: title,
      namespaceName: null,
      className: suites.length ? suites.join(" > ") : null,
      fullyQualifiedName,
      filter: title,
      attributeLine: line,
      declarationLine: line,
      isParameterized,
    });
  }
  return tests;
}

/**
 * Discovers C# (`[Fact]`, `[Theory]`, `[Test]`, `[TestMethod]`) and TS/JS (`it(...)`, `test(...)`)
 * unit tests in `sourceText`, extracting C# `Namespace.Class.Method` filters accurately.
 */
export function discoverUnitTests(
  sourceText: string,
  languageId: string,
  relativePath?: string,
): DiscoveredUnitTest[] {
  if (!sourceText || countLogicalLinesBounded(sourceText, 25_001) > 25_000) {
    return [];
  }
  const lang = languageId.toLowerCase();
  const lowerPath = (relativePath ?? "").toLowerCase();

  if (lang === "csharp" || lang === "cs" || lowerPath.endsWith(".cs")) {
    return discoverCSharpUnitTests(sourceText);
  }

  if (
    lang === "typescript" ||
    lang === "javascript" ||
    lang === "typescriptreact" ||
    lang === "javascriptreact" ||
    /\.(?:[cm]?[jt]sx?)$/.test(lowerPath)
  ) {
    return discoverJsTsUnitTests(
      sourceText,
      lang.endsWith("react") || lang === "javascript" || lowerPath.endsWith("x"),
      relativePath,
    );
  }

  return [];
}

/**
 * Injects dual-theme CSS rules for Monaco gutter diff markers and unit test status badges once per document.
 */
export function ensureEditorEnhancementsStyles(): void {
  if (typeof document === "undefined" || !document.head) {
    return;
  }
  if (document.getElementById(ENHANCEMENTS_STYLE_ELEMENT_ID)) {
    return;
  }
  const styleEl = document.createElement("style");
  styleEl.id = ENHANCEMENTS_STYLE_ELEMENT_ID;
  styleEl.textContent = `
.monaco-editor .lines-content ~ .margin .cs-gutter-diff-added,
.monaco-editor .margin-view-overlays .cs-gutter-diff-added {
  border-left: 3px solid var(--success);
  margin-left: 2px;
  cursor: pointer;
  pointer-events: auto;
  transition: filter var(--motion-fast) var(--motion-ease-standard);
}
.monaco-editor .margin-view-overlays .cs-gutter-diff-added:hover {
  border-left-width: 5px;
  filter: brightness(1.1);
}
.monaco-editor .margin-view-overlays .cs-gutter-diff-modified {
  border-left: 3px solid var(--info);
  margin-left: 2px;
  cursor: pointer;
  pointer-events: auto;
  transition: filter var(--motion-fast) var(--motion-ease-standard);
}
.monaco-editor .margin-view-overlays .cs-gutter-diff-modified:hover {
  border-left-width: 5px;
  filter: brightness(1.1);
}
.monaco-editor .margin-view-overlays .cs-gutter-diff-deleted {
  cursor: pointer;
  pointer-events: none;
}
.monaco-editor .margin-view-overlays .cs-gutter-diff-deleted::after {
  content: "";
  position: absolute;
  left: 2px;
  bottom: -4px;
  width: 0;
  height: 0;
  border-top: 5px solid transparent;
  border-bottom: 5px solid transparent;
  border-left: 7px solid var(--danger);
  pointer-events: auto;
}
.monaco-editor .margin-view-overlays .cs-gutter-diff-deleted.cs-gutter-diff-deleted-top::after {
  bottom: auto;
  top: -4px;
}
.monaco-editor .glyph-margin-widgets .cs-unit-test-glyph {
  display: flex !important;
  align-items: center;
  justify-content: center;
  font-size: 10px;
  line-height: 1;
  font-weight: 700;
  pointer-events: none;
  user-select: none;
}
.monaco-editor .glyph-margin-widgets .cs-unit-test-glyph-idle::before {
  content: "▶";
  color: var(--success);
  opacity: 0.85;
}
.monaco-editor .glyph-margin-widgets .cs-unit-test-glyph-running::before {
  content: "⏳";
  color: var(--warning);
}
.monaco-editor .glyph-margin-widgets .cs-unit-test-glyph-passed::before {
  content: "✓";
  color: var(--success);
}
.monaco-editor .glyph-margin-widgets .cs-unit-test-glyph-failed::before {
  content: "✗";
  color: var(--danger);
}
`;
  document.head.appendChild(styleEl);
}

let nextEnhancementInstanceId = 1;

function formatUnitTestCodeLensTitle(status: UnitTestRunStatus): string {
  switch (status) {
    case "running":
      return t("⏳ 测试运行中…", "⏳ Running test…");
    case "passed":
      return t("✓ 通过 · ▶ 重新运行", "✓ Passed · ▶ Run again");
    case "failed":
      return t("✗ 失败 · ▶ 重新运行", "✗ Failed · ▶ Run again");
    default:
      return t("▶ 运行单测", "▶ Run test");
  }
}

function inferTestRunOutcome(result: unknown): "passed" | "failed" {
  if (result === false) {
    return "failed";
  }
  if (isRecord(result)) {
    if (result.total === 0) return "failed";
    if (result.succeeded === false || result.success === false || result.failed === true) {
      return "failed";
    }
    if (typeof result.failed === "number" && result.failed > 0) {
      return "failed";
    }
    if (typeof result.exitCode === "number" && result.exitCode !== 0) {
      return "failed";
    }
  }
  return "passed";
}

function computeLineViewportAnchor(
  editor: Monaco.editor.ICodeEditor,
  lineNumber: number,
  fallbackPos?: { x: number; y: number },
): { x: number; y: number; lineNumber: number } {
  const domNode = editor.getDomNode();
  if (domNode) {
    const rect = domNode.getBoundingClientRect();
    const scrolled = editor.getScrolledVisiblePosition({ lineNumber, column: 1 });
    if (scrolled) {
      return {
        x: Math.round(rect.left + Math.max(44, scrolled.left)),
        y: Math.round(rect.top + scrolled.top + scrolled.height + 4),
        lineNumber,
      };
    }
    if (fallbackPos) {
      return { x: fallbackPos.x, y: fallbackPos.y, lineNumber };
    }
    return {
      x: Math.round(rect.left + 56),
      y: Math.round(rect.top + 48),
      lineNumber,
    };
  }
  return {
    x: fallbackPos?.x ?? 80,
    y: fallbackPos?.y ?? 80,
    lineNumber,
  };
}

/**
 * Binds Phase C Rider editor enhancements to a standalone Monaco editor:
 * 1. Gutter Diff Markers (`cs-gutter-diff-added` / `modified` / `deleted`) + Click to Preview & Rollback Hunk
 * 2. Sticky Scroll option sync (`maxLineCount: 4`)
 * 3. LSP `textDocument/inlayHint` provider for parameter names & inferred types
 * 4. Unit Test `[Fact]`/`[Theory]`/`test()` CodeLens `▶ 运行单测` + non-colliding gutter status badges
 */
export function bindEditorEnhancements(
  api: typeof Monaco,
  editor: Monaco.editor.IStandaloneCodeEditor,
  options: BindEditorEnhancementsOptions,
): EditorEnhancementsController {
  ensureEditorEnhancementsStyles();

  const instanceId = nextEnhancementInstanceId++;
  const runUnitTestCommandId = `mistyberry.editorEnhancements.runUnitTest.${instanceId}`;
  const debounceMs = options.editDebounceMs ?? 180;

  const maxHeadEntries = 64;
  const headCache = new Map<
    string,
    { path: string; request: Promise<GitHeadContentResponse | null> }
  >();
  const unitTestStatuses = new Map<string, UnitTestRunStatus>();
  let cachedUnitTestScan: {
    model: Monaco.editor.ITextModel;
    path: string;
    language: string;
    versionId: number;
    tests: DiscoveredUnitTest[];
  } | null = null;

  const gutterDiffDecorations = editor.createDecorationsCollection();
  const unitTestDecorations = editor.createDecorationsCollection();
  const inlayHintsEmitter = new api.Emitter<void>();
  const codeLensEmitter = new api.Emitter<Monaco.languages.CodeLensProvider>();

  let activeDiff: {
    model: Monaco.editor.ITextModel;
    version: number;
    key: string;
    head: GitHeadContentResponse;
  } | null = null;
  const contextKey = (ctx: ActiveTabEnhancementContext) =>
    JSON.stringify([ctx.workspaceId, ctx.rootPath, ctx.relativePath]);
  let currentHunks: GitDiffHunk[] = [];
  let currentUnitTests: DiscoveredUnitTest[] = [];
  let lastOpenedHunkIndex = -1;
  let refreshSeq = 0;
  let editTimer: ReturnType<typeof setTimeout> | null = null;
  let modelContentSub: Monaco.IDisposable | null = null;
  let disposed = false;

  const isStickyScrollEnabled = (): boolean =>
    options.stickyScrollEnabled ? options.stickyScrollEnabled() : true;
  const isInlayHintsEnabled = (): boolean =>
    options.inlayHintsEnabled ? options.inlayHintsEnabled() : true;
  const isUnitTestGutterEnabled = (): boolean =>
    options.unitTestGutterEnabled ? options.unitTestGutterEnabled() : true;

  const pendingHints = new Set<() => void>();
  const cancelHints = () => {
    for (const cancel of pendingHints) cancel();
    pendingHints.clear();
  };
  let stickyEnabled: boolean | undefined;
  let prevInlayEnabled: boolean | undefined;
  let prevInlayBridge: LspInlayBridgeLike | undefined;
  let prevUnitTestEnabled = isUnitTestGutterEnabled();

  const syncSticky = (top: number) => {
    // Monaco 0.52 can reuse stale folding ranges at the top of short files.
    const enabled = isStickyScrollEnabled() && top > 0;
    if (enabled !== stickyEnabled) {
      stickyEnabled = enabled;
      applyStickyScrollOption(editor, enabled);
    }
  };

  const syncPreferences = (refreshLenses = false): void => {
    if (disposed) return;
    syncSticky(editor.getScrollTop());
    const inlay = isInlayHintsEnabled();
    const model = editor.getModel();
    const bridge = inlay && model ? options.resolveModelContext?.(model)?.bridge : undefined;
    const readyBridge = bridge?.currentState === "ready" ? bridge : undefined;
    if (inlay !== prevInlayEnabled || readyBridge !== prevInlayBridge) {
      cancelHints();
      if (inlay !== prevInlayEnabled) applyInlayHintsOption(editor, inlay);
      prevInlayEnabled = inlay;
      prevInlayBridge = readyBridge;
      inlayHintsEmitter.fire();
    }

    const unitTestOn = isUnitTestGutterEnabled();
    if (refreshLenses || unitTestOn !== prevUnitTestEnabled) {
      prevUnitTestEnabled = unitTestOn;
      codeLensEmitter.fire(unitTestCodeLensProvider);
    }
    syncUnitTestDecorations();
  };

  const scanTestsForModel = (
    model: Monaco.editor.ITextModel,
    ctx: ActiveTabEnhancementContext,
  ): DiscoveredUnitTest[] => {
    const path = contextKey(ctx);
    const versionId = model.getVersionId();
    const language = model.getLanguageId();
    if (
      cachedUnitTestScan?.model === model &&
      cachedUnitTestScan.path === path &&
      cachedUnitTestScan.language === language &&
      cachedUnitTestScan.versionId === versionId
    ) {
      return cachedUnitTestScan.tests;
    }
    const tests = discoverUnitTests(model.getValue(), language, ctx.relativePath);
    cachedUnitTestScan = { model, path, language, versionId, tests };
    return tests;
  };

  const statusPriority: Record<UnitTestRunStatus, number> = {
    idle: 0,
    passed: 1,
    failed: 2,
    running: 3,
  };

  const syncUnitTestDecorations = (): void => {
    if (disposed) {
      return;
    }
    const model = editor.getModel();
    const ctx = options.getActiveContext();
    if (!model || model.isDisposed() || !ctx || !isUnitTestGutterEnabled()) {
      currentUnitTests = [];
      unitTestDecorations.clear();
      return;
    }

    const tests = scanTestsForModel(model, ctx);
    currentUnitTests = tests;
    if (tests.length === 0) {
      unitTestDecorations.clear();
      return;
    }

    const breakpoints = new Set(options.getActiveBreakpointLines?.());
    const lineCount = Math.max(1, model.getLineCount());
    const decorations: Monaco.editor.IModelDeltaDecoration[] = [];
    const key = contextKey(ctx);
    // Monaco has one shared glyph lane. Keep every CodeLens but show only the
    // most relevant status per line, giving DAP breakpoints precedence.
    const badges = new Map<number, { test: DiscoveredUnitTest; status: UnitTestRunStatus }>();
    for (const test of tests) {
      const line = Math.min(Math.max(1, test.declarationLine), lineCount);
      if (breakpoints.has(line)) continue;
      const status = unitTestStatuses.get(key + test.id) ?? "idle";
      const existing = badges.get(line);
      if (!existing || statusPriority[status] > statusPriority[existing.status]) {
        badges.set(line, { test, status });
      }
    }
    for (const [line, { test, status }] of badges) {
      const statusText =
        status === "running"
          ? t("运行中", "Running")
          : status === "passed"
            ? t("上次运行通过", "Passed")
            : status === "failed"
              ? t("上次运行失败", "Failed")
              : t("就绪", "Ready");
      decorations.push({
        range: new api.Range(line, 1, line, 1),
        options: {
          isWholeLine: false,
          glyphMarginClassName: `cs-unit-test-glyph cs-unit-test-glyph-${status}`,
          glyphMarginHoverMessage: {
            value: t(
              `单元测试 ${test.fullyQualifiedName} (${statusText}) · 点击代码上方 **▶ 运行单测** 执行`,
              `Test ${test.fullyQualifiedName} (${statusText}) · Use **▶ Run test** above the code`,
            ),
          },
        },
      });
    }

    unitTestDecorations.set(decorations);
  };

  const clearDiff = (): void => {
    activeDiff = null;
    currentHunks = [];
    gutterDiffDecorations.clear();
    if (lastOpenedHunkIndex >= 0) options.onCloseHunkPopover?.();
    lastOpenedHunkIndex = -1;
  };

  const recomputeDiffFromHead = (
    model: Monaco.editor.ITextModel,
    key: string,
    head: GitHeadContentResponse | null,
  ): void => {
    const version = model.getVersionId();
    if (
      activeDiff?.model === model &&
      activeDiff.version === version &&
      activeDiff.key === key &&
      activeDiff.head === head
    )
      return;
    clearDiff();
    if (!head?.isGitRepository || head.isTooLarge) return;
    activeDiff = { model, version, key, head };
    currentHunks = computeGitHunks(head.content, model.getValue(), {
      existsInHead: head.existsInHead,
    });
    if (currentHunks.length) {
      gutterDiffDecorations.set(
        buildGutterDiffDecorations(api, currentHunks, model.getLineCount()),
      );
    }
  };

  const refresh = async (refreshOpts?: { reloadHead?: boolean }): Promise<void> => {
    if (disposed) return;
    const seq = ++refreshSeq;
    const model = editor.getModel();
    const ctx = options.getActiveContext();
    syncPreferences(true);

    if (!model || model.isDisposed() || !ctx || !options.fetchHeadContent) {
      clearDiff();
      return;
    }
    const key = contextKey(ctx);
    if (activeDiff?.key !== key || refreshOpts?.reloadHead) clearDiff();

    // Cache the promise itself. A superseded fetch must never overwrite a reload.
    let request = headCache.get(key)?.request;
    if (!request || refreshOpts?.reloadHead) {
      const fetch = options.fetchHeadContent;
      const snapshot = { ...ctx };
      request = Promise.resolve()
        .then(() => fetch(snapshot))
        .catch(() => null);
    }
    headCache.delete(key);
    headCache.set(key, { path: ctx.relativePath, request });
    if (headCache.size > maxHeadEntries) headCache.delete(headCache.keys().next().value!);
    const head = await request;
    if (disposed || headCache.get(key)?.request !== request) return;
    if (!head) headCache.delete(key);
    if (seq !== refreshSeq || editor.getModel() !== model || model.isDisposed()) return;
    const latest = options.getActiveContext();
    if (latest && contextKey(latest) === key) recomputeDiffFromHead(model, key, head);
  };

  const cancelRefreshTimer = () => {
    if (editTimer !== null) clearTimeout(editTimer);
    editTimer = null;
  };

  const bindActiveModelListener = (): void => {
    modelContentSub?.dispose();
    modelContentSub = null;
    cancelRefreshTimer();
    cancelHints();
    clearDiff();
    cachedUnitTestScan = null;
    const model = editor.getModel();
    if (model && !model.isDisposed()) {
      modelContentSub = model.onDidChangeContent(() => {
        cancelHints();
        clearDiff();
        cancelRefreshTimer();
        editTimer = setTimeout(() => {
          editTimer = null;
          void refresh();
        }, debounceMs);
      });
    }
    void refresh();
  };

  const openPopoverForHunkIndex = (
    index: number,
    fallbackClickPos?: { x: number; y: number },
    clickedLine?: number,
  ): GitDiffHunk | null => {
    const hunk = currentHunks[index];
    const model = editor.getModel();
    const ctx = options.getActiveContext();
    if (
      disposed ||
      !hunk ||
      !model ||
      model.isDisposed() ||
      !ctx ||
      activeDiff?.key !== contextKey(ctx)
    ) {
      return null;
    }
    lastOpenedHunkIndex = index;
    const targetLine = clickedLine ?? getHunkAnchorLine(hunk, model.getLineCount());
    const anchor = computeLineViewportAnchor(editor, targetLine, fallbackClickPos);
    options.onOpenHunkPopover?.({
      hunk,
      hunkIndex: index,
      totalHunks: currentHunks.length,
      anchor,
      readOnly: Boolean(ctx.readOnly),
    });
    return hunk;
  };

  const navigateHunk = (direction: "prev" | "next", openPopover = true): GitDiffHunk | null => {
    const total = currentHunks.length;
    if (disposed || total === 0) return null;
    const model = editor.getModel();
    const ctx = options.getActiveContext();
    if (!model || model.isDisposed() || !ctx || activeDiff?.key !== contextKey(ctx)) {
      return null;
    }

    let nextIndex = 0;
    if (lastOpenedHunkIndex >= 0 && lastOpenedHunkIndex < total) {
      nextIndex =
        direction === "next"
          ? (lastOpenedHunkIndex + 1) % total
          : (lastOpenedHunkIndex - 1 + total) % total;
    } else {
      const cursorLine = editor.getPosition()?.lineNumber ?? 1;
      if (direction === "next") {
        const found = currentHunks.findIndex(
          (h) => getHunkAnchorLine(h, model.getLineCount()) > cursorLine,
        );
        nextIndex = found >= 0 ? found : 0;
      } else {
        let found = -1;
        for (let i = total - 1; i >= 0; i--) {
          if (getHunkAnchorLine(currentHunks[i]!, model.getLineCount()) < cursorLine) {
            found = i;
            break;
          }
        }
        nextIndex = found >= 0 ? found : total - 1;
      }
    }

    const targetHunk = currentHunks[nextIndex]!;
    const anchorLine = getHunkAnchorLine(targetHunk, model.getLineCount());
    editor.revealLineInCenterIfOutsideViewport(anchorLine);
    editor.setPosition({ lineNumber: anchorLine, column: 1 });

    if (openPopover) {
      return openPopoverForHunkIndex(nextIndex);
    }
    lastOpenedHunkIndex = nextIndex;
    return targetHunk;
  };

  const rollbackActiveHunk = (hunk: GitDiffHunk): boolean => {
    if (disposed) return false;
    const model = editor.getModel();
    const ctx = options.getActiveContext();
    const diff = activeDiff;
    if (
      !model ||
      model.isDisposed() ||
      !ctx ||
      ctx.readOnly ||
      !diff ||
      diff.model !== model ||
      diff.version !== model.getVersionId() ||
      diff.key !== contextKey(ctx) ||
      !currentHunks.includes(toRaw(hunk))
    ) {
      return false;
    }
    if (!rollbackHunk(api, editor, model, hunk)) return false;
    cancelRefreshTimer();
    recomputeDiffFromHead(model, diff.key, diff.head);
    syncUnitTestDecorations();
    codeLensEmitter.fire(unitTestCodeLensProvider);
    editor.focus();
    return true;
  };

  const setUnitTestStatus = (
    testId: string,
    status: UnitTestRunStatus,
    ctx: ActiveTabEnhancementContext | null,
  ): void => {
    if (disposed || !ctx) return;
    unitTestStatuses.set(contextKey(ctx) + testId, status);
    syncUnitTestDecorations();
    codeLensEmitter.fire(unitTestCodeLensProvider);
  };

  function getUnitTestStatus(testId: string): UnitTestRunStatus {
    const ctx = options.getActiveContext();
    return (ctx && unitTestStatuses.get(contextKey(ctx) + testId)) ?? "idle";
  }

  const commandDisposable = api.editor.registerCommand(
    runUnitTestCommandId,
    (_accessor: unknown, ...args: unknown[]) => {
      const run = options.onRunUnitTest;
      if (disposed || !isUnitTestGutterEnabled() || !run) return;
      const model = editor.getModel();
      const ctx = options.getActiveContext();
      if (!ctx || !model || model.isDisposed()) return;
      const test = scanTestsForModel(model, ctx).find((item) => item === args[0]);
      if (!test || getUnitTestStatus(test.id) === "running") return;
      const snapshot = { ...ctx };
      setUnitTestStatus(test.id, "running", snapshot);
      return Promise.resolve()
        .then(() => run(test, snapshot))
        .then(
          (result) => setUnitTestStatus(test.id, inferTestRunOutcome(result), snapshot),
          () => setUnitTestStatus(test.id, "failed", snapshot),
        );
    },
  );

  const unitTestCodeLensProvider: Monaco.languages.CodeLensProvider = {
    onDidChange: codeLensEmitter.event,
    provideCodeLenses(model, token) {
      if (disposed || !isUnitTestGutterEnabled() || token.isCancellationRequested) {
        return { lenses: [], dispose: () => {} };
      }
      const ctx = options.getActiveContext();
      if (model !== editor.getModel() || model.isDisposed() || !ctx) return undefined;
      const tests = scanTestsForModel(model, ctx);
      if (tests.length === 0) {
        return { lenses: [], dispose: () => {} };
      }

      const maxLine = Math.max(1, model.getLineCount());
      const key = contextKey(ctx);
      const lenses: Monaco.languages.CodeLens[] = tests.map((test) => {
        const line = Math.min(Math.max(1, test.attributeLine), maxLine);
        const status = unitTestStatuses.get(key + test.id) ?? "idle";
        return {
          range: new api.Range(line, 1, line, 1),
          id: `mistyberry-test-lens:${test.id}`,
          command: {
            id: runUnitTestCommandId,
            title: formatUnitTestCodeLensTitle(status),
            tooltip: t(
              `运行单元测试 ${test.fullyQualifiedName}`,
              `Run test ${test.fullyQualifiedName}`,
            ),
            arguments: [test],
          },
        };
      });

      return {
        lenses,
        dispose: () => {},
      };
    },
  };

  const codeLensDisposable = api.languages.registerCodeLensProvider(
    ["csharp", "typescript", "javascript", "typescriptreact", "javascriptreact"],
    unitTestCodeLensProvider,
  );

  function clampRange(model: Monaco.editor.ITextModel, range: Monaco.IRange): Monaco.Range {
    const clamp = (value: number, max: number) =>
      Math.max(1, Math.min(Math.floor(value) || 1, max));
    const first = clamp(range.startLineNumber, model.getLineCount());
    const last = clamp(range.endLineNumber, model.getLineCount());
    return new api.Range(
      first,
      clamp(range.startColumn, model.getLineMaxColumn(first)),
      last,
      clamp(range.endColumn, model.getLineMaxColumn(last)),
    );
  }

  const inlayProviderDisposable = api.languages.registerInlayHintsProvider("*", {
    displayName: "MistyBerry LSP Inlay Hints",
    onDidChangeInlayHints: inlayHintsEmitter.event,
    async provideInlayHints(model, range, token) {
      if (disposed || !isInlayHintsEnabled() || token.isCancellationRequested) {
        return { hints: [], dispose: () => {} };
      }
      if (model !== editor.getModel() || model.isDisposed()) return undefined;
      const resolved = options.resolveModelContext?.(model);
      const bridge = resolved?.bridge;
      if (!resolved || !bridge || bridge.currentState !== "ready") return undefined;

      const version = model.getVersionId();
      const uri = toFileUri(resolved.rootPath, resolved.relativePath);
      const bounded = clampRange(model, range);
      const lspRange = {
        start: { line: bounded.startLineNumber - 1, character: bounded.startColumn - 1 },
        end: { line: bounded.endLineNumber - 1, character: bounded.endColumn - 1 },
      };

      // The bridge has no transport cancellation API. Release Monaco promptly
      // on cancellation, model changes, preference changes or disposal.
      let cancel!: () => void;
      const cancelled = new Promise<null>((resolve) => {
        cancel = () => resolve(null);
      });
      pendingHints.add(cancel);
      const subscription = token.onCancellationRequested?.(cancel);
      let rawResult: unknown;
      try {
        rawResult = await Promise.race([
          cancelled,
          bridge.sendCustomRequest("textDocument/inlayHint", {
            textDocument: { uri },
            range: lspRange,
          }),
        ]);
      } catch {
        return { hints: [], dispose: () => {} };
      } finally {
        subscription?.dispose();
        pendingHints.delete(cancel);
      }

      if (
        !rawResult ||
        disposed ||
        token.isCancellationRequested ||
        !isInlayHintsEnabled() ||
        model.isDisposed() ||
        model !== editor.getModel() ||
        version !== model.getVersionId() ||
        bridge.currentState !== "ready"
      ) {
        return { hints: [], dispose: () => {} };
      }

      const latest = options.resolveModelContext?.(model);
      if (
        !latest ||
        latest.bridge !== bridge ||
        toFileUri(latest.rootPath, latest.relativePath) !== uri
      ) {
        return { hints: [], dispose: () => {} };
      }

      const parsed = parseLspInlayHints(rawResult);
      if (parsed.length === 0) {
        return { hints: [], dispose: () => {} };
      }

      const maxLine = Math.max(1, model.getLineCount());
      const hints: Monaco.languages.InlayHint[] = parsed.map((item) => {
        const lineNumber = Math.min(Math.max(1, item.position.lineNumber), maxLine);
        const column = Math.min(
          Math.max(1, item.position.column),
          model.getLineMaxColumn(lineNumber),
        );
        const label: string | Monaco.languages.InlayHintLabelPart[] =
          typeof item.label === "string"
            ? item.label
            : item.label.map((part) => ({
                label: part.label,
                tooltip: toMonacoMarkdownOrString(part.tooltip),
              }));

        const monacoHint: Monaco.languages.InlayHint = {
          position: { lineNumber, column },
          label,
          tooltip: toMonacoMarkdownOrString(item.tooltip),
          kind:
            item.kind === 1
              ? api.languages.InlayHintKind.Type
              : item.kind === 2
                ? api.languages.InlayHintKind.Parameter
                : undefined,
          paddingLeft: item.paddingLeft,
          paddingRight: item.paddingRight,
          textEdits: item.textEdits?.map((ed) => ({
            range: clampRange(model, ed.range),
            text: ed.text,
          })),
        };
        return monacoHint;
      });

      return {
        hints,
        dispose: () => {},
      };
    },
  });

  const scrollSub = editor.onDidScrollChange((ev) => {
    if (!ev.scrollTopChanged || disposed) {
      return;
    }
    syncSticky(ev.scrollTop);
  });

  const mouseDownSub = editor.onMouseDown((event) => {
    if (
      disposed ||
      event.event.rightButton ||
      event.event.middleButton ||
      currentHunks.length === 0
    ) {
      return;
    }
    if (
      event.target.type !== api.editor.MouseTargetType.GUTTER_LINE_DECORATIONS ||
      !event.target.position
    ) {
      return;
    }
    const model = editor.getModel();
    const line = event.target.position.lineNumber;
    // BOF and EOF deletions can share the first (and only) surviving line.
    // When Monaco exposes the marker element, distinguish the two triangles.
    const marker = event.event.target?.classList;
    const deletion = marker?.contains("cs-gutter-diff-deleted")
      ? currentHunks.findIndex(
          (hunk) =>
            hunk.kind === "deleted" &&
            getHunkAnchorLine(hunk) === line &&
            (hunk.newEndLine === 0) === marker.contains("cs-gutter-diff-deleted-top"),
        )
      : -1;
    const index =
      deletion >= 0 ? deletion : findHunkAtLine(currentHunks, line, model?.getLineCount())?.index;
    if (index === undefined) return;
    const click = event.event.browserEvent;
    openPopoverForHunkIndex(
      index,
      { x: click?.clientX ?? event.event.posx, y: click?.clientY ?? event.event.posy },
      line,
    );
  });

  const modelSwitchSub = editor.onDidChangeModel(bindActiveModelListener);
  const languageSub = editor.onDidChangeModelLanguage?.(bindActiveModelListener);
  bindActiveModelListener();

  return {
    refresh,
    invalidateHeadCache(relativePath?: string) {
      for (const [key, entry] of headCache) {
        if (!relativePath || entry.path === relativePath) {
          headCache.delete(key);
          if (activeDiff?.key === key) clearDiff();
        }
      }
    },
    syncPreferences: () => syncPreferences(),
    navigateHunk,
    rollbackActiveHunk,
    setUnitTestStatus: (testId, status) =>
      setUnitTestStatus(testId, status, options.getActiveContext()),
    getUnitTestStatus,
    getCurrentHunks: () => currentHunks,
    getCurrentUnitTests: () => currentUnitTests,
    dispose() {
      if (disposed) {
        return;
      }
      disposed = true;
      cancelRefreshTimer();
      cancelHints();
      modelContentSub?.dispose();
      modelSwitchSub.dispose();
      languageSub?.dispose();
      mouseDownSub.dispose();
      scrollSub.dispose();
      inlayProviderDisposable.dispose();
      codeLensDisposable.dispose();
      commandDisposable.dispose();
      inlayHintsEmitter.dispose();
      codeLensEmitter.dispose();
      clearDiff();
      unitTestDecorations.clear();
      currentUnitTests = [];
      cachedUnitTestScan = null;
      headCache.clear();
      unitTestStatuses.clear();
    },
  };
}
