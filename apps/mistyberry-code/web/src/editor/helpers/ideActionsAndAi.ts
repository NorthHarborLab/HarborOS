import type { createDesktopClient } from "@mistyberry/desktop-sdk";
import type * as Monaco from "monaco-editor";
import {
  fromFileUri,
  normalizeWorkspaceEdit,
  toFileUri,
  type LspBridgeState,
  type LspRange,
  type LspTextEdit,
  type LspWorkspaceEdit,
} from "./lspClient";

export interface LspRequestAdapter {
  readonly currentState: LspBridgeState;
  requestRename(
    relativePath: string,
    line: number,
    character: number,
    newName: string,
  ): Promise<LspWorkspaceEdit | null>;
  sendCustomRequest(method: string, params: unknown): Promise<unknown>;
}

export interface WorkspaceFileTextEdits {
  version?: number | null;
  relativePath: string;
  edits: LspTextEdit[];
}

export interface ParsedLspCommand {
  title: string;
  command: string;
  arguments: unknown[];
}

export interface ParsedLspCodeAction {
  title: string;
  kind?: string;
  isPreferred: boolean;
  disabledReason?: string;
  edits: WorkspaceFileTextEdits[];
  command?: ParsedLspCommand;
  diagnosticMessages: string[];
}

export interface WorkspaceDiskFileSnapshot {
  content: string;
  etag?: string | null;
  lineEnding?: "lf" | "crlf" | null;
  isBinary?: boolean;
  isTooLarge?: boolean;
  readOnly?: boolean;
}

export interface WorkspaceDiskWriteInput {
  rootPath: string;
  relativePath: string;
  content: string;
  expectedEtag?: string | null;
  lineEnding?: "lf" | "crlf" | null;
}

export interface ApplyWorkspaceEditsContext {
  canApply?: () => boolean;
  rootPath: string;
  activeEditor?: Pick<
    Monaco.editor.ICodeEditor,
    "getModel" | "pushUndoStop" | "executeEdits"
  > | null;
  inspectOpenTab?: (
    relativePath: string,
    rootPath: string,
  ) => {
    model: Monaco.editor.ITextModel | null;
    readOnly?: boolean;
    conflict?: boolean;
    saving?: boolean;
    isBinary?: boolean;
    isTooLarge?: boolean;
  } | null;
  findOpenModel?: (
    relativePath: string,
    rootPath: string,
  ) => Monaco.editor.ITextModel | null | undefined;
  readFile?: (rootPath: string, relativePath: string) => Promise<WorkspaceDiskFileSnapshot>;
  writeFile?: (input: WorkspaceDiskWriteInput) => Promise<unknown>;
  onDiskFilesModified?: (modifiedRelativePaths: string[]) => void;
}

export interface ApplyWorkspaceEditsSummary {
  filesModified: number;
  editsApplied: number;
  modifiedPaths: string[];
  openFilesModified: string[];
  diskFilesModified: string[];
}

export type AiCodeActionKind =
  | "fix-diagnostic"
  | "explain-diagnostic"
  | "generate-doc-comment"
  | "generate-unit-test"
  | "refactor-selection"
  | "explain-selection";

export type AiCodeActionMode = "replace" | "insert" | "explain";

export interface AiDiagnosticSummary {
  severity: "error" | "warning";
  code?: string;
  source?: string;
  message: string;
  startLineNumber: number;
  startColumn: number;
  endLineNumber: number;
  endColumn: number;
}

export type DetectedDeclarationKind =
  | "class"
  | "struct"
  | "interface"
  | "record"
  | "enum"
  | "delegate"
  | "constructor"
  | "method"
  | "property"
  | "field"
  | "function"
  | "type";

export interface DetectedDeclaration {
  languageGroup: "csharp" | "ts-js" | "python";
  kind: DetectedDeclarationKind;
  name: string;
  declarationLineNumber: number;
  attributeStartLineNumber: number;
  existingDocStartLineNumber: number;
  headerEndLineNumber: number;
  indentation: string;
  bodyIndentation?: string;
  pythonDocRange?: Monaco.IRange;
  signatureText: string;
  snippetText: string;
}

export interface AiCodeActionDescriptor {
  id: string;
  actionKind: AiCodeActionKind;
  title: string;
  mode: AiCodeActionMode;
  requiresInstruction: boolean;
  languageId: string;
  relativePath: string;
  targetRange: Monaco.IRange;
  beforeText: string;
  surroundingContext: string;
  diagnostics: AiDiagnosticSummary[];
  declaration?: DetectedDeclaration;
  modelVersionId: number;
}

export interface IdeAiCompletionRequest {
  actionKind: AiCodeActionKind;
  mode: AiCodeActionMode;
  systemPrompt: string;
  userPrompt: string;
  combinedPrompt: string;
  languageId: string;
  relativePath: string;
  customInstruction?: string;
  signal?: AbortSignal;
}

export type IdeAiInvokeFn = (request: IdeAiCompletionRequest) => Promise<string>;

export interface ImplementationLocationItem {
  uri: string;
  relativePath: string;
  lineNumber: number;
  column: number;
  endLineNumber: number;
  endColumn: number;
  preview?: string;
}

export type AiModalSession =
  | {
      kind: "ai";
      action: AiCodeActionDescriptor;
      applyEdit: (finalText: string) => { ok: boolean; reason?: string };
    }
  | {
      kind: "implementations";
      symbolName: string;
      items: ImplementationLocationItem[];
    };

export interface UnifiedDiffLine {
  kind: "context" | "remove" | "add";
  oldLineNumber: number | null;
  newLineNumber: number | null;
  text: string;
}

export interface BindIdeActionsAndAiOptions {
  rootPath: string | (() => string);
  getLspBridge?: (languageId: string, rootPath: string) => LspRequestAdapter | null | undefined;
  lspBridge?: LspRequestAdapter | null;
  resolveRelativePath: (model: Monaco.editor.ITextModel) => string | null;
  inspectOpenTab?: ApplyWorkspaceEditsContext["inspectOpenTab"];
  findOpenModel?: (
    relativePath: string,
    rootPath: string,
  ) => Monaco.editor.ITextModel | null | undefined;
  readFile?: (rootPath: string, relativePath: string) => Promise<WorkspaceDiskFileSnapshot>;
  writeFile?: (input: WorkspaceDiskWriteInput) => Promise<unknown>;
  isEditable?: () => boolean;
  onOpenLocation: (location: ImplementationLocationItem) => void | Promise<void>;
  onOpenModal?: (session: AiModalSession) => void;
  onInvokeAiAction?: (
    action: AiCodeActionDescriptor,
    applyEdit: (finalText: string) => { ok: boolean; reason?: string },
  ) => void;
  onPickImplementations?: (items: ImplementationLocationItem[], symbolName: string) => void;
  onDiskFilesModified?: (modifiedRelativePaths: string[]) => void;
  onNotify?: (kind: "success" | "error" | "info" | "warning", message: string) => void;
}

export interface TextLineView {
  getLineCount(): number;
  getLineContent(lineNumber: number): string;
  getLineMaxColumn?(lineNumber: number): number;
  getValueInRange(range: Monaco.IRange): string;
  getVersionId?(): number;
  getEOL?(): string;
}

export function t(zh: string, en: string): string {
  return typeof document !== "undefined" && document.documentElement.lang.startsWith("en")
    ? en
    : zh;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

function parseLspPosition(value: unknown): { line: number; character: number } | null {
  if (!isRecord(value)) {
    return null;
  }
  if (typeof value.line !== "number" || typeof value.character !== "number") {
    return null;
  }
  if (!Number.isFinite(value.line) || !Number.isFinite(value.character)) {
    return null;
  }
  return {
    line: Math.max(0, Math.floor(value.line)),
    character: Math.max(0, Math.floor(value.character)),
  };
}

function parseLspRange(value: unknown): LspRange | null {
  if (!isRecord(value)) {
    return null;
  }
  const start = parseLspPosition(value.start);
  const end = parseLspPosition(value.end);
  if (!start || !end) {
    return null;
  }
  if (end.line < start.line || (end.line === start.line && end.character < start.character))
    return null;
  return { start, end };
}

export function parseLspTextEdit(value: unknown): LspTextEdit | null {
  if (!isRecord(value) || typeof value.newText !== "string") {
    return null;
  }
  const range = parseLspRange(value.range);
  if (!range) {
    return null;
  }
  return {
    range,
    newText: value.newText,
  };
}

export function parseLspTextEditList(raw: unknown): LspTextEdit[] {
  if (!Array.isArray(raw)) {
    return [];
  }
  const list: LspTextEdit[] = [];
  for (const item of raw) {
    const parsed = parseLspTextEdit(item);
    if (parsed) {
      list.push(parsed);
    }
  }
  return list;
}

function workspaceFiles(edit: LspWorkspaceEdit | null): WorkspaceFileTextEdits[] {
  if (!edit) return [];
  return Object.entries(edit.changes).flatMap(([relativePath, edits]) => {
    if (!relativePath || !edits.length) return [];
    const version = edit.versions?.[relativePath];
    return [{ relativePath, edits, ...(version !== undefined ? { version } : {}) }];
  });
}

export function parseLspWorkspaceEdit(raw: unknown, rootPath: string): WorkspaceFileTextEdits[] {
  return rootPath ? workspaceFiles(normalizeWorkspaceEdit(raw, rootPath)) : [];
}

function parseLspCommandObject(raw: unknown): ParsedLspCommand | undefined {
  if (!isRecord(raw)) {
    return undefined;
  }
  if (typeof raw.command !== "string" || !raw.command.trim()) {
    return undefined;
  }
  const title = typeof raw.title === "string" && raw.title.trim() ? raw.title.trim() : raw.command;
  const args = Array.isArray(raw.arguments) ? raw.arguments : [];
  return {
    title,
    command: raw.command,
    arguments: args,
  };
}

export function parseLspCodeActions(raw: unknown, rootPath: string): ParsedLspCodeAction[] {
  if (!Array.isArray(raw)) {
    return [];
  }
  const actions: ParsedLspCodeAction[] = [];
  for (const item of raw) {
    if (!isRecord(item) || typeof item.title !== "string" || !item.title.trim()) {
      continue;
    }
    const title = item.title.trim();
    // Case 1: plain LSP Command { title, command: string, arguments?: unknown[] }
    if (typeof item.command === "string" && item.edit === undefined && item.kind === undefined) {
      const cmd = parseLspCommandObject(item);
      if (cmd) {
        actions.push({
          title,
          isPreferred: false,
          edits: [],
          command: cmd,
          diagnosticMessages: [],
        });
      }
      continue;
    }

    // Case 2: LSP CodeAction
    const edits = item.edit !== undefined ? parseLspWorkspaceEdit(item.edit, rootPath) : [];
    const nestedCommand = isRecord(item.command)
      ? parseLspCommandObject(item.command)
      : typeof item.command === "string"
        ? parseLspCommandObject({ title, command: item.command })
        : undefined;
    const disabledReason =
      isRecord(item.disabled) && typeof item.disabled.reason === "string"
        ? item.disabled.reason
        : undefined;

    if (edits.length === 0 && !nestedCommand && !disabledReason) {
      continue;
    }

    const diagnosticMessages: string[] = [];
    if (Array.isArray(item.diagnostics)) {
      for (const diag of item.diagnostics) {
        if (isRecord(diag) && typeof diag.message === "string" && diag.message.trim()) {
          diagnosticMessages.push(diag.message.trim());
        }
      }
    }

    actions.push({
      title,
      kind: typeof item.kind === "string" ? item.kind : undefined,
      isPreferred: item.isPreferred === true,
      disabledReason,
      edits,
      command: nestedCommand,
      diagnosticMessages,
    });
  }
  return actions;
}

interface LineOffsetSpan {
  start: number;
  contentEnd: number;
}

function buildLineOffsetTable(content: string): LineOffsetSpan[] {
  const lines: LineOffsetSpan[] = [];
  let lineStart = 0;
  for (let i = 0; i < content.length; i++) {
    const ch = content.charCodeAt(i);
    if (ch === 13 /* \r */) {
      lines.push({ start: lineStart, contentEnd: i });
      if (i + 1 < content.length && content.charCodeAt(i + 1) === 10 /* \n */) {
        i++;
      }
      lineStart = i + 1;
    } else if (ch === 10 /* \n */) {
      lines.push({ start: lineStart, contentEnd: i });
      lineStart = i + 1;
    }
  }
  lines.push({ start: lineStart, contentEnd: content.length });
  return lines;
}

function resolveOffsetInLineTable(
  lines: readonly LineOffsetSpan[],
  contentLength: number,
  line: number,
  character: number,
): number {
  if (line < 0) {
    return 0;
  }
  if (line >= lines.length) {
    return contentLength;
  }
  const span = lines[line]!;
  const maxChar = span.contentEnd - span.start;
  const clampedChar = Math.max(0, Math.min(maxChar, character));
  return span.start + clampedChar;
}

function normalizeEol(text: string, eol: "\n" | "\r\n"): string {
  const lf = text.replace(/\r\n?/gu, "\n");
  return eol === "\r\n" ? lf.replace(/\n/gu, "\r\n") : lf;
}

export function applyLspTextEditsToText(
  content: string,
  edits: readonly LspTextEdit[],
  preferredLineEnding?: "lf" | "crlf" | null,
): string {
  if (edits.length === 0) {
    return content;
  }
  const targetEol: "\n" | "\r\n" =
    preferredLineEnding === "crlf"
      ? "\r\n"
      : preferredLineEnding === "lf"
        ? "\n"
        : content.includes("\r\n")
          ? "\r\n"
          : "\n";

  const lines = buildLineOffsetTable(content);
  const resolved = edits.map((edit, idx) => {
    const startOffset = resolveOffsetInLineTable(
      lines,
      content.length,
      edit.range.start.line,
      edit.range.start.character,
    );
    const rawEndOffset = resolveOffsetInLineTable(
      lines,
      content.length,
      edit.range.end.line,
      edit.range.end.character,
    );
    return {
      startOffset,
      endOffset: Math.max(startOffset, rawEndOffset),
      newText: normalizeEol(edit.newText, targetEol),
      idx,
    };
  });

  resolved.sort((a, b) => {
    if (b.endOffset !== a.endOffset) {
      return b.endOffset - a.endOffset;
    }
    if (b.startOffset !== a.startOffset) {
      return b.startOffset - a.startOffset;
    }
    return b.idx - a.idx;
  });

  let output = content;
  let lastAppliedStart = Number.POSITIVE_INFINITY;
  for (const item of resolved) {
    if (item.endOffset > lastAppliedStart) {
      continue;
    }
    output = output.slice(0, item.startOffset) + item.newText + output.slice(item.endOffset);
    lastAppliedStart = item.startOffset;
  }
  return output;
}

export function toMonacoTextEditOperations(
  edits: readonly LspTextEdit[],
): Monaco.editor.IIdentifiedSingleEditOperation[] {
  return edits.map((edit) => ({
    range: {
      startLineNumber: edit.range.start.line + 1,
      startColumn: edit.range.start.character + 1,
      endLineNumber: edit.range.end.line + 1,
      endColumn: edit.range.end.character + 1,
    },
    text: edit.newText,
    forceMoveMarkers: true,
  }));
}

class WorkspaceWriteError extends Error {}

export async function applyWorkspaceTextEdits(
  fileEdits: readonly WorkspaceFileTextEdits[],
  context: ApplyWorkspaceEditsContext,
  editSource = "mistyberry.workspaceEdit",
): Promise<ApplyWorkspaceEditsSummary> {
  const modifiedPaths: string[] = [];
  const openFilesModified: string[] = [];
  const diskFilesModified: string[] = [];
  let editsApplied = 0;

  // Group duplicate relativePaths if caller passed unmerged entries
  const grouped = new Map<string, LspTextEdit[]>();
  for (const item of fileEdits) {
    if (!item.relativePath || item.edits.length === 0) {
      continue;
    }
    const existing = grouped.get(item.relativePath);
    if (existing) {
      existing.push(...item.edits);
    } else {
      grouped.set(item.relativePath, [...item.edits]);
    }
  }

  const open = new Map<string, { model: Monaco.editor.ITextModel; version: number }>();
  const writes: { input: WorkspaceDiskWriteInput; original: string }[] = [];
  const rollback: WorkspaceDiskWriteInput[] = [];
  const findOpen = (path: string) => {
    const tab = context.inspectOpenTab?.(path, context.rootPath);
    if (
      tab &&
      (!tab.model ||
        tab.model.isDisposed() ||
        tab.readOnly ||
        tab.conflict ||
        tab.saving ||
        tab.isBinary ||
        tab.isTooLarge)
    ) {
      throw new Error(
        t(
          "标签页只读、冲突、正在保存或不可编辑",
          "Tab is read-only, conflicted, saving or unavailable",
        ) +
          " " +
          path,
      );
    }
    const model = tab?.model ?? context.findOpenModel?.(path, context.rootPath);
    return model && !model.isDisposed() ? model : null;
  };
  function ensureCurrent() {
    if (context.canApply?.() === false)
      throw new Error(t("操作已取消或目标文件已更改", "Operation cancelled or target changed"));
    for (const path of grouped.keys()) {
      const snapshot = open.get(path);
      const model = findOpen(path);
      if (model !== (snapshot?.model ?? null) || model?.getVersionId?.() !== snapshot?.version) {
        throw new Error(t("文件已更改，请重试", "File changed, please retry") + " " + path);
      }
    }
  }

  // Snapshot all open buffers before any asynchronous reads. Preflight every
  // closed file before modifying the first buffer or sending the first write.
  for (const relativePath of grouped.keys()) {
    if (/^(?:[\\/]|[a-z]:)|(?:^|[\\/])\.\.(?:[\\/]|$)/iu.test(relativePath)) {
      throw new Error(t("无效的工作区路径", "Invalid workspace path"));
    }
    const model = findOpen(relativePath);
    if (model) open.set(relativePath, { model, version: model.getVersionId?.() });
  }
  for (const { relativePath, version } of fileEdits) {
    if (version == null) continue;
    const snapshot = open.get(relativePath);
    const versionMismatch = !Number.isInteger(version)
      ? true
      : snapshot
        ? version !== snapshot.version
        : version > 0;
    if (versionMismatch) {
      throw new Error(
        t("文档版本不匹配，请重试", "Document version mismatch, please retry") + " " + relativePath,
      );
    }
  }
  for (const [relativePath, edits] of grouped) {
    if (open.has(relativePath)) continue;
    if (!context.readFile || !context.writeFile) {
      throw new Error(t("未配置文件读写接口", "File access unavailable") + " " + relativePath);
    }
    ensureCurrent();
    const file = await context.readFile(context.rootPath, relativePath);
    if (file.isBinary || file.readOnly || file.isTooLarge) {
      throw new Error(
        t("无法修改二进制、超大或只读文件", "Cannot edit binary, oversized or read-only file") +
          " " +
          relativePath,
      );
    }
    writes.push({
      original: file.content,
      input: {
        rootPath: context.rootPath,
        relativePath,
        content: applyLspTextEditsToText(file.content, edits, file.lineEnding),
        expectedEtag: file.etag ?? null,
        lineEnding: file.lineEnding ?? null,
      },
    });
  }

  let writingPath: string | undefined;
  try {
    for (const { input, original } of writes) {
      ensureCurrent();
      writingPath = input.relativePath;
      const result = await context.writeFile!(input);
      diskFilesModified.push(input.relativePath);
      rollback.push({
        rootPath: input.rootPath,
        relativePath: input.relativePath,
        content: original,
        lineEnding: input.lineEnding,
        ...(isRecord(result) && typeof result.etag === "string"
          ? { expectedEtag: result.etag }
          : {}),
      });
      writingPath = undefined;
    }
    ensureCurrent();
    // Editing the active model cancels Monaco's rename token synchronously.
    // Commit it last, with no async work left to be cancelled.
    const active = context.activeEditor;
    const activeModel = active?.getModel();
    const ordered = [...open].sort(
      (a, b) => Number(a[1].model === activeModel) - Number(b[1].model === activeModel),
    );
    for (const [path, { model }] of ordered) {
      const operations = toMonacoTextEditOperations(grouped.get(path)!);
      if (active && active.getModel() === model) {
        active.pushUndoStop();
        const applied = active.executeEdits(editSource, operations);
        active.pushUndoStop();
        if (!applied) throw new Error(t("编辑器未能写入更改", "Editor rejected edits"));
      } else {
        model.pushStackElement();
        model.pushEditOperations([], operations, () => null);
        model.pushStackElement();
      }
    }
  } catch (err) {
    if (!writingPath && !rollback.length) throw err;
    const failed: string[] = [];
    for (const restore of rollback.reverse()) {
      try {
        await context.writeFile!(restore);
      } catch {
        failed.push(restore.relativePath);
      }
    }
    const details = err instanceof Error ? err.message : String(err);
    const status = failed.length
      ? t("磁盘回滚未完全成功，请检查", "Disk rollback incomplete, check") + " " + failed.join(", ")
      : rollback.length
        ? t("磁盘更改已回滚", "Disk changes rolled back")
        : "";
    throw new WorkspaceWriteError(
      [t("工作区写入失败", "Workspace write failed"), writingPath, details, status]
        .filter(Boolean)
        .join(" · "),
      { cause: err },
    );
  } finally {
    if (diskFilesModified.length) context.onDiskFilesModified?.(diskFilesModified);
  }
  for (const [path, edits] of grouped) {
    modifiedPaths.push(path);
    if (open.has(path)) openFilesModified.push(path);
    editsApplied += edits.length;
  }

  return {
    filesModified: modifiedPaths.length,
    editsApplied,
    modifiedPaths,
    openFilesModified,
    diskFilesModified,
  };
}

export function formatRenameSummary(
  summary: Pick<ApplyWorkspaceEditsSummary, "filesModified" | "editsApplied">,
): string {
  return t(
    `已重命名 ${summary.filesModified} 个文件中的 ${summary.editsApplied} 处引用`,
    `Renamed references: ${summary.editsApplied} across ${summary.filesModified} file(s)`,
  );
}

export function parseImplementationLocations(
  raw: unknown,
  rootPath: string,
): ImplementationLocationItem[] {
  if (!raw || !rootPath) {
    return [];
  }
  const entries = Array.isArray(raw) ? raw : [raw];
  const seen = new Set<string>();
  const results: ImplementationLocationItem[] = [];

  for (const entry of entries) {
    if (!isRecord(entry)) {
      continue;
    }
    let uri: string | null = null;
    let range: LspRange | null = null;

    if (typeof entry.uri === "string") {
      uri = entry.uri;
      range = parseLspRange(entry.range);
    } else if (typeof entry.targetUri === "string") {
      uri = entry.targetUri;
      range = parseLspRange(entry.targetSelectionRange) ?? parseLspRange(entry.targetRange);
    }

    if (!uri || !range) {
      continue;
    }
    const relativePath = fromFileUri(uri, rootPath);
    if (!relativePath) {
      continue;
    }
    const lineNumber = range.start.line + 1;
    const column = range.start.character + 1;
    const endLineNumber = range.end.line + 1;
    const endColumn = range.end.character + 1;
    const dedupeKey = `${relativePath}:${lineNumber}:${column}`;
    if (seen.has(dedupeKey)) {
      continue;
    }
    seen.add(dedupeKey);
    results.push({
      uri,
      relativePath,
      lineNumber,
      column,
      endLineNumber,
      endColumn,
    });
  }

  return results;
}

const CSHARP_CONTROL_KEYWORDS = new Set([
  "if",
  "else",
  "for",
  "foreach",
  "while",
  "do",
  "switch",
  "case",
  "default",
  "return",
  "throw",
  "try",
  "catch",
  "finally",
  "using",
  "lock",
  "fixed",
  "checked",
  "unchecked",
  "yield",
  "break",
  "continue",
  "goto",
  "await",
  "var",
  "new",
  "base",
  "this",
  "namespace",
]);

const TS_CONTROL_KEYWORDS = new Set([
  "if",
  "else",
  "for",
  "while",
  "do",
  "switch",
  "case",
  "default",
  "return",
  "throw",
  "try",
  "catch",
  "finally",
  "import",
  "from",
  "break",
  "continue",
  "await",
  "yield",
  "new",
  "super",
  "this",
  "typeof",
  "delete",
]);

function getLineMaxCol(model: TextLineView, lineNumber: number): number {
  if (typeof model.getLineMaxColumn === "function") {
    return model.getLineMaxColumn(lineNumber);
  }
  return model.getLineContent(lineNumber).length + 1;
}

function classifyLanguageGroup(
  languageId: string,
  relativePath: string,
): "csharp" | "ts-js" | "python" | null {
  const lang = languageId.toLowerCase();
  const lowerPath = relativePath.toLowerCase();
  if (lang === "csharp" || lang === "cs" || lowerPath.endsWith(".cs")) {
    return "csharp";
  }
  if (lang === "python" || lang === "py" || lowerPath.endsWith(".py")) {
    return "python";
  }
  if (
    lang === "typescript" ||
    lang === "javascript" ||
    lang === "typescriptreact" ||
    lang === "javascriptreact" ||
    lang === "vue" ||
    /\.(ts|tsx|mts|cts|js|jsx|mjs|cjs|vue)$/i.test(lowerPath)
  ) {
    return "ts-js";
  }
  return null;
}

// Mask literals before balancing attributes, e.g. [InlineData("]", typeof(int[]))].
function csharpCode(text: string): string {
  return text
    .replace(/@"(?:[^"]|"")*"|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|\/\/.*$/gu, (token) =>
      token.startsWith("//") ? "" : "literal",
    )
    .trim();
}

function bracketDelta(text: string): number {
  let depth = 0;
  for (const ch of text) {
    if (ch === "[") depth++;
    if (ch === "]") depth--;
  }
  return depth;
}

function isXmlDoc(text: string) {
  return /^\/\/\/(?!\/)/u.test(text.trimStart());
}

// Find the attached declaration and the earliest attribute. The prefix can
// contain several sections per line, multiline arguments and misplaced docs.
function csharpHeader(model: TextLineView, line: number) {
  const count = model.getLineCount();
  const code = (n: number) => csharpCode(model.getLineContent(n));
  function attributeStartAtEnd(end: number): number | null {
    let start = end;
    let text = code(start);
    if (!text.endsWith("]")) return null;
    let balance = bracketDelta(text);
    while (balance < 0 && start > 1 && end - start < 256) {
      text = code(--start);
      if (text.endsWith(";")) return null;
      balance += bracketDelta(text);
    }
    return !balance && text.startsWith("[") ? start : null;
  }

  // The cursor may be on the closing line of a multiline attribute.
  let declLine = attributeStartAtEnd(line) ?? line;
  let depth = 0;
  let signature = "";
  for (; declLine <= count; declLine++) {
    if (isXmlDoc(model.getLineContent(declLine))) continue;
    const text = code(declLine);
    let i = 0;
    while (i < text.length && (depth || text[i] === "[")) {
      if (text[i] === "[") depth++;
      else if (text[i] === "]") depth--;
      i++;
      if (!depth) while (i < text.length && /\s/u.test(text[i]!)) i++;
    }
    if (depth) {
      if (text.endsWith(";") || declLine - line > 256) return null;
      continue;
    }
    if (i && i === text.length) continue;
    signature = text.slice(i);
    break;
  }
  if (!signature) return null;
  let first = declLine;
  while (first > 1) {
    const prev = isXmlDoc(model.getLineContent(first - 1))
      ? first - 1
      : attributeStartAtEnd(first - 1);
    if (prev === null) break;
    first = prev;
  }
  let attributeStart = first;
  while (attributeStart < declLine && isXmlDoc(model.getLineContent(attributeStart)))
    attributeStart++;
  return { signature, declLine, attributeStart, first };
}

function findJsDocStart(model: TextLineView, aboveLineNumber: number): number {
  // JSDoc /** ... */ directly above aboveLineNumber
  if (aboveLineNumber > 1) {
    const prevTrimmed = model.getLineContent(aboveLineNumber - 1).trim();
    if (prevTrimmed.endsWith("*/")) {
      let cursor = aboveLineNumber - 1;
      while (cursor >= 1) {
        const lineTrimmed = model.getLineContent(cursor).trim();
        if (lineTrimmed.startsWith("/**")) {
          return cursor;
        }
        if (!lineTrimmed.startsWith("*") && !lineTrimmed.endsWith("*/")) {
          break;
        }
        cursor--;
      }
    }
  }
  return aboveLineNumber;
}

function extractBalancedDeclarationSnippet(
  model: TextLineView,
  startLine: number,
  declarationLine: number,
  csharp: boolean,
): { snippetText: string; headerEndLineNumber: number } {
  const lineCount = model.getLineCount();
  const limitLine = Math.min(lineCount, declarationLine + 79);
  let braceDepth = 0;
  let sawOpenBrace = false;
  let parenDepth = 0;
  let headerEndLineNumber = declarationLine;
  let endLine = startLine;

  for (let line = declarationLine; line <= limitLine; line++) {
    const raw = model.getLineContent(line);
    const text = csharp ? csharpCode(raw) : raw;
    endLine = line;
    for (let i = 0; i < text.length; i++) {
      const ch = text[i];
      if (ch === "(") {
        parenDepth++;
      } else if (ch === ")") {
        parenDepth = Math.max(0, parenDepth - 1);
      } else if (ch === "{") {
        if (!sawOpenBrace) {
          headerEndLineNumber = line;
        }
        sawOpenBrace = true;
        braceDepth++;
      } else if (ch === "}") {
        braceDepth--;
        if (sawOpenBrace && braceDepth <= 0) {
          return {
            snippetText: model.getValueInRange({
              startLineNumber: startLine,
              startColumn: 1,
              endLineNumber: line,
              endColumn: getLineMaxCol(model, line),
            }),
            headerEndLineNumber,
          };
        }
      }
    }

    const trimmed = text.trim();
    if (!sawOpenBrace && parenDepth === 0) {
      if (trimmed.endsWith(";")) {
        headerEndLineNumber = line;
        return {
          snippetText: model.getValueInRange({
            startLineNumber: startLine,
            startColumn: 1,
            endLineNumber: line,
            endColumn: getLineMaxCol(model, line),
          }),
          headerEndLineNumber,
        };
      }
      if (trimmed.endsWith(":")) {
        headerEndLineNumber = line;
      }
    }
  }

  return {
    snippetText: model.getValueInRange({
      startLineNumber: startLine,
      startColumn: 1,
      endLineNumber: endLine,
      endColumn: getLineMaxCol(model, endLine),
    }),
    headerEndLineNumber,
  };
}

function matchCSharpDeclarationLine(
  trimmed: string,
): { kind: DetectedDeclarationKind; name: string } | null {
  if (
    !trimmed ||
    trimmed.startsWith("//") ||
    trimmed.startsWith("/*") ||
    trimmed.startsWith("*") ||
    trimmed.startsWith("#") ||
    trimmed === "{" ||
    trimmed === "}"
  ) {
    return null;
  }

  const firstTokenMatch = /^([A-Za-z_]\w*)\b/u.exec(trimmed);
  if (firstTokenMatch && CSHARP_CONTROL_KEYWORDS.has(firstTokenMatch[1]!)) {
    return null;
  }

  // Type declaration: class / struct / interface / record / enum
  const typeMatch =
    /^(?:(?:public|private|protected|internal|static|abstract|sealed|partial|readonly|unsafe|new|file)\s+)*(?:(record)\s+(?:class\s+|struct\s+)?|(class|struct|interface|enum)\s+)([A-Za-z_]\w*)/u.exec(
      trimmed,
    );
  if (typeMatch) {
    const rawKind = (typeMatch[1] ?? typeMatch[2]) as DetectedDeclarationKind;
    return { kind: rawKind, name: typeMatch[3]! };
  }

  // Consume balanced type arguments, arrays and tuples before looking for a
  // member name. An opening parenthesis in a return type is not a parameter list.
  const member = trimmed.replace(
    /^(?:(?:public|private|protected|internal|static|virtual|override|abstract|sealed|async|extern|unsafe|partial|new|readonly|required|volatile|const|ref)\s+)+/u,
    "",
  );
  const hasModifiers = member !== trimmed;
  const ctor = /^(@?\w+)\s*\(/u.exec(member);
  if (hasModifiers && ctor && !CSHARP_CONTROL_KEYWORDS.has(ctor[1]!)) {
    return { kind: "constructor", name: ctor[1]! };
  }

  const typeAndName = member.replace(/^(?:delegate|event)\s+/u, "");
  const stack: string[] = [];
  for (let i = 0; i < typeAndName.length; i++) {
    const ch = typeAndName[i]!;
    if (ch === "<" || ch === "(" || ch === "[") {
      stack.push(ch === "<" ? ">" : ch === "(" ? ")" : "]");
    } else if (ch === ">" || ch === ")" || ch === "]") {
      if (stack.pop() !== ch) return null;
    } else if (!stack.length && /\s/u.test(ch)) {
      const tail = typeAndName.slice(i).trimStart();
      const match = /^(@?[A-Za-z_]\w*)\s*(?:<[^<>]+>\s*)?(=>|\(|\{|\[|=|;|$)/u.exec(tail);
      if (!match) return null;
      const name = match[1]!;
      const delimiter = match[2];
      if (name === "this" && delimiter === "[") return { kind: "property", name: "this[]" };
      if (CSHARP_CONTROL_KEYWORDS.has(name)) return null;
      if (delimiter === "(") {
        return { kind: member.startsWith("delegate ") ? "delegate" : "method", name };
      }
      if (delimiter === "{" || delimiter === "=>" || (!delimiter && hasModifiers)) {
        return { kind: "property", name };
      }
      if (
        (hasModifiers || member.startsWith("event ")) &&
        (delimiter === "=" || delimiter === ";")
      ) {
        return { kind: "field", name };
      }
      return null;
    } else if (!/[\w@.?:*,\s]/u.test(ch)) {
      return null;
    }
  }
  return null;
}

function matchTsJsDeclarationLine(
  trimmed: string,
): { kind: DetectedDeclarationKind; name: string } | null {
  if (!trimmed || trimmed.startsWith("//") || trimmed.startsWith("/*") || trimmed.startsWith("*")) {
    return null;
  }
  const firstToken = /^([A-Za-z_$][\w$]*)\b/u.exec(trimmed)?.[1];
  if (firstToken && TS_CONTROL_KEYWORDS.has(firstToken)) {
    return null;
  }

  const classLike =
    /^(?:export\s+)?(?:default\s+)?(?:declare\s+)?(?:abstract\s+)?(?:const\s+)?(class|interface|enum|type)\s+([A-Za-z_$][\w$]*)/u.exec(
      trimmed,
    );
  if (classLike) {
    return {
      kind: classLike[1] as DetectedDeclarationKind,
      name: classLike[2]!,
    };
  }

  const fnMatch =
    /^(?:export\s+)?(?:default\s+)?(?:declare\s+)?(?:async\s+)?function\s*\*?\s*([A-Za-z_$][\w$]*)\s*(?:<[^>]*>)?\s*\(/u.exec(
      trimmed,
    );
  if (fnMatch) {
    return { kind: "function", name: fnMatch[1]! };
  }

  const arrowOrFnConst =
    /^(?:export\s+)?(?:const|let)\s+([A-Za-z_$][\w$]*)\s*(?::[^=]+)?=\s*(?:async\s+)?(?:function\b|\([^)]*\)\s*(?::[^=]+)?=>|[A-Za-z_$][\w$]*\s*=>)/u.exec(
      trimmed,
    );
  if (arrowOrFnConst) {
    return { kind: "function", name: arrowOrFnConst[1]! };
  }

  const methodMatch =
    /^(?:(?:public|private|protected|static|readonly|abstract|override|async|get|set)\s+)+([A-Za-z_$][\w$]*)\s*(?:<[^>]*>)?\s*\(/u.exec(
      trimmed,
    );
  if (methodMatch && !TS_CONTROL_KEYWORDS.has(methodMatch[1]!)) {
    return { kind: "method", name: methodMatch[1]! };
  }

  const bareClassMethod =
    /^([A-Za-z_$][\w$]*)\s*(?:<[^>]*>)?\s*\([^;]*\)\s*(?::\s*[\w.<>[\]|&\s,?]+)?\s*\{$/u.exec(
      trimmed,
    );
  if (bareClassMethod && !TS_CONTROL_KEYWORDS.has(bareClassMethod[1]!)) {
    return { kind: "method", name: bareClassMethod[1]! };
  }

  return null;
}

function matchPythonDeclarationLine(
  trimmed: string,
): { kind: DetectedDeclarationKind; name: string } | null {
  const defMatch = /^(?:async\s+)?def\s+([A-Za-z_]\w*)\s*\(/u.exec(trimmed);
  if (defMatch) {
    return { kind: "function", name: defMatch[1]! };
  }
  const classMatch = /^class\s+([A-Za-z_]\w*)\s*(?:\(|:)/u.exec(trimmed);
  if (classMatch) {
    return { kind: "class", name: classMatch[1]! };
  }
  return null;
}

// Return the offset just after the first unescaped closing delimiter.
function tripleQuoteEnd(text: string, quote: string, start: number): number {
  for (let i = start; i < text.length; i++) {
    if (text[i] === "\\") i++;
    else if (text.startsWith(quote, i)) return i + 3;
  }
  return -1;
}

function pythonBody(model: TextLineView, headerEnd: number, indent: string) {
  const count = model.getLineCount();
  let start = headerEnd + 1;
  while (start <= count && /^\s*(?:#|$)/u.test(model.getLineContent(start))) start++;
  const first = start <= count ? model.getLineContent(start) : "";
  const whitespace = /^\s*/u.exec(first)![0];
  if (whitespace.length <= indent.length) return { bodyIndentation: indent + "    " };
  const opening = /^\s*[ru]?("""|'{3})/iu.exec(first);
  if (!opening) return { bodyIndentation: whitespace };
  for (let line = start; line <= count; line++) {
    const text = model.getLineContent(line);
    const end = tripleQuoteEnd(text, opening[1]!, line === start ? opening[0].length : 0);
    if (end < 0) continue;
    // Never consume an adjacent statement, comment or concatenated literal.
    if (!/^\s*(?:#|$)/u.test(text.slice(end))) return null;
    return {
      bodyIndentation: whitespace,
      pythonDocRange: {
        startLineNumber: start,
        startColumn: 1,
        endLineNumber: line,
        endColumn: end + 1,
      },
    };
  }
  return null;
}

export function detectDeclarationAtLine(
  model: TextLineView,
  lineNumber: number,
  languageId: string,
  relativePath = "",
): DetectedDeclaration | null {
  const lineCount = model.getLineCount();
  if (lineNumber < 1 || lineNumber > lineCount) {
    return null;
  }
  const languageGroup = classifyLanguageGroup(languageId, relativePath);
  if (!languageGroup) {
    return null;
  }

  let declLine = lineNumber;
  let attributeStartLineNumber = lineNumber;
  let existingDocStartLineNumber = lineNumber;
  let matched;
  if (languageGroup === "csharp") {
    const header = csharpHeader(model, lineNumber);
    if (!header) return null;
    declLine = header.declLine;
    attributeStartLineNumber = header.attributeStart;
    existingDocStartLineNumber = header.first;
    matched = matchCSharpDeclarationLine(header.signature);
  } else {
    const decorator = (line: number) => model.getLineContent(line).trimStart().startsWith("@");
    while (declLine < lineCount && decorator(declLine)) declLine++;
    while (attributeStartLineNumber > 1 && decorator(attributeStartLineNumber - 1))
      attributeStartLineNumber--;
    const signature = model.getLineContent(declLine).trim();
    matched =
      languageGroup === "ts-js"
        ? matchTsJsDeclarationLine(signature)
        : matchPythonDeclarationLine(signature);
    existingDocStartLineNumber =
      languageGroup === "ts-js"
        ? findJsDocStart(model, attributeStartLineNumber)
        : attributeStartLineNumber;
  }
  if (!matched) return null;
  const indentation = /^\s*/u.exec(model.getLineContent(declLine))![0];

  if (languageGroup === "python") {
    // Python multi-line signature ends at ): or -> ...:
    let headerEnd = 0;
    let depth = 0;
    for (let l = declLine; l <= Math.min(lineCount, declLine + 80); l++) {
      const text = model
        .getLineContent(l)
        .replace(/"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|#.*$/gu, (part) =>
          part.startsWith("#") ? "" : "literal",
        );
      for (const ch of text) {
        if ("([{".includes(ch)) depth++;
        else if (")]}".includes(ch)) depth--;
        else if (ch === ":" && depth === 0) {
          if (!text.trimEnd().endsWith(":")) return null;
          headerEnd = l;
          break;
        }
      }
      if (headerEnd) break;
    }
    if (!headerEnd) return null;
    const body = pythonBody(model, headerEnd, indentation);
    if (!body) return null;
    // Gather indented Python body lines
    const baseIndentLen = indentation.length;
    let bodyEnd = body.pythonDocRange?.endLineNumber ?? headerEnd;
    const maxBodyLine = Math.min(lineCount, bodyEnd + 60);
    for (let l = bodyEnd + 1; l <= maxBodyLine; l++) {
      const content = model.getLineContent(l);
      if (!content.trim()) {
        bodyEnd = l;
        continue;
      }
      const indentLen = (/^(\s*)/u.exec(content)?.[1] ?? "").length;
      if (indentLen <= baseIndentLen) {
        break;
      }
      bodyEnd = l;
    }
    const snippetText = model.getValueInRange({
      startLineNumber: attributeStartLineNumber,
      startColumn: 1,
      endLineNumber: bodyEnd,
      endColumn: getLineMaxCol(model, bodyEnd),
    });
    const signatureText = model.getValueInRange({
      startLineNumber: declLine,
      startColumn: 1,
      endLineNumber: headerEnd,
      endColumn: getLineMaxCol(model, headerEnd),
    });
    return {
      languageGroup,
      kind: matched.kind,
      name: matched.name,
      declarationLineNumber: declLine,
      attributeStartLineNumber,
      existingDocStartLineNumber,
      headerEndLineNumber: headerEnd,
      ...body,
      indentation,
      signatureText,
      snippetText,
    };
  }

  const { snippetText, headerEndLineNumber } = extractBalancedDeclarationSnippet(
    model,
    attributeStartLineNumber,
    declLine,
    languageGroup === "csharp",
  );
  const signatureText = model.getValueInRange({
    startLineNumber: declLine,
    startColumn: 1,
    endLineNumber: headerEndLineNumber,
    endColumn: getLineMaxCol(model, headerEndLineNumber),
  });

  return {
    languageGroup,
    kind: matched.kind,
    name: matched.name,
    declarationLineNumber: declLine,
    attributeStartLineNumber,
    existingDocStartLineNumber,
    headerEndLineNumber,
    indentation,
    signatureText,
    snippetText,
  };
}

function buildSurroundingWindow(
  model: TextLineView,
  focusStartLine: number,
  focusEndLine: number,
  radius = 18,
): string {
  const lineCount = model.getLineCount();
  const start = Math.max(1, focusStartLine - radius);
  const end = Math.min(lineCount, focusEndLine + radius);
  const rows: string[] = [];
  for (let line = start; line <= end; line++) {
    const marker = line >= focusStartLine && line <= focusEndLine ? ">" : " ";
    rows.push(`${marker} ${String(line).padStart(4, " ")} | ${model.getLineContent(line)}`);
  }
  return rows.join("\n");
}

function rangesOverlapLines(
  aStartLine: number,
  aEndLine: number,
  bStartLine: number,
  bEndLine: number,
): boolean {
  return Math.max(aStartLine, bStartLine) <= Math.min(aEndLine, bEndLine);
}

export interface MarkerLike {
  severity: number;
  message: string;
  code?: string | { value: string };
  source?: string;
  startLineNumber: number;
  startColumn: number;
  endLineNumber: number;
  endColumn: number;
}

const WARNING_SEVERITY_MIN = 4; // Monaco MarkerSeverity.Warning = 4, Error = 8
const ERROR_SEVERITY_MIN = 8;

let nextActionSeq = 1;

export function detectAiCodeContext(
  model: TextLineView,
  range: Monaco.IRange,
  markers: readonly MarkerLike[],
  languageId: string,
  relativePath: string,
): AiCodeActionDescriptor[] {
  const lineCount = Math.max(1, model.getLineCount());
  const startLine = Math.max(1, Math.min(lineCount, range.startLineNumber));
  const endLine = Math.max(startLine, Math.min(lineCount, range.endLineNumber));
  const hasSelection =
    range.startLineNumber !== range.endLineNumber || range.startColumn !== range.endColumn;
  const versionId = typeof model.getVersionId === "function" ? model.getVersionId() : 1;

  const relevantDiagnostics: AiDiagnosticSummary[] = [];
  for (const m of markers) {
    if (m.severity < WARNING_SEVERITY_MIN || !m.message.trim()) {
      continue;
    }
    if (!rangesOverlapLines(startLine, endLine, m.startLineNumber, m.endLineNumber)) {
      continue;
    }
    const rawCode = typeof m.code === "string" ? m.code : m.code?.value;
    relevantDiagnostics.push({
      severity: m.severity >= ERROR_SEVERITY_MIN ? "error" : "warning",
      code: rawCode,
      source: m.source,
      message: m.message.trim(),
      startLineNumber: m.startLineNumber,
      startColumn: m.startColumn,
      endLineNumber: m.endLineNumber,
      endColumn: m.endColumn,
    });
  }

  const actions: AiCodeActionDescriptor[] = [];

  // (a) Error/Warning diagnostics on range
  if (relevantDiagnostics.length > 0) {
    const minDiagLine = Math.min(
      startLine,
      ...relevantDiagnostics.map((d) => Math.max(1, d.startLineNumber)),
    );
    const maxDiagLine = Math.max(
      endLine,
      ...relevantDiagnostics.map((d) => Math.min(lineCount, d.endLineNumber)),
    );
    const patchStartLine = Math.max(1, minDiagLine - 2);
    const patchEndLine = Math.min(lineCount, maxDiagLine + 2);
    const diagTargetRange: Monaco.IRange = {
      startLineNumber: patchStartLine,
      startColumn: 1,
      endLineNumber: patchEndLine,
      endColumn: getLineMaxCol(model, patchEndLine),
    };
    const beforeText = model.getValueInRange(diagTargetRange);
    const surroundingContext = buildSurroundingWindow(model, patchStartLine, patchEndLine, 20);

    actions.push({
      id: `mistyberry-ai-${nextActionSeq++}`,
      actionKind: "fix-diagnostic",
      title: t("✨ AI 修复此问题", "✨ AI Fix this problem"),
      mode: "replace",
      requiresInstruction: false,
      languageId,
      relativePath,
      targetRange: diagTargetRange,
      beforeText,
      surroundingContext,
      diagnostics: relevantDiagnostics,
      modelVersionId: versionId,
    });

    actions.push({
      id: `mistyberry-ai-${nextActionSeq++}`,
      actionKind: "explain-diagnostic",
      title: t("✨ AI 解释此问题", "✨ AI Explain this problem"),
      mode: "explain",
      requiresInstruction: false,
      languageId,
      relativePath,
      targetRange: diagTargetRange,
      beforeText,
      surroundingContext,
      diagnostics: relevantDiagnostics,
      modelVersionId: versionId,
    });
  }

  // (b) Declaration line detection (C# / TS / JS / Vue / Python)
  const declaration = detectDeclarationAtLine(model, startLine, languageId, relativePath);
  if (declaration) {
    const docTargetEndLine =
      declaration.languageGroup === "python"
        ? (declaration.pythonDocRange?.endLineNumber ?? declaration.headerEndLineNumber)
        : declaration.declarationLineNumber;
    const docTargetRange: Monaco.IRange = {
      startLineNumber: declaration.existingDocStartLineNumber,
      startColumn: 1,
      endLineNumber: docTargetEndLine,
      endColumn: declaration.pythonDocRange?.endColumn ?? getLineMaxCol(model, docTargetEndLine),
    };
    const docBeforeText = model.getValueInRange(docTargetRange);
    const surroundingContext = buildSurroundingWindow(
      model,
      declaration.existingDocStartLineNumber,
      Math.min(lineCount, declaration.declarationLineNumber + 25),
      15,
    );

    actions.push({
      id: `mistyberry-ai-${nextActionSeq++}`,
      actionKind: "generate-doc-comment",
      title: t("✨ AI 生成规范文档注释", "✨ AI Generate documentation"),
      mode: "replace",
      requiresInstruction: false,
      languageId,
      relativePath,
      targetRange: docTargetRange,
      beforeText: docBeforeText,
      surroundingContext,
      diagnostics: [],
      declaration,
      modelVersionId: versionId,
    });

    actions.push({
      id: `mistyberry-ai-${nextActionSeq++}`,
      actionKind: "generate-unit-test",
      title: t("✨ AI 生成单元测试", "✨ AI Generate unit tests"),
      mode: "explain",
      requiresInstruction: false,
      languageId,
      relativePath,
      targetRange: docTargetRange,
      beforeText: declaration.snippetText,
      surroundingContext,
      diagnostics: [],
      declaration,
      modelVersionId: versionId,
    });
  }

  // (c) Non-empty selection actions
  if (hasSelection) {
    const selectionRange: Monaco.IRange = {
      startLineNumber: range.startLineNumber,
      startColumn: range.startColumn,
      endLineNumber: range.endLineNumber,
      endColumn: range.endColumn,
    };
    const selectedText = model.getValueInRange(selectionRange);
    if (selectedText.trim().length > 0) {
      const surroundingContext = buildSurroundingWindow(model, startLine, endLine, 18);
      actions.push({
        id: `mistyberry-ai-${nextActionSeq++}`,
        actionKind: "refactor-selection",
        title: t("✨ AI 按指令重构选中代码", "✨ AI Refactor selection"),
        mode: "replace",
        requiresInstruction: true,
        languageId,
        relativePath,
        targetRange: selectionRange,
        beforeText: selectedText,
        surroundingContext,
        diagnostics: relevantDiagnostics,
        modelVersionId: versionId,
      });

      actions.push({
        id: `mistyberry-ai-${nextActionSeq++}`,
        actionKind: "explain-selection",
        title: t("✨ AI 解释选中代码", "✨ AI Explain selection"),
        mode: "explain",
        requiresInstruction: false,
        languageId,
        relativePath,
        targetRange: selectionRange,
        beforeText: selectedText,
        surroundingContext,
        diagnostics: relevantDiagnostics,
        modelVersionId: versionId,
      });
    }
  }

  return actions;
}

export function extractCodeFromAiReply(rawReply: string, beforeText = ""): string {
  const fenced = /```[A-Za-z0-9_+#.-]*[ \t]*\r?\n([\s\S]*?)\r?\n[ \t]*```/u.exec(rawReply);
  const code = (fenced?.[1] ?? rawReply).replace(/^(?:[ \t]*\r?\n)+|(?:\r?\n[ \t]*)+$/gu, "");
  return code + (beforeText.match(/\r?\n$/u)?.[0] ?? "");
}

export function extractAllCodeBlocksFromMarkdown(markdown: string): string {
  const blocks: string[] = [];
  const regex = /```[A-Za-z0-9_+#.-]*\s*\r?\n([\s\S]*?)\r?\n```/gu;
  let match = regex.exec(markdown);
  while (match !== null) {
    blocks.push(match[1]!);
    match = regex.exec(markdown);
  }
  return blocks.length > 0 ? blocks.join("\n\n") : markdown.trim();
}

export function assembleDocCommentReplacement(
  action: AiCodeActionDescriptor,
  rawAiReply: string,
  eol = action.beforeText.includes("\r\n") ? "\r\n" : "\n",
): string {
  const decl = action.declaration;
  const extracted = extractCodeFromAiReply(rawAiReply);
  if (!decl) {
    return normalizeEol(extracted, eol === "\r\n" ? "\r\n" : "\n");
  }

  const targetEol: "\n" | "\r\n" = eol === "\r\n" ? "\r\n" : "\n";
  const beforeLines = action.beforeText.replace(/\r\n?/gu, "\n").split("\n");
  const existingDocLineCount = Math.max(
    0,
    decl.attributeStartLineNumber - decl.existingDocStartLineNumber,
  );
  const preservedSignatureLines = beforeLines.slice(existingDocLineCount);

  if (decl.languageGroup === "csharp") {
    const rawLines = extracted
      .replace(/\r\n?/gu, "\n")
      .split("\n")
      .map((l) => l.trim())
      .filter((l) => l.length > 0);

    // Keep the original attributes and signature, even if the reply echoes them.
    const xmlLines: string[] = [];
    let inSummary = false;
    for (const line of rawLines) {
      const content = line.replace(/^\/\/\/\s*/u, "");
      if (!line.startsWith("///") && !inSummary && !/^<[\w/][^>]*>/u.test(content)) {
        if (xmlLines.length) break;
        continue;
      }
      if (content.includes("<summary>")) inSummary = true;
      if (content.includes("</summary>")) inSummary = false;
      const summary = /^<summary>\s*(.+?)\s*<\/summary>$/u.exec(content);
      for (const part of summary ? ["<summary>", summary[1], "</summary>"] : [content]) {
        xmlLines.push(decl.indentation + (part ? "/// " + part : "///"));
      }
    }

    if (!xmlLines.length || inSummary) return action.beforeText;
    return [...xmlLines, ...preservedSignatureLines.filter((line) => !isXmlDoc(line))].join(
      targetEol,
    );
  }

  if (decl.languageGroup === "ts-js") {
    const rawLines = extracted.replace(/\r\n?/gu, "\n").split("\n");
    const docLines: string[] = [];
    let insideJsDoc = false;
    for (const rawLine of rawLines) {
      const t = rawLine.trim();
      if (t.startsWith("/**")) {
        insideJsDoc = true;
        docLines.push(`${decl.indentation}${t}`);
        if (t.endsWith("*/") && t.length > 4) {
          break;
        }
      } else if (insideJsDoc) {
        docLines.push(
          t.startsWith("*") ? `${decl.indentation} ${t}` : `${decl.indentation} * ${t}`,
        );
        if (t.endsWith("*/")) {
          break;
        }
      }
    }
    if (!docLines.at(-1)?.endsWith("*/")) {
      return action.beforeText;
    }
    return [...docLines, ...preservedSignatureLines].join(targetEol);
  }

  // Python PEP 257 docstring placed right below header line(s)
  const bodyIndent = decl.bodyIndentation ?? decl.indentation + "    ";
  const header = decl.pythonDocRange
    ? beforeLines.slice(0, decl.pythonDocRange.startLineNumber - action.targetRange.startLineNumber)
    : beforeLines;
  let cleaned = extracted.replace(/\r\n?/gu, "\n").trim();
  if (!cleaned) return action.beforeText;
  const opening = /^[ru]?("""|'{3})/iu.exec(cleaned);
  if (opening) {
    const end = tripleQuoteEnd(cleaned, opening[1]!, opening[0].length);
    if (end < 0) return action.beforeText;
    cleaned = cleaned.slice(0, end);
  } else {
    if (/"""|'{3}/u.test(cleaned)) return action.beforeText;
    cleaned = '"""' + cleaned + '"""';
  }
  const [first, ...rest] = cleaned.split("\n");
  const nonEmpty = rest.filter((line) => line.trim());
  const common = nonEmpty.reduce((n, line) => Math.min(n, line.search(/\S/u)), Infinity);
  const doc = [first, ...rest.map((line) => line.slice(common))];
  return [...header, ...doc.map((line) => (line ? bodyIndent + line : ""))].join(targetEol);
}

export function buildAiActionPrompts(
  action: AiCodeActionDescriptor,
  customInstruction?: string,
): { systemPrompt: string; userPrompt: string; combinedPrompt: string } {
  const diagText =
    action.diagnostics.length > 0
      ? action.diagnostics
          .map(
            (d) =>
              `- [${d.severity.toUpperCase()}${d.code ? ` ${d.code}` : ""}${d.source ? ` (${d.source})` : ""}] 第 ${d.startLineNumber}:${d.startColumn} 行: ${d.message}`,
          )
          .join("\n")
      : "";

  const csharpRuleReminder =
    action.languageId === "csharp" || action.relativePath.toLowerCase().endsWith(".cs")
      ? "\nC# 强制规范：所有 if/else/for/foreach/while/using 控制流必须使用显式花括号 `{}`；严禁引入非 Native AOT 安全反射。"
      : "";

  let systemPrompt = "";
  let userPrompt = "";

  switch (action.actionKind) {
    case "fix-diagnostic": {
      systemPrompt =
        `你是 MistyBerry Code 内置的精准代码修复引擎。请仅针对给定的“待替换目标代码片段”修复编译/静态检查诊断问题。` +
        `严格保留原有缩进与上下文接口签名，只输出替换该目标片段的完整代码本身（可使用单个代码块包裹，严禁输出多余解释文字）。` +
        csharpRuleReminder;
      userPrompt = [
        `文件: ${action.relativePath} (${action.languageId})`,
        `待修复诊断:\n${diagText}`,
        `周围代码上下文 (仅供只读参考):\n\`\`\`${action.languageId}\n${action.surroundingContext}\n\`\`\``,
        `待替换目标代码片段 (第 ${action.targetRange.startLineNumber}-${action.targetRange.endLineNumber} 行，请只输出此片段修复后的替换代码):\n\`\`\`${action.languageId}\n${action.beforeText}\n\`\`\``,
      ].join("\n\n");
      break;
    }

    case "explain-diagnostic": {
      systemPrompt =
        "你是 MistyBerry Code 资深编译与架构诊断助手。请使用清晰简洁的简体中文 Markdown 解释该错误或警告的成因、触发机制以及推荐的修复方式。";
      userPrompt = [
        `文件: ${action.relativePath} (${action.languageId})`,
        `诊断信息:\n${diagText}`,
        `代码上下文:\n\`\`\`${action.languageId}\n${action.surroundingContext}\n\`\`\``,
      ].join("\n\n");
      break;
    }

    case "generate-doc-comment": {
      const group = action.declaration?.languageGroup;
      if (group === "csharp") {
        systemPrompt = [
          "你是 MistyBerry C# 文档注释生成引擎。必须 100% 严格遵守 MistyBerry C# 中文 XML 文档注释门禁标准：",
          "1. 只输出 `///` 开头的 XML 文档注释行，严禁重复输出特性（如 `[Fact]`、`[JsonSerializable]`）或方法/类型声明本体（编辑器会自动将你的注释插入到全部特性之前）。",
          "2. `<summary>` 必须严格采用起始标签、中文正文、结束标签各占一行的三行格式：",
          "   /// <summary>",
          "   /// 中文职责说明",
          "   /// </summary>",
          '3. 每个顶层标签独占一行：所有泛型参数必须提供 `<typeparam name="...">...</typeparam>`，所有参数必须提供 `<param name="...">...</param>`，所有非 `void` 返回值必须提供 `<returns>...</returns>`。',
          "4. 注释内一律使用英文半角标点（如 `,` `()` `:`），且每行中文描述正文末尾严禁添加句号（`.` 或 `。`）。",
        ].join("\n");
      } else if (group === "python") {
        systemPrompt =
          '你是 Python 文档注释引擎。请只输出符合 PEP 257 规范的简体中文三引号文档字符串（`"""..."""`），涵盖功能概述、参数与返回值，不要重复输出 `def` 或 `class` 声明行。';
      } else {
        systemPrompt =
          "你是 TypeScript/JavaScript JSDoc/TSDoc 文档注释引擎。请只输出 `/** ... */` 格式的简体中文规范文档注释（含 `@param` 与 `@returns`），不要重复输出函数或类声明本体。";
      }
      userPrompt = [
        `文件: ${action.relativePath} (${action.languageId})`,
        `目标声明签名:\n\`\`\`${action.languageId}\n${action.declaration?.signatureText ?? action.beforeText}\n\`\`\``,
        `完整声明实现参考:\n\`\`\`${action.languageId}\n${action.declaration?.snippetText ?? action.surroundingContext}\n\`\`\``,
      ].join("\n\n");
      break;
    }

    case "generate-unit-test": {
      const group = action.declaration?.languageGroup;
      if (group === "csharp") {
        systemPrompt =
          "你是 MistyBerry C# 单元测试专家。请使用简体中文说明并基于 xUnit (`[Fact]` / `[Theory]`) 生成高质量、覆盖正常路径与边界异常的单元测试代码。" +
          "所有生成的 C# 测试类与测试方法必须遵守 MistyBerry 门禁：在 `[Fact]` 特性上方提供三行格式中文 `<summary>` XML 注释（英文半角标点、末尾不加句号），且所有控制流使用显式 `{}` 花括号。";
      } else if (group === "python") {
        systemPrompt =
          "你是 Python 单元测试专家。请基于 `pytest` 生成覆盖核心逻辑与边界情况的简体中文说明与可直接运行的测试代码。";
      } else {
        systemPrompt =
          "你是前端与 TypeScript 单元测试专家。请基于 `Vitest` (`describe`, `it`, `expect`) 生成覆盖核心路径与边界条件的测试代码，严格遵守零 `any` 类型规范。";
      }
      userPrompt = [
        `文件: ${action.relativePath} (${action.languageId})`,
        `目标声明实现:\n\`\`\`${action.languageId}\n${action.declaration?.snippetText ?? action.beforeText}\n\`\`\``,
        `上下文参考:\n\`\`\`${action.languageId}\n${action.surroundingContext}\n\`\`\``,
      ].join("\n\n");
      break;
    }

    case "refactor-selection": {
      systemPrompt =
        `你是 MistyBerry Code 精准代码重构引擎。请严格按照用户的重构指令重写“选中的目标代码”。` +
        `保持与周围上下文一致的缩进和类型安全，只输出替换选中区域的最终代码本身（不要附加解释段落）。` +
        csharpRuleReminder;
      userPrompt = [
        `文件: ${action.relativePath} (${action.languageId})`,
        `用户重构指令: ${(customInstruction ?? "").trim() || "提升可读性、健壮性与类型清晰度，保持原有行为不变"}`,
        `周围代码上下文 (仅供只读参考):\n\`\`\`${action.languageId}\n${action.surroundingContext}\n\`\`\``,
        `选中的目标代码 (第 ${action.targetRange.startLineNumber}-${action.targetRange.endLineNumber} 行，请只输出此选中区域重构后的替换代码):\n\`\`\`${action.languageId}\n${action.beforeText}\n\`\`\``,
      ].join("\n\n");
      break;
    }

    case "explain-selection": {
      systemPrompt =
        "你是 MistyBerry Code 资深源码走读助手。请使用结构清晰的简体中文 Markdown 解释选中代码的核心职责、执行流程、关键边界条件及潜在改进点。";
      userPrompt = [
        `文件: ${action.relativePath} (${action.languageId})`,
        `选中代码 (第 ${action.targetRange.startLineNumber}-${action.targetRange.endLineNumber} 行):\n\`\`\`${action.languageId}\n${action.beforeText}\n\`\`\``,
        `周围代码上下文:\n\`\`\`${action.languageId}\n${action.surroundingContext}\n\`\`\``,
      ].join("\n\n");
      break;
    }
  }

  const combinedPrompt = `${systemPrompt}\n\n${userPrompt}`;
  return { systemPrompt, userPrompt, combinedPrompt };
}

export function computeUnifiedDiffLines(beforeText: string, afterText: string): UnifiedDiffLine[] {
  const oldLines = beforeText.length === 0 ? [] : beforeText.replace(/\r\n?/gu, "\n").split("\n");
  const newLines = afterText.length === 0 ? [] : afterText.replace(/\r\n?/gu, "\n").split("\n");

  const n = oldLines.length;
  const m = newLines.length;

  // Cap full DP matrix if huge snippet (> 600 lines) with prefix/suffix trimming first
  let prefix = 0;
  while (prefix < n && prefix < m && oldLines[prefix] === newLines[prefix]) {
    prefix++;
  }
  let suffix = 0;
  while (
    suffix < n - prefix &&
    suffix < m - prefix &&
    oldLines[n - 1 - suffix] === newLines[m - 1 - suffix]
  ) {
    suffix++;
  }

  const result: UnifiedDiffLine[] = [];
  for (let i = 0; i < prefix; i++) {
    result.push({
      kind: "context",
      oldLineNumber: i + 1,
      newLineNumber: i + 1,
      text: oldLines[i]!,
    });
  }

  const midN = n - prefix - suffix;
  const midM = m - prefix - suffix;

  if (midN * midM <= 250_000) {
    const width = midM + 1;
    const dp = new Int32Array((midN + 1) * width);
    for (let i = midN - 1; i >= 0; i--) {
      for (let j = midM - 1; j >= 0; j--) {
        if (oldLines[prefix + i] === newLines[prefix + j]) {
          dp[i * width + j] = dp[(i + 1) * width + (j + 1)]! + 1;
        } else {
          const down = dp[(i + 1) * width + j]!;
          const right = dp[i * width + (j + 1)]!;
          dp[i * width + j] = down >= right ? down : right;
        }
      }
    }

    let i = 0;
    let j = 0;
    while (i < midN && j < midM) {
      if (oldLines[prefix + i] === newLines[prefix + j]) {
        result.push({
          kind: "context",
          oldLineNumber: prefix + i + 1,
          newLineNumber: prefix + j + 1,
          text: oldLines[prefix + i]!,
        });
        i++;
        j++;
      } else if (dp[(i + 1) * width + j]! >= dp[i * width + (j + 1)]!) {
        result.push({
          kind: "remove",
          oldLineNumber: prefix + i + 1,
          newLineNumber: null,
          text: oldLines[prefix + i]!,
        });
        i++;
      } else {
        result.push({
          kind: "add",
          oldLineNumber: null,
          newLineNumber: prefix + j + 1,
          text: newLines[prefix + j]!,
        });
        j++;
      }
    }
    while (i < midN) {
      result.push({
        kind: "remove",
        oldLineNumber: prefix + i + 1,
        newLineNumber: null,
        text: oldLines[prefix + i]!,
      });
      i++;
    }
    while (j < midM) {
      result.push({
        kind: "add",
        oldLineNumber: null,
        newLineNumber: prefix + j + 1,
        text: newLines[prefix + j]!,
      });
      j++;
    }
  } else {
    for (let i = 0; i < midN; i++) {
      result.push({
        kind: "remove",
        oldLineNumber: prefix + i + 1,
        newLineNumber: null,
        text: oldLines[prefix + i]!,
      });
    }
    for (let j = 0; j < midM; j++) {
      result.push({
        kind: "add",
        oldLineNumber: null,
        newLineNumber: prefix + j + 1,
        text: newLines[prefix + j]!,
      });
    }
  }

  for (let k = 0; k < suffix; k++) {
    const oldIdx = n - suffix + k;
    const newIdx = m - suffix + k;
    result.push({
      kind: "context",
      oldLineNumber: oldIdx + 1,
      newLineNumber: newIdx + 1,
      text: oldLines[oldIdx]!,
    });
  }

  return result;
}

const PRETTIER_EXTENSION_PARSERS: Record<string, string> = {
  js: "babel",
  cjs: "babel",
  mjs: "babel",
  jsx: "babel",
  ts: "babel-ts",
  mts: "babel-ts",
  cts: "babel-ts",
  tsx: "babel-ts",
  json: "json",
  jsonc: "jsonc",
  json5: "json5",
  css: "css",
  scss: "scss",
  less: "less",
  html: "html",
  htm: "html",
  vue: "vue",
  yaml: "yaml",
  yml: "yaml",
  md: "markdown",
  markdown: "markdown",
  graphql: "graphql",
  gql: "graphql",
};

const PRETTIER_LANGUAGE_PARSERS: Record<string, string> = {
  javascript: "babel",
  javascriptreact: "babel",
  typescript: "babel-ts",
  typescriptreact: "babel-ts",
  json: "json",
  jsonc: "jsonc",
  css: "css",
  scss: "scss",
  less: "less",
  html: "html",
  vue: "vue",
  yaml: "yaml",
  markdown: "markdown",
  graphql: "graphql",
};

export function resolvePrettierParser(relativePath: string, languageId?: string): string | null {
  const ext = relativePath.includes(".")
    ? (relativePath.split(".").pop()?.toLowerCase() ?? "")
    : "";
  if (ext && Object.hasOwn(PRETTIER_EXTENSION_PARSERS, ext)) {
    return PRETTIER_EXTENSION_PARSERS[ext]!;
  }
  const lang = (languageId ?? "").toLowerCase();
  if (lang && Object.hasOwn(PRETTIER_LANGUAGE_PARSERS, lang)) {
    return PRETTIER_LANGUAGE_PARSERS[lang]!;
  }
  return null;
}

export async function formatWithPrettierLazy(
  relativePath: string,
  source: string,
  options: { tabSize: number; insertSpaces: boolean; languageId?: string; eol?: "\n" | "\r\n" },
): Promise<string | null> {
  const parser = resolvePrettierParser(relativePath, options.languageId);
  if (!parser) {
    return null;
  }
  const [prettier, babel, estree, html, postcss, markdown, yaml, graphql] = await Promise.all([
    import("prettier/standalone"),
    import("prettier/plugins/babel"),
    import("prettier/plugins/estree"),
    import("prettier/plugins/html"),
    import("prettier/plugins/postcss"),
    import("prettier/plugins/markdown"),
    import("prettier/plugins/yaml"),
    import("prettier/plugins/graphql"),
  ]);
  const formatted = await prettier.format(source, {
    filepath: relativePath || undefined,
    parser,
    tabWidth: options.tabSize,
    useTabs: !options.insertSpaces,
    endOfLine: options.eol === "\r\n" ? "crlf" : "lf",
    plugins: [babel, estree, html, postcss, markdown, yaml, graphql],
  });
  return normalizeEol(formatted, options.eol ?? "\n");
}

export async function computeDocumentFormattingEdits(
  model: Pick<Monaco.editor.ITextModel, "getValue" | "getLanguageId" | "getEOL"> & {
    getFullModelRange(): Monaco.IRange;
  },
  params: {
    rootPath: string;
    relativePath: string;
    bridge?: LspRequestAdapter | null;
    tabSize: number;
    insertSpaces: boolean;
    isCurrent?: () => boolean;
  },
): Promise<Monaco.languages.TextEdit[]> {
  const { rootPath, relativePath, bridge, tabSize, insertSpaces } = params;

  if (params.isCurrent?.() === false) return [];
  if (bridge && bridge.currentState === "ready" && rootPath && relativePath) {
    try {
      const lspResult = await bridge.sendCustomRequest("textDocument/formatting", {
        textDocument: { uri: toFileUri(rootPath, relativePath) },
        options: { tabSize, insertSpaces },
      });
      if (params.isCurrent?.() === false) return [];
      if (Array.isArray(lspResult)) {
        // An empty edit list is an authoritative no-op, unlike null/unsupported.
        if (!lspResult.length) return [];
        const edits = parseLspTextEditList(lspResult);
        if (edits.length > 0) {
          return edits.map((edit) => ({
            range: {
              startLineNumber: edit.range.start.line + 1,
              startColumn: edit.range.start.character + 1,
              endLineNumber: edit.range.end.line + 1,
              endColumn: edit.range.end.character + 1,
            },
            text: edit.newText,
          }));
        }
      }
    } catch {
      // Fall back to Prettier when LSP server does not implement textDocument/formatting
    }
  }

  if (params.isCurrent?.() === false) return [];
  if (!resolvePrettierParser(relativePath, model.getLanguageId())) return [];
  const currentText = model.getValue();
  const eol: "\n" | "\r\n" = model.getEOL() === "\r\n" ? "\r\n" : "\n";
  const formatted = await formatWithPrettierLazy(relativePath, currentText, {
    tabSize,
    insertSpaces,
    languageId: model.getLanguageId(),
    eol,
  });
  if (params.isCurrent?.() === false || formatted === null || formatted === currentText) {
    return [];
  }
  return [
    {
      range: model.getFullModelRange(),
      text: formatted,
    },
  ];
}

export type MinimalDesktopAiHostClient = Pick<
  ReturnType<typeof createDesktopClient>,
  "aiAdmin" | "appBackend"
>;

export function createDefaultIdeAiInvoker(client: MinimalDesktopAiHostClient): IdeAiInvokeFn {
  return async (request: IdeAiCompletionRequest): Promise<string> => {
    if (request.signal?.aborted) {
      throw new Error(t("已取消 AI 生成", "AI generation cancelled"));
    }

    // Path 1: MistyBerry.AI configured chat models via desktop SDK aiAdmin
    try {
      const modelList = await client.aiAdmin.models();
      if (request.signal?.aborted) {
        throw new Error(t("已取消 AI 生成", "AI generation cancelled"));
      }
      const chatModel = modelList.items.find(
        (m) => m.enabled !== false && (!m.source || m.source === "ai"),
      );
      if (chatModel?.id) {
        const completion = await client.aiAdmin.complete({
          mode: "complete",
          model: chatModel.id,
          requiredCapabilities: "chat",
          scene: `mistyberry-code.${request.actionKind}`,
          messages: [
            { role: "System", parts: [{ type: "text", text: request.systemPrompt }] },
            { role: "User", parts: [{ type: "text", text: request.userPrompt }] },
          ],
        });
        if (request.signal?.aborted) {
          throw new Error(t("已取消 AI 生成", "AI generation cancelled"));
        }
        const replyText = (completion.message?.parts ?? [])
          .map((part) => (part.type === "text" && typeof part.text === "string" ? part.text : ""))
          .join("");
        if (replyText.trim()) {
          return replyText;
        }
      }
    } catch (err) {
      if (request.signal?.aborted) {
        throw err instanceof Error
          ? err
          : new Error(t("已取消 AI 生成", "AI generation cancelled"));
      }
      // Fall through to appBackend stateless completion (custom / codex / agy CLI engines)
    }

    // Path 2: MistyBerry Code appBackend stateless engine discovery + completion
    let chosenEngine = "custom";
    let chosenModel = "default";

    for (const candidateEngine of ["custom", "codex", "agy"] as const) {
      const catRes = await client.appBackend
        .request({
          method: "GET",
          path: "/engines",
          query: { engine: candidateEngine },
        })
        .catch(() => null);
      if (request.signal?.aborted) {
        throw new Error(t("已取消 AI 生成", "AI generation cancelled"));
      }
      if (!catRes || catRes.status < 200 || catRes.status >= 300) {
        continue;
      }
      const parsed = catRes.bodyText.trim()
        ? (JSON.parse(catRes.bodyText) as Record<string, unknown>)
        : null;
      const models = Array.isArray(parsed?.models) ? parsed.models : [];
      if (models.length > 0) {
        const defaultEntry =
          models.find((m) => isRecord(m) && m.isDefault === true && typeof m.id === "string") ??
          models.find((m) => isRecord(m) && typeof m.id === "string");
        if (isRecord(defaultEntry) && typeof defaultEntry.id === "string") {
          chosenEngine = candidateEngine;
          chosenModel = defaultEntry.id;
          break;
        }
      }
    }

    const draftRes = await client.appBackend.request({
      method: "POST",
      path: "/git/commit-draft",
      body: {
        input: {
          engine: chosenEngine,
          model: chosenModel,
          prompt: request.combinedPrompt,
        },
      },
    });
    if (request.signal?.aborted) {
      throw new Error(t("已取消 AI 生成", "AI generation cancelled"));
    }
    const body = draftRes.bodyText.trim()
      ? (JSON.parse(draftRes.bodyText) as Record<string, unknown>)
      : null;
    if (draftRes.status < 200 || draftRes.status >= 300) {
      const msg =
        typeof body?.message === "string"
          ? body.message
          : t(
              "MistyBerry AI 调用失败，请检查系统 AI 模型或本机 CLI 引擎配置",
              "MistyBerry AI failed. Check the model or local CLI configuration.",
            );
      throw new Error(msg);
    }
    const rawText = typeof body?.message === "string" ? body.message : "";
    if (!rawText.trim()) {
      throw new Error(
        t("AI 未返回有效内容，请稍后重试", "AI returned an empty response. Try again."),
      );
    }
    return rawText;
  };
}

let binderInstanceSeq = 1;

export function bindIdeActionsAndAi(
  api: typeof Monaco,
  editor: Monaco.editor.IStandaloneCodeEditor,
  options: BindIdeActionsAndAiOptions,
): Monaco.IDisposable {
  const instanceId = binderInstanceSeq++;
  const lspCommandId = `mistyberry.ide.applyLspCodeAction.${instanceId}`;
  const aiCommandId = `mistyberry.ide.invokeAiCodeAction.${instanceId}`;

  let disposed = false;
  let navigationId = 0;
  let formatId = 0;
  let renameId = 0;
  const commands = new Map<string, () => void | Promise<void>>();
  let registryTokenCounter = 1;

  const getRootPath = (): string =>
    typeof options.rootPath === "function" ? options.rootPath() : options.rootPath;

  const checkEditable = (): boolean =>
    !disposed &&
    options.isEditable?.() !== false &&
    !editor.getOption(api.editor.EditorOption.readOnly);

  // Requests and menu entries must stay bound to their original model, path,
  // language and revision. Two different tabs may have the same version id.
  function capture(model: Monaco.editor.ITextModel, token?: Monaco.CancellationToken) {
    if (
      disposed ||
      token?.isCancellationRequested ||
      editor.getModel() !== model ||
      model.isDisposed()
    )
      return null;
    const rootPath = getRootPath();
    const relativePath = options.resolveRelativePath(model);
    if (!relativePath) return null;
    const language = model.getLanguageId();
    const version = model.getVersionId();
    const matches = () =>
      !disposed &&
      !model.isDisposed() &&
      editor.getModel() === model &&
      getRootPath() === rootPath &&
      options.resolveRelativePath(model) === relativePath &&
      model.getLanguageId() === language;
    const current = () =>
      !token?.isCancellationRequested && matches() && model.getVersionId() === version;
    return { rootPath, relativePath, matches, current };
  }

  const getBridgeForModel = (model: Monaco.editor.ITextModel): LspRequestAdapter | null => {
    const rootPath = getRootPath();
    if (!rootPath) {
      return null;
    }
    const viaGetter = options.getLspBridge?.(model.getLanguageId(), rootPath);
    if (viaGetter) {
      return viaGetter;
    }
    return options.lspBridge ?? null;
  };

  const buildWorkspaceEditContext = (
    rootPath: string,
    canApply: () => boolean,
  ): ApplyWorkspaceEditsContext => ({
    canApply,
    rootPath,
    activeEditor: editor,
    inspectOpenTab: options.inspectOpenTab,
    findOpenModel: (relativePath, targetRoot) => {
      const found = options.findOpenModel?.(relativePath, targetRoot);
      if (found) {
        return found;
      }
      const currentModel = editor.getModel();
      if (currentModel && options.resolveRelativePath(currentModel) === relativePath) {
        return currentModel;
      }
      return null;
    },
    readFile: options.readFile,
    writeFile: options.writeFile,
    onDiskFilesModified: options.onDiskFilesModified,
  });

  const makeApplyAiEditClosure = (
    model: Monaco.editor.ITextModel,
    action: AiCodeActionDescriptor,
    current: () => boolean,
  ) => {
    return (rawOrFinalText: string): { ok: boolean; reason?: string } => {
      if (action.mode === "explain" || !current()) {
        return {
          ok: false,
          reason: t("目标文件已更改或关闭，请重新生成", "File changed or closed. Generate again."),
        };
      }
      if (!checkEditable()) {
        return {
          ok: false,
          reason: t(
            "当前文件为只读，无法应用 AI 修改",
            "Cannot apply AI changes to a read-only file",
          ),
        };
      }
      const eol = model.getEOL() === "\r\n" ? "\r\n" : "\n";
      const normalizedText = normalizeEol(rawOrFinalText, eol);
      editor.pushUndoStop();
      const applied = editor.executeEdits(`mistyberry.ai.${action.actionKind}`, [
        {
          range: action.targetRange,
          text: normalizedText,
          forceMoveMarkers: true,
        },
      ]);
      editor.pushUndoStop();
      editor.focus();
      if (!applied) {
        return { ok: false, reason: t("编辑器未能写入更改", "Editor rejected edits") };
      }
      return { ok: true };
    };
  };

  const runGotoImplementation = async (): Promise<void> => {
    const model = editor.getModel();
    const id = ++navigationId;
    const pos = editor.getPosition();
    if (!model || !pos) return;
    const source = capture(model);
    if (!source?.rootPath) return;
    const { relativePath, rootPath } = source;
    const current = () =>
      id === navigationId &&
      source.current() &&
      editor.getPosition()?.lineNumber === pos.lineNumber &&
      editor.getPosition()?.column === pos.column;
    const bridge = getBridgeForModel(model);
    if (!bridge || bridge.currentState !== "ready") {
      options.onNotify?.(
        "info",
        t(
          "当前语言服务尚未就绪，无法查询具体实现",
          "Implementation lookup requires a running language server",
        ),
      );
      return;
    }

    const word = model.getWordAtPosition(pos)?.word ?? `${relativePath}:${pos.lineNumber}`;
    try {
      const rawResult = await bridge.sendCustomRequest("textDocument/implementation", {
        textDocument: { uri: toFileUri(rootPath, relativePath) },
        position: { line: pos.lineNumber - 1, character: pos.column - 1 },
      });
      if (!current()) return;
      const locations = parseImplementationLocations(rawResult, rootPath);
      if (locations.length === 0) {
        options.onNotify?.(
          "info",
          t(`未找到「${word}」的具体实现`, `No implementations found for ${word}`),
        );
        return;
      }
      if (locations.length === 1) {
        await options.onOpenLocation(locations[0]!);
        return;
      }

      // Bound preview I/O and share a single read for hits in the same file.
      const previews = new Map<string, Promise<string[]>>();
      await Promise.all(
        locations.slice(0, 40).map(async (loc) => {
          const open =
            options.findOpenModel?.(loc.relativePath, rootPath) ??
            (relativePath === loc.relativePath ? model : null);
          if (open && !open.isDisposed()) {
            if (loc.lineNumber <= open.getLineCount())
              loc.preview = open.getLineContent(loc.lineNumber).trim();
            return;
          }
          if (!options.readFile) return;
          let lines = previews.get(loc.relativePath);
          if (!lines && previews.size < 10) {
            lines = options
              .readFile(rootPath, loc.relativePath)
              .then((disk) => (disk.isBinary ? [] : disk.content.split(/\r\n?|\n/u)))
              .catch(() => []);
            previews.set(loc.relativePath, lines);
          }
          if (lines) loc.preview = (await lines)[loc.lineNumber - 1]?.trim();
        }),
      );
      if (!current()) return;
      if (options.onPickImplementations) {
        options.onPickImplementations(locations, word);
        return;
      }
      options.onOpenModal?.({
        kind: "implementations",
        symbolName: word,
        items: locations,
      });
    } catch (err) {
      if (current())
        options.onNotify?.(
          "error",
          t("查询实现失败", "Implementation lookup failed") +
            (err instanceof Error ? " " + err.message : ""),
        );
    }
  };

  const runFormatDocument = async (): Promise<void> => {
    const model = editor.getModel();
    const source = model && capture(model);
    if (!model || !source) return;
    if (!checkEditable()) {
      options.onNotify?.(
        "warning",
        t("当前文件为只读，无法格式化文档", "Cannot format a read-only file"),
      );
      return;
    }
    const { relativePath, rootPath } = source;
    const id = ++formatId;
    const isCurrent = () => id === formatId && source.current() && checkEditable();
    const bridge = getBridgeForModel(model);
    const hasLsp = Boolean(bridge && bridge.currentState === "ready");
    const hasPrettier = Boolean(resolvePrettierParser(relativePath, model.getLanguageId()));

    if (!hasLsp && !hasPrettier) {
      options.onNotify?.(
        "info",
        t(
          "当前文件类型暂无可用的 LSP 或 Prettier 格式化器",
          "No LSP or Prettier formatter available for this file",
        ),
      );
      return;
    }

    const modelOpts = model.getOptions();

    try {
      const edits = await computeDocumentFormattingEdits(model, {
        rootPath,
        relativePath,
        bridge,
        tabSize: modelOpts.tabSize,
        insertSpaces: modelOpts.insertSpaces,
        isCurrent,
      });
      if (!isCurrent()) return;
      if (edits.length > 0) {
        editor.pushUndoStop();
        const applied = editor.executeEdits(
          "mistyberry.format",
          edits.map((e) => ({
            range: e.range,
            text: e.text,
            forceMoveMarkers: true,
          })),
        );
        editor.pushUndoStop();
        if (!applied) throw new Error(t("编辑器未能写入更改", "Editor rejected edits"));
      }
      editor.focus();
    } catch (err) {
      if (!isCurrent()) return;
      const firstLine =
        err instanceof Error
          ? (err.message.split("\n")[0] ?? err.message)
          : t("请检查语法错误", "Check for syntax errors");
      options.onNotify?.(
        "error",
        t(`格式化失败，已保留原文：${firstLine}`, `Formatting failed. ${firstLine}`),
      );
    }
  };

  const disposables: Monaco.IDisposable[] = [];

  // Monaco awaits the command result. Keep the promise alive through edits,
  // workspace/executeCommand and any follow-up WorkspaceEdit.
  for (const commandId of [lspCommandId, aiCommandId]) {
    disposables.push(
      api.editor.registerCommand(commandId, async (_accessor: unknown, key: unknown) => {
        if (typeof key !== "string" || !key.startsWith(commandId + "/")) return;
        const execute = commands.get(key);
        commands.delete(key);
        await execute?.();
      }),
    );
  }

  // Provider 1: Unified Alt+Enter CodeActionProvider (Upper: LSP Quick Fixes / Refactorings; Lower: ✨ MistyBerry AI)
  disposables.push(
    api.languages.registerCodeActionProvider("*", {
      async provideCodeActions(model, range, context, token) {
        const source = capture(model, token);
        if (!source?.rootPath) return undefined;
        const { rootPath, relativePath, current } = source;
        const keys: string[] = [];
        function remember(id: string, run: () => void | Promise<void>) {
          const key = id + "/" + registryTokenCounter++;
          keys.push(key);
          commands.set(key, run);
          return key;
        }
        const matchesKind = (kind: string) =>
          !context.only || kind === context.only || kind.startsWith(context.only + ".");
        const monacoActions: Monaco.languages.CodeAction[] = [];

        // Upper section: deterministic LSP Quick Fixes / Refactorings
        const bridge = getBridgeForModel(model);
        if (bridge && bridge.currentState === "ready" && checkEditable()) {
          const lspDiagnostics = context.markers.map((m) => ({
            range: {
              start: {
                line: Math.max(0, m.startLineNumber - 1),
                character: Math.max(0, m.startColumn - 1),
              },
              end: {
                line: Math.max(0, m.endLineNumber - 1),
                character: Math.max(0, m.endColumn - 1),
              },
            },
            severity:
              m.severity === api.MarkerSeverity.Error
                ? 1
                : m.severity === api.MarkerSeverity.Warning
                  ? 2
                  : m.severity === api.MarkerSeverity.Info
                    ? 3
                    : 4,
            code: typeof m.code === "string" ? m.code : m.code?.value,
            source: m.source,
            message: m.message,
          }));

          const rawLspActions = await bridge
            .sendCustomRequest("textDocument/codeAction", {
              textDocument: { uri: toFileUri(rootPath, relativePath) },
              range: {
                start: { line: range.startLineNumber - 1, character: range.startColumn - 1 },
                end: { line: range.endLineNumber - 1, character: range.endColumn - 1 },
              },
              context: {
                diagnostics: lspDiagnostics,
                ...(context.only ? { only: [context.only] } : {}),
                triggerKind: context.trigger === api.languages.CodeActionTriggerType.Invoke ? 1 : 2,
              },
            })
            .catch(() => null);

          if (!current()) return undefined;

          const parsedLsp = parseLspCodeActions(rawLspActions, rootPath);
          for (const item of parsedLsp) {
            const actionKind = item.kind || "quickfix";
            if (!matchesKind(actionKind) || !checkEditable()) {
              continue;
            }
            const tokenKey = remember(lspCommandId, async () => {
              const writable = () => current() && checkEditable();
              if (item.disabledReason || !writable()) return;
              try {
                if (item.edits.length) {
                  await applyWorkspaceTextEdits(
                    item.edits,
                    buildWorkspaceEditContext(rootPath, writable),
                    "mistyberry.lsp.codeAction",
                  );
                }
                // Our first edit may have advanced the model version.
                if (
                  !item.command ||
                  token.isCancellationRequested ||
                  !source.matches() ||
                  !checkEditable() ||
                  bridge.currentState !== "ready"
                )
                  return;
                const next = capture(model, token);
                if (!next) return;
                const result = await bridge.sendCustomRequest("workspace/executeCommand", {
                  command: item.command.command,
                  arguments: item.command.arguments,
                });
                const canApply = () => next.current() && checkEditable();
                if (!canApply()) return;
                const edits = parseLspWorkspaceEdit(result, rootPath);
                if (edits.length)
                  await applyWorkspaceTextEdits(
                    edits,
                    buildWorkspaceEditContext(rootPath, canApply),
                    "mistyberry.lsp.executeCommand",
                  );
              } catch (err) {
                if (
                  err instanceof WorkspaceWriteError ||
                  (!token.isCancellationRequested && source.matches())
                )
                  options.onNotify?.(
                    "error",
                    t("应用快速修复失败", "Quick fix failed") +
                      (err instanceof Error ? " " + err.message : ""),
                  );
              }
            });
            monacoActions.push({
              title: item.title,
              kind: actionKind,
              isPreferred: item.isPreferred,
              disabled: item.disabledReason,
              diagnostics: context.markers.length > 0 ? [...context.markers] : undefined,
              command: item.disabledReason
                ? undefined
                : {
                    id: lspCommandId,
                    title: item.title,
                    arguments: [tokenKey],
                  },
            });
          }
        }

        // Lower section: context-aware ✨ MistyBerry AI Smart Actions (zero AI network calls here!)
        if (matchesKind("mistyberry.ai")) {
          const allModelMarkers = api.editor.getModelMarkers({ resource: model.uri });
          const mergedMarkers = context.markers.length > 0 ? context.markers : allModelMarkers;
          const aiDescriptors = detectAiCodeContext(
            model,
            range,
            mergedMarkers,
            model.getLanguageId(),
            relativePath,
          );
          for (const aiItem of aiDescriptors) {
            if (aiItem.mode !== "explain" && !checkEditable()) {
              continue;
            }
            const tokenKey = remember(aiCommandId, () => {
              if (!current() || (aiItem.mode !== "explain" && !checkEditable())) return;
              const applyEdit = makeApplyAiEditClosure(model, aiItem, current);
              if (options.onInvokeAiAction) return options.onInvokeAiAction(aiItem, applyEdit);
              return options.onOpenModal?.({ kind: "ai", action: aiItem, applyEdit });
            });
            monacoActions.push({
              title: aiItem.title,
              kind: "mistyberry.ai",
              isAI: true,
              command: {
                id: aiCommandId,
                title: aiItem.title,
                arguments: [tokenKey],
              },
            });
          }
        }

        return {
          actions: monacoActions,
          dispose: () => {
            for (const key of keys) commands.delete(key);
          },
        };
      },
    }),
  );

  // Provider 2: LSP Implementation Provider (for native context menu / peek implementation)
  disposables.push(
    api.languages.registerImplementationProvider("*", {
      async provideImplementation(model, position, token) {
        const source = capture(model, token);
        if (!source) return undefined;
        const { rootPath, relativePath } = source;
        const bridge = getBridgeForModel(model);
        if (!relativePath || !rootPath || !bridge || bridge.currentState !== "ready") {
          return undefined;
        }
        const raw = await bridge
          .sendCustomRequest("textDocument/implementation", {
            textDocument: { uri: toFileUri(rootPath, relativePath) },
            position: { line: position.lineNumber - 1, character: position.column - 1 },
          })
          .catch(() => null);
        if (!source.current()) {
          return undefined;
        }
        const locations = parseImplementationLocations(raw, rootPath);
        if (locations.length === 0) {
          return undefined;
        }
        const first = locations[0]!;
        if (locations.length === 1 && first.relativePath === relativePath) {
          return {
            uri: model.uri,
            range: new api.Range(
              first.lineNumber,
              first.column,
              first.endLineNumber,
              first.endColumn,
            ),
          };
        }
        return undefined;
      },
    }),
  );

  // Provider 3: F2 Cross-file Rename Provider
  const scriptLanguages = ["typescript", "javascript", "typescriptreact", "javascriptreact"];
  const selector = [
    "csharp",
    ...scriptLanguages,
    "python",
    "go",
    "rust",
    "vue",
    "json",
    "jsonc",
    "css",
    "scss",
    "less",
    "html",
    "markdown",
    "yaml",
    "toml",
    "xml",
    "shell",
    "sql",
    "c",
    "cpp",
    "java",
    "*",
  ];
  const renameProvider: Monaco.languages.RenameProvider = {
    resolveRenameLocation(model, position, token) {
      if (!capture(model, token)) {
        return undefined;
      }
      if (!checkEditable()) {
        return {
          range: new api.Range(
            position.lineNumber,
            position.column,
            position.lineNumber,
            position.column,
          ),
          text: "",
          rejectReason: t("当前文件为只读，无法执行重命名", "Cannot rename in a read-only file"),
        };
      }
      const bridge = getBridgeForModel(model);
      if (!bridge || bridge.currentState !== "ready") {
        if (scriptLanguages.includes(model.getLanguageId())) return undefined;
        return {
          range: new api.Range(
            position.lineNumber,
            position.column,
            position.lineNumber,
            position.column,
          ),
          text: "",
          rejectReason: t(
            "当前语言服务尚未就绪，无法执行跨文件重命名",
            "Cross-file rename requires a running language server",
          ),
        };
      }
      const word = model.getWordAtPosition(position);
      if (!word) {
        return {
          range: new api.Range(
            position.lineNumber,
            position.column,
            position.lineNumber,
            position.column,
          ),
          text: "",
          rejectReason: t("请将光标置于可重命名的标识符上", "Place the cursor on an identifier"),
        };
      }
      return {
        range: new api.Range(
          position.lineNumber,
          word.startColumn,
          position.lineNumber,
          word.endColumn,
        ),
        text: word.word,
      };
    },

    async provideRenameEdits(model, position, newName, token) {
      const source = capture(model, token);
      if (!source) return undefined;
      const id = ++renameId;
      const current = () => id === renameId && source.current() && checkEditable();
      if (!checkEditable()) {
        return {
          edits: [],
          rejectReason: t("当前文件为只读，无法执行重命名", "Cannot rename in a read-only file"),
        };
      }
      const { rootPath, relativePath } = source;
      const bridge = getBridgeForModel(model);
      if (!rootPath || !relativePath || !bridge || bridge.currentState !== "ready") {
        if (scriptLanguages.includes(model.getLanguageId())) return undefined;
        return {
          edits: [],
          rejectReason: t(
            "当前语言服务尚未就绪，无法执行跨文件重命名",
            "Cross-file rename requires a running language server",
          ),
        };
      }

      const trimmedName = newName.trim();
      if (!trimmedName) {
        return { edits: [], rejectReason: t("新标识符名称不能为空", "Enter a new identifier") };
      }
      // Monaco tries the next provider on rejectReason. Once the host takes
      // ownership of F2, don't turn a failed operation into a local rename.
      const reportFailure = (message: string) => {
        options.onNotify?.("error", message);
        return { edits: [] };
      };
      let workspaceEdit: LspWorkspaceEdit | null;
      try {
        workspaceEdit = await bridge.requestRename(
          relativePath,
          position.lineNumber - 1,
          position.column - 1,
          trimmedName,
        );
      } catch (err) {
        if (!current()) return { edits: [] };
        return reportFailure(
          err instanceof Error ? err.message : t("LSP 重命名请求失败", "LSP rename request failed"),
        );
      }

      if (!current()) return { edits: [] };
      const fileEdits = workspaceFiles(workspaceEdit);
      if (fileEdits.length === 0) {
        return reportFailure(t("未找到可重命名的符号引用", "No references found to rename"));
      }

      try {
        const summary = await applyWorkspaceTextEdits(
          fileEdits,
          buildWorkspaceEditContext(rootPath, current),
          "mistyberry.rename",
        );
        if (source.matches() && id === renameId)
          options.onNotify?.("success", formatRenameSummary(summary));
        return { edits: [] };
      } catch (err) {
        if (!(err instanceof WorkspaceWriteError) && !current()) return { edits: [] };
        const message =
          err instanceof Error
            ? err.message
            : t("写入跨文件重命名变更失败", "Cross-file rename failed");
        return reportFailure(message);
      }
    },
  };
  let renameRegistration = api.languages.registerRenameProvider(selector, renameProvider);
  disposables.push({ dispose: () => renameRegistration.dispose() });
  // Monaco lazily installs its worker providers on first use. Equal scores prefer
  // the latest registration, so move our one provider after each worker setup.
  if (api.languages.onLanguage && api.languages.typescript) {
    const ts = api.languages.typescript;
    for (const [language, ready] of [
      ["typescript", ts.getTypeScriptWorker],
      ["javascript", ts.getJavaScriptWorker],
    ] as const) {
      disposables.push(
        api.languages.onLanguage(language, () => {
          void ready().then(
            () => {
              if (disposed) return;
              renameRegistration.dispose();
              renameRegistration = api.languages.registerRenameProvider(selector, renameProvider);
            },
            () => {
              /* The worker may be disabled. Keep the host provider. */
            },
          );
        }),
      );
    }
  }

  // Provider 4: DocumentFormattingEditProvider (LSP textDocument/formatting + Prettier fallback)
  disposables.push(
    api.languages.registerDocumentFormattingEditProvider(selector, {
      displayName: "MistyBerry Code Formatter",
      async provideDocumentFormattingEdits(model, fmtOptions, token) {
        const source = capture(model, token);
        if (!source || !checkEditable()) return [];
        const { rootPath, relativePath } = source;
        const id = ++formatId;
        const isCurrent = () => id === formatId && source.current() && checkEditable();
        const edits = await computeDocumentFormattingEdits(model, {
          rootPath,
          relativePath,
          bridge: getBridgeForModel(model),
          tabSize: fmtOptions.tabSize,
          insertSpaces: fmtOptions.insertSpaces,
          isCurrent,
        }).catch(() => []);
        if (!isCurrent()) {
          return [];
        }
        return edits;
      },
    }),
  );

  // Keybindings & Editor Actions (IDEA / Rider shortcuts)
  // 1) Alt+Enter -> Unified Quick Fix + ✨ MistyBerry AI Smart Actions
  disposables.push(
    editor.addAction({
      id: `mistyberry.ide.altEnterQuickFix.${instanceId}`,
      label: t("快速修复与 MistyBerry AI 动作 (Alt+Enter)", "Quick Fix and MistyBerry AI (Alt+Enter)"),
      keybindings: [api.KeyMod.Alt | api.KeyCode.Enter],
      contextMenuGroupId: "1_modification",
      contextMenuOrder: 1.1,
      run: (ed) => {
        ed.focus();
        ed.trigger("mistyberry.ide", "editor.action.quickFix", null);
      },
    }),
  );

  // 2) Ctrl+Alt+B -> Goto Implementation
  disposables.push(
    editor.addAction({
      id: `mistyberry.ide.gotoImplementation.${instanceId}`,
      label: t("转到具体实现 (Ctrl+Alt+B)", "Go to Implementation (Ctrl+Alt+B)"),
      keybindings: [api.KeyMod.CtrlCmd | api.KeyMod.Alt | api.KeyCode.KeyB],
      contextMenuGroupId: "navigation",
      contextMenuOrder: 1.3,
      run: runGotoImplementation,
    }),
  );

  // 3) Ctrl+Alt+L -> Reformat Code (LSP + Prettier fallback)
  disposables.push(
    editor.addAction({
      id: `mistyberry.ide.formatDocument.${instanceId}`,
      label: t("格式化代码文档 (Ctrl+Alt+L)", "Format Document (Ctrl+Alt+L)"),
      keybindings: [api.KeyMod.CtrlCmd | api.KeyMod.Alt | api.KeyCode.KeyL],
      contextMenuGroupId: "1_modification",
      contextMenuOrder: 1.4,
      run: runFormatDocument,
    }),
  );

  return {
    dispose() {
      disposed = true;
      commands.clear();
      for (const item of disposables) {
        item.dispose();
      }
      disposables.length = 0;
    },
  };
}
