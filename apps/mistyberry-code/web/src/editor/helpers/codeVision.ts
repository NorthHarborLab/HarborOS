import { parse } from "@babel/parser";
import type { Node as BabelNode } from "@babel/types";
import { watch } from "vue";
import { inspectVue } from "./vueScript";
import type * as Monaco from "monaco-editor";
import { fromFileUri, toFileUri } from "./lspClient";

export type CodeVisionLocale = "zh-CN" | "en-US";

export interface GitBlameLineDto {
  line: number;
  sha: string;
  shortSha: string;
  author: string;
  authorTimeUnix: number;
  summary: string;
  uncommitted: boolean;
}

export interface GitBlameResponseDto {
  path: string;
  isTracked: boolean;
  lines: GitBlameLineDto[];
}

export interface SymbolBlameSummary {
  hasUncommitted: boolean;
  allUncommitted: boolean;
  latestSha: string;
  shortSha: string;
  author: string;
  authors: string[];
  extraAuthorCount: number;
  authorTimeUnix: number;
  relativeTime: string;
  summary: string;
  label: string;
  tooltip: string;
}

export type CodeVisionSymbolCategory =
  | "class"
  | "interface"
  | "struct"
  | "enum"
  | "method"
  | "constructor"
  | "property"
  | "function";

export interface CodeVisionSymbol {
  id: string;
  name: string;
  /** LSP SymbolKind: Class=5, Method=6, Property=7, Constructor=9, Enum=10, Interface=11, Function=12, Struct=23 */
  kind: number;
  category: CodeVisionSymbolCategory;
  containerName?: string;
  /** 1-based inclusive start line of declaration/body */
  startLine: number;
  /** 1-based inclusive end line of declaration/body */
  endLine: number;
  /** 1-based line of identifier for LSP references/implementation */
  selectionLine: number;
  /** 1-based column of identifier for LSP references/implementation */
  selectionColumn: number;
  /** True for interfaces, interface members, and abstract/virtual classes or methods */
  supportsImplementations: boolean;
  source: "lsp" | "fallback";
}

export interface CodeVisionLocationItem {
  uri: string;
  relativePath: string;
  /** 1-based start line */
  line: number;
  /** 1-based start column */
  column: number;
  /** 1-based end line */
  endLine: number;
  /** 1-based end column */
  endColumn: number;
}

export interface CodeVisionPeekLocationsPayload {
  mode: "locations";
  title: string;
  symbolName: string;
  kind: "references" | "implementations";
  rootPath: string;
  sourceRelativePath: string;
  sourceLine: number;
  locations: CodeVisionLocationItem[];
}

export interface CodeVisionPeekCommitPayload {
  mode: "commit";
  sha: string;
  shortSha: string;
  author: string;
  authors: string[];
  extraAuthorCount: number;
  authorTimeUnix: number;
  summary: string;
  symbolName: string;
  rootPath: string;
  relativePath: string;
  line: number;
  hasUncommitted: boolean;
}

export type CodeVisionPeekRequest = CodeVisionPeekLocationsPayload | CodeVisionPeekCommitPayload;

export interface CodeVisionLspAdapter {
  readonly currentState: string;
  sendCustomRequest(method: string, params: unknown): Promise<unknown>;
}

export interface CodeVisionEnabledOptions {
  references: boolean;
  gitBlame: boolean;
}

export interface CodeVisionModelTarget {
  rootPath: string;
  relativePath: string;
  languageId?: string;
}

export interface BindCodeVisionOptions {
  isDirty?: (target: CodeVisionModelTarget) => boolean;
  /** Maps a Monaco text model to workspace rootPath & relativePath; return null to ignore model. */
  resolveModel: (model: Monaco.editor.ITextModel) => CodeVisionModelTarget | null;
  /** Returns an active host LSP bridge when available for the target file. */
  getLspBridge?: (target: CodeVisionModelTarget) => CodeVisionLspAdapter | null | undefined;
  /** Fetches Git blame metadata for the target file (`GET /git/blame`). */
  fetchGitBlame?: (
    target: CodeVisionModelTarget,
  ) => Promise<GitBlameResponseDto | null | undefined>;
  /** Reactive object or getter controlling References and Git Blame lenses. */
  enabled?: CodeVisionEnabledOptions | (() => CodeVisionEnabledOptions);
  /** Edit debounce window in milliseconds before re-querying Code Vision (default 500ms). */
  debounceMs?: number;
  /** Maximum concurrent LSP reference/implementation requests in resolveCodeLens (default 3). */
  maxConcurrency?: number;
  /** Include single-line auto-properties (default false to avoid DTO noise). */
  includeSingleLineProperties?: boolean;
  /** Optional clock provider in epoch ms. */
  now?: () => number;
  /** Optional locale override ("zh-CN" | "en-US") or getter. */
  locale?: CodeVisionLocale | (() => string);
  /** Callback invoked when clicking `N 个引用` or `M 个实现`. */
  onPeekLocations?: (payload: CodeVisionPeekLocationsPayload) => void;
  /** Callback invoked when clicking Git Author lens. */
  onPeekCommit?: (payload: CodeVisionPeekCommitPayload) => void;
}

export interface CodeVisionController extends Monaco.IDisposable {
  /** Immediately triggers Monaco to refresh CodeLenses. */
  refresh(): void;
  /** Invalidates cached Git blame (for one file or all files) and refreshes CodeLenses. */
  invalidateBlame(relativePath?: string): void;
  /** Clears all symbol, reference, implementation, and blame caches. */
  clearCaches(): void;
}

export interface CancellableToken {
  readonly isCancellationRequested: boolean;
  onCancellationRequested?: (listener: () => void) => { dispose(): void } | void;
}

export class CodeVisionCancelledError extends Error {
  constructor() {
    super("Code Vision request cancelled");
    this.name = "CodeVisionCancelledError";
  }
}

export interface ConcurrencyLimiter {
  readonly activeCount: number;
  readonly pendingCount: number;
  run<T>(factory: () => Promise<T>, token?: CancellableToken): Promise<T>;
}

interface LimiterQueueEntry {
  start: () => void;
  cancel: () => void;
}

/**
 * Creates a cancellation-aware async concurrency limiter (default limit 3).
 * Off-screen CodeLenses cancelled while queued are evicted before issuing any LSP request.
 */
export function createConcurrencyLimiter(maxConcurrency = 3): ConcurrencyLimiter {
  const limit = Number.isFinite(maxConcurrency) ? Math.max(1, Math.floor(maxConcurrency)) : 3;
  let active = 0;
  const queue: LimiterQueueEntry[] = [];

  const pump = (): void => {
    while (active < limit && queue.length > 0) {
      const next = queue.shift();
      if (!next) {
        break;
      }
      active++;
      next.start();
    }
  };

  return {
    get activeCount(): number {
      return active;
    },
    get pendingCount(): number {
      return queue.length;
    },
    run<T>(factory: () => Promise<T>, token?: CancellableToken): Promise<T> {
      if (token?.isCancellationRequested) {
        return Promise.reject(new CodeVisionCancelledError());
      }

      return new Promise<T>((resolve, reject) => {
        const entry: LimiterQueueEntry = {
          start() {
            // Keep the slot until the transport settles, even if its caller left.
            Promise.resolve()
              .then(() => {
                if (token?.isCancellationRequested) throw new CodeVisionCancelledError();
                return factory();
              })
              .then(resolve, reject)
              .finally(() => {
                subscription?.dispose();
                active--;
                pump();
              });
          },
          cancel() {
            queueMicrotask(() => subscription?.dispose());
            const index = queue.indexOf(entry);
            if (index >= 0) queue.splice(index, 1);
            reject(new CodeVisionCancelledError());
          },
        };
        queue.push(entry);
        const subscription = token?.onCancellationRequested?.(entry.cancel);
        pump();
      });
    },
  };
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

export function resolveCodeVisionLocale(
  locale?: CodeVisionLocale | (() => string),
): CodeVisionLocale {
  const raw = typeof locale === "function" ? locale() : locale;
  if (raw) {
    return /^en(?:-|$)/i.test(raw) ? "en-US" : "zh-CN";
  }
  if (typeof document !== "undefined" && /^en(?:-|$)/i.test(document.documentElement.lang)) {
    return "en-US";
  }
  return "zh-CN";
}

const SYMBOL_KIND_CATEGORY: Readonly<Record<number, CodeVisionSymbolCategory>> = {
  5: "class",
  6: "method",
  7: "property",
  9: "constructor",
  10: "enum",
  11: "interface",
  12: "function",
  23: "struct",
};

interface RawPos {
  line: number;
  character: number;
}

interface RawRange {
  start: RawPos;
  end: RawPos;
}

function parseRawPosition(value: unknown): RawPos | null {
  if (
    !isRecord(value) ||
    typeof value.line !== "number" ||
    typeof value.character !== "number" ||
    !Number.isFinite(value.line) ||
    !Number.isFinite(value.character)
  ) {
    return null;
  }
  return {
    line: Math.max(0, Math.floor(value.line)),
    character: Math.max(0, Math.floor(value.character)),
  };
}

function parseRawRange(value: unknown): RawRange | null {
  if (!isRecord(value)) {
    return null;
  }
  const start = parseRawPosition(value.start);
  const end = parseRawPosition(value.end);
  if (!start || !end) {
    return null;
  }
  return { start, end };
}

function escapeRegExp(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}

function cleanSymbolDisplayName(rawName: string): string {
  const trimmed = rawName.trim();
  if (!trimmed) {
    return trimmed;
  }
  const parenIdx = trimmed.indexOf("(");
  return parenIdx > 0 ? trimmed.slice(0, parenIdx).trim() : trimmed;
}

function refineIdentifierPosition(
  name: string,
  fallbackLine: number,
  fallbackColumn: number,
  endLine: number,
  lines?: readonly string[],
): { line: number; column: number } {
  if (!lines || lines.length === 0) {
    return { line: fallbackLine, column: fallbackColumn };
  }
  const bareName = cleanSymbolDisplayName(name).split(".").pop() ?? "";
  if (!bareName || !/^[A-Za-z_$#][\w$]*$/.test(bareName)) {
    return { line: fallbackLine, column: fallbackColumn };
  }
  const pattern = new RegExp(`\\b${escapeRegExp(bareName)}\\b`);
  const maxSearchLine = Math.min(lines.length, Math.min(endLine, fallbackLine + 4));
  for (let lineNum = fallbackLine; lineNum <= maxSearchLine; lineNum++) {
    const lineText = lines[lineNum - 1] ?? "";
    // Check if fallbackColumn already points directly to bareName on fallbackLine
    if (
      lineNum === fallbackLine &&
      lineText.slice(fallbackColumn - 1, fallbackColumn - 1 + bareName.length) === bareName
    ) {
      return { line: fallbackLine, column: fallbackColumn };
    }
    const match = pattern.exec(lineText);
    if (match && typeof match.index === "number") {
      return { line: lineNum, column: match.index + 1 };
    }
  }
  return { line: fallbackLine, column: fallbackColumn };
}

function detectSupportsImplementations(
  kind: number,
  parentKind: number | undefined,
  startLine: number,
  selectionLine: number,
  lines?: readonly string[],
): boolean {
  if (kind === 11 || parentKind === 11) {
    return true;
  }
  if (kind !== 5 && kind !== 6 && kind !== 7) {
    return false;
  }
  if (!lines || lines.length === 0) {
    return false;
  }
  for (let line = startLine; line <= Math.min(lines.length, selectionLine); line++) {
    const text = lines[line - 1] ?? "";
    if (
      /\b(?:abstract|virtual|interface)\b/.test(text) ||
      /\bclass\s+\w+\s*\([^)]*\b(?:ABC|Protocol)\b/.test(text)
    )
      return true;
  }
  for (let line = selectionLine - 1; line >= 1; line--) {
    const text = lines[line - 1]?.trim() ?? "";
    if (text && !text.startsWith("@") && !text.startsWith("#")) break;
    if (/^@(?:\w+\.)*abstractmethod\b/.test(text)) return true;
  }
  return false;
}

export interface ParseSymbolsOptions {
  expectedUri?: string;
  lines?: readonly string[];
  includeSingleLineProperties?: boolean;
}

/**
 * Parses LSP `textDocument/documentSymbol` responses supporting both
 * hierarchical `DocumentSymbol[]` and flat `SymbolInformation[]`.
 */
export function parseLspDocumentSymbols(
  raw: unknown,
  options: ParseSymbolsOptions = {},
): CodeVisionSymbol[] {
  if (!Array.isArray(raw) || raw.length === 0) {
    return [];
  }

  const collected: CodeVisionSymbol[] = [];
  const seenKeys = new Set<string>();
  const lineCount = options.lines?.length ?? Number.MAX_SAFE_INTEGER;
  const include1LineProps = options.includeSingleLineProperties === true;

  const pushSymbol = (
    name: string,
    kind: number,
    startLine: number,
    endLine: number,
    selectionLine: number,
    selectionColumn: number,
    containerName: string | undefined,
    parentKind: number | undefined,
  ): void => {
    const category = SYMBOL_KIND_CATEGORY[kind];
    if (!category) {
      return;
    }
    const clampedStart = Math.max(1, Math.min(lineCount, startLine));
    const clampedEnd = Math.max(clampedStart, Math.min(lineCount, endLine));
    if (kind === 7 && clampedEnd <= clampedStart && !include1LineProps) {
      return;
    }
    const clampedSelLine = Math.max(clampedStart, Math.min(clampedEnd, selectionLine));
    const refined = refineIdentifierPosition(
      name,
      clampedSelLine,
      Math.max(1, selectionColumn),
      clampedEnd,
      options.lines,
    );
    const dedupeKey = `${kind}:${refined.line}:${refined.column}:${name}`;
    if (seenKeys.has(dedupeKey)) {
      return;
    }
    seenKeys.add(dedupeKey);
    collected.push({
      id: `lsp:${dedupeKey}`,
      name: cleanSymbolDisplayName(name) || name.trim(),
      kind,
      category,
      containerName,
      startLine: clampedStart,
      endLine: clampedEnd,
      selectionLine: refined.line,
      selectionColumn: refined.column,
      supportsImplementations: detectSupportsImplementations(
        kind,
        parentKind,
        clampedStart,
        refined.line,
        options.lines,
      ),
      source: "lsp",
    });
  };

  const visitDocumentSymbol = (
    node: Record<string, unknown>,
    containerName?: string,
    parentKind?: number,
  ): void => {
    const rawName = typeof node.name === "string" ? node.name.trim() : "";
    const kind = typeof node.kind === "number" ? node.kind : -1;
    const range = parseRawRange(node.range);
    const selectionRange = parseRawRange(node.selectionRange) ?? range;

    if (rawName && range && selectionRange) {
      pushSymbol(
        rawName,
        kind,
        range.start.line + 1,
        range.end.line + (range.end.character === 0 ? 0 : 1),
        selectionRange.start.line + 1,
        selectionRange.start.character + 1,
        containerName,
        parentKind,
      );
    }

    const category = SYMBOL_KIND_CATEGORY[kind];
    const isExecutableLeaf =
      category === "method" ||
      category === "constructor" ||
      category === "function" ||
      category === "property";

    if (!isExecutableLeaf && Array.isArray(node.children)) {
      const nextContainer =
        category === "class" ||
        category === "interface" ||
        category === "struct" ||
        category === "enum"
          ? cleanSymbolDisplayName(rawName) || containerName
          : containerName;
      for (const child of node.children) {
        if (isRecord(child)) {
          visitDocumentSymbol(child, nextContainer, kind);
        }
      }
    }
  };

  for (const entry of raw) {
    if (!isRecord(entry)) {
      continue;
    }
    if (isRecord(entry.location)) {
      // Flat SymbolInformation
      const locUri = typeof entry.location.uri === "string" ? entry.location.uri : "";
      if (options.expectedUri && locUri && locUri !== options.expectedUri) {
        continue;
      }
      const rawName = typeof entry.name === "string" ? entry.name.trim() : "";
      const kind = typeof entry.kind === "number" ? entry.kind : -1;
      const range = parseRawRange(entry.location.range);
      const containerName =
        typeof entry.containerName === "string" && entry.containerName.trim()
          ? entry.containerName.trim()
          : undefined;
      if (rawName && range) {
        pushSymbol(
          rawName,
          kind,
          range.start.line + 1,
          range.end.line + (range.end.character === 0 ? 0 : 1),
          range.start.line + 1,
          range.start.character + 1,
          containerName,
          undefined,
        );
      }
    } else {
      visitDocumentSymbol(entry);
    }
  }

  return collected.sort(
    (a, b) => a.selectionLine - b.selectionLine || a.selectionColumn - b.selectionColumn,
  );
}

/**
 * Masks comments and string literals with spaces while preserving exact line breaks
 * and column indices so brace matching and declaration regexes stay fast and accurate.
 */
function maskCStyleCommentsAndStrings(source: string): string {
  const chars = source.split(""); // Monaco columns count UTF-16 code units.
  const len = chars.length;
  let i = 0;

  while (i < len) {
    const ch = chars[i];
    const next = chars[i + 1];

    // Single-line comment //
    if (ch === "/" && next === "/") {
      chars[i] = " ";
      chars[i + 1] = " ";
      i += 2;
      while (i < len && chars[i] !== "\n" && chars[i] !== "\r") {
        chars[i] = " ";
        i++;
      }
      continue;
    }

    // Block comment /* ... */
    if (ch === "/" && next === "*") {
      chars[i] = " ";
      chars[i + 1] = " ";
      i += 2;
      while (i < len) {
        if (chars[i] === "*" && chars[i + 1] === "/") {
          chars[i] = " ";
          chars[i + 1] = " ";
          i += 2;
          break;
        }
        if (chars[i] !== "\n" && chars[i] !== "\r") {
          chars[i] = " ";
        }
        i++;
      }
      continue;
    }

    // Raw literals use a matching run of at least three quotes. Interpolation
    // dollars need no special handling since the entire literal is opaque.
    if (ch === '"' && source.startsWith('"""', i)) {
      let end = i + 3;
      while (source[end] === '"') end++;
      const delimiter = source.slice(i, end);
      const close = source.indexOf(delimiter, end);
      const stop = close < 0 ? len : close + delimiter.length;
      while (i < stop) {
        if (chars[i] !== "\n" && chars[i] !== "\r") chars[i] = " ";
        i++;
      }
      continue;
    }

    // C# verbatim string @"..." or $@"..." or @$"..."
    if (
      (ch === "@" && next === '"') ||
      (((ch === "$" && next === "@") || (ch === "@" && next === "$")) && chars[i + 2] === '"')
    ) {
      const prefixLen = next === '"' ? 2 : 3;
      for (let k = 0; k < prefixLen; k++) {
        chars[i + k] = " ";
      }
      i += prefixLen;
      while (i < len) {
        if (chars[i] === '"' && chars[i + 1] === '"') {
          chars[i] = " ";
          chars[i + 1] = " ";
          i += 2;
          continue;
        }
        if (chars[i] === '"') {
          chars[i] = " ";
          i++;
          break;
        }
        if (chars[i] !== "\n" && chars[i] !== "\r") {
          chars[i] = " ";
        }
        i++;
      }
      continue;
    }

    // Unfinished ordinary strings cannot continue onto the next line.
    if (ch === '"' || ch === "'") {
      const quote = ch;
      chars[i] = " ";
      i++;
      while (i < len && chars[i] !== "\n" && chars[i] !== "\r") {
        if (chars[i] === "\\") {
          chars[i] = " ";
          if (i + 1 < len && chars[i + 1] !== "\n" && chars[i + 1] !== "\r") {
            chars[i + 1] = " ";
            i += 2;
            continue;
          }
          i++;
          continue;
        }
        if (chars[i] === quote) {
          chars[i] = " ";
          i++;
          break;
        }
        if (chars[i] !== "\n" && chars[i] !== "\r") {
          chars[i] = " ";
        }
        i++;
      }
      continue;
    }

    i++;
  }

  return chars.join("");
}

function fallbackSymbol(
  name: string,
  kind: number,
  startLine: number,
  endLine: number,
  selectionLine: number,
  selectionColumn: number,
  supportsImplementations: boolean,
  containerName?: string,
): CodeVisionSymbol {
  return {
    id: "fallback:" + [kind, selectionLine, selectionColumn, name].join(":"),
    name,
    kind,
    category: SYMBOL_KIND_CATEGORY[kind]!,
    containerName,
    startLine,
    endLine,
    selectionLine,
    selectionColumn,
    supportsImplementations,
    source: "fallback",
  };
}

function extractCSharpFallbackSymbols(
  text: string,
  includeSingleLineProperties = false,
): CodeVisionSymbol[] {
  const masked = maskCStyleCommentsAndStrings(text);
  const symbols: CodeVisionSymbol[] = [];
  const starts = [0];
  const lineAt = (offset: number) => {
    let lo = 0;
    let hi = starts.length;
    while (lo + 1 < hi) {
      const mid = (lo + hi) >>> 1;
      if (starts[mid]! <= offset) lo = mid;
      else hi = mid;
    }
    return lo + 1;
  };

  // Only inspect headers between member boundaries. Parenthesized defaults,
  // attributes and object initializers must not start a new type/member scope.
  const scopes: (CodeVisionSymbol | undefined)[] = [];
  let start = 0;
  let depth = 0;
  let assignment = -1;
  let initializerDepth = 0;

  function declaration(end: number, block: boolean): CodeVisionSymbol | undefined {
    const parent = scopes.at(-1);
    if (parent && ![5, 11, 23].includes(parent.kind)) return;
    const header = masked.slice(start, assignment < 0 ? end : assignment);
    const prefix = /^(?:\s|\[[^\]]*\]|#[^\n]*\n)*/.exec(header)?.[0] ?? "";
    const body = header.slice(prefix.length);
    const type =
      /^(?:(?:public|private|protected|internal|file|static|abstract|sealed|partial|readonly|ref|unsafe|new)\s+)*(record\s+struct|record\s+class|record|class|interface|struct|enum)\s+(@?\w+)/.exec(
        body,
      );
    let kind: number;
    let name: string;
    let offset: number;
    if (type?.[2]) {
      const keyword = type[1]?.replace(/\s+/g, " ");
      kind =
        keyword === "interface"
          ? 11
          : keyword === "enum"
            ? 10
            : keyword === "struct" || keyword === "record struct"
              ? 23
              : 5;
      name = type[2];
      offset = type[0].length - name.length;
    } else {
      if (!parent || (assignment >= 0 && masked[assignment + 1] !== ">")) return;
      const signature = body.replace(
        /^(?:(?:public|private|protected|internal|static|virtual|override|abstract|sealed|async|extern|unsafe|new|partial|readonly|required)\s+)*/,
        "",
      );
      if (/^(?:delegate|event|const)\b/.test(signature)) return;
      // A tuple return type can precede the method's parameter list.
      const params = signature.indexOf(
        "(",
        signature.startsWith("(") ? signature.indexOf(")") + 1 : 0,
      );
      const before = (params < 0 ? signature : signature.slice(0, params)).trimEnd();
      const member = /(@?[A-Za-z_]\w*)\s*(?:<[^<>]*>)?$/.exec(before);
      if (!member?.[1]) return;
      name = member[1];
      if (params >= 0 && before === parent.name) kind = 9;
      else {
        if (!member.index || !/[\s.]$/.test(before.slice(0, member.index))) return;
        if (params < 0 && !block && assignment < 0) return;
        kind = params < 0 ? 7 : 6;
      }
      offset = body.length - signature.length + member.index;
    }

    const identifier = start + prefix.length + offset;
    const line = lineAt(identifier);
    const symbol = fallbackSymbol(
      name,
      kind,
      lineAt(start + prefix.length),
      starts.length,
      line,
      identifier - starts[line - 1]! + 1,
      kind === 11 ||
        (kind !== 9 &&
          (parent?.kind === 11 || /\b(?:abstract|virtual)\b/.test(body.slice(0, offset)))),
      parent?.name,
    );
    symbols.push(symbol);
    return symbol;
  }

  for (let i = 0; i < masked.length; i++) {
    const ch = masked[i];
    if (ch === "\n") starts.push(i + 1);
    if (ch === "(" || ch === "[") depth++;
    if (ch === ")" || ch === "]") depth = Math.max(0, depth - 1);
    if (depth) continue;
    if (ch === "=" && assignment < 0) assignment = i;
    if (ch === "{" && assignment >= 0) initializerDepth++;
    if (initializerDepth) {
      if (ch === "}") initializerDepth--;
      continue;
    }
    if (ch === "}") {
      const symbol = scopes.pop();
      if (symbol) symbol.endLine = starts.length;
    } else if (ch === "{" || ch === ";") {
      const symbol = declaration(i, ch === "{");
      if (ch === "{") scopes.push(symbol);
    } else continue;
    start = i + 1;
    assignment = -1;
  }
  for (const symbol of scopes) {
    if (symbol) symbol.endLine = starts.length;
  }
  return symbols.filter(
    (s) => includeSingleLineProperties || s.kind !== 7 || s.endLine > s.startLine,
  );
}

function extractTsJsFallbackSymbols(text: string, language: string): CodeVisionSymbol[] {
  const scripts = language.endsWith("vue")
    ? inspectVue(text).scripts
    : [{ start: 0, end: text.length, extension: language }];
  const symbols: CodeVisionSymbol[] = [];

  function add(
    node: BabelNode,
    key: BabelNode | null | undefined,
    kind: number,
    implementations = false,
    containerName?: string,
  ) {
    if (!node.loc || !key?.loc) return;
    const name =
      key.type === "Identifier"
        ? key.name
        : key.type === "PrivateName"
          ? "#" + key.id.name
          : undefined;
    if (!name) return;
    const { line, column } = key.loc.start;
    symbols.push(
      fallbackSymbol(
        name,
        kind,
        node.loc.start.line,
        node.loc.end.line,
        line,
        column + 1,
        implementations,
        containerName,
      ),
    );
  }

  for (const script of scripts) {
    const prefix = text.slice(0, script.start);
    const jsx = /(?:x|react|js|javascript)$/.test(script.extension);
    let program;
    try {
      program = parse(text.slice(script.start, script.end), {
        sourceType: "unambiguous",
        errorRecovery: true,
        attachComment: false,
        startLine: prefix.split("\n").length,
        startColumn: script.start - prefix.lastIndexOf("\n") - 1,
        startIndex: script.start,
        plugins: ["typescript", "decorators-legacy", ...(jsx ? ["jsx" as const] : [])],
      }).program;
    } catch {
      // An incomplete script should not suppress results from another SFC block.
      continue;
    }
    for (const statement of program.body) {
      const node =
        statement.type === "ExportNamedDeclaration" || statement.type === "ExportDefaultDeclaration"
          ? statement.declaration
          : statement;
      if (!node) continue;
      if (node.type === "FunctionDeclaration" || node.type === "TSDeclareFunction") {
        add(node, node.id, 12);
      } else if (node.type === "VariableDeclaration") {
        for (const decl of node.declarations) {
          if (
            decl.init?.type === "ArrowFunctionExpression" ||
            decl.init?.type === "FunctionExpression"
          )
            add(decl, decl.id, 12);
        }
      } else if (node.type === "TSEnumDeclaration") {
        add(node, node.id, 10);
      } else if (node.type === "TSInterfaceDeclaration") {
        add(node, node.id, 11, true);
        for (const member of node.body.body) {
          if (member.type === "TSMethodSignature" && !member.computed)
            add(member, member.key, 6, true, node.id.name);
        }
      } else if (node.type === "ClassDeclaration") {
        add(node, node.id, 5, !!node.abstract);
        for (const member of node.body.body) {
          if (
            (member.type === "ClassMethod" ||
              member.type === "ClassPrivateMethod" ||
              member.type === "TSDeclareMethod") &&
            !member.computed
          ) {
            add(
              member,
              member.key,
              member.kind === "constructor" ? 9 : 6,
              !!member.abstract,
              node.id?.name,
            );
          } else if (
            member.type === "ClassProperty" &&
            !member.computed &&
            (member.value?.type === "ArrowFunctionExpression" ||
              member.value?.type === "FunctionExpression")
          ) {
            add(member, member.key, 6, false, node.id?.name);
          }
        }
      }
    }
  }
  return symbols;
}

function measureIndentWidth(line: string): number {
  let width = 0;
  for (let i = 0; i < line.length; i++) {
    const ch = line[i];
    if (ch === " ") {
      width += 1;
    } else if (ch === "\t") {
      width += 4;
    } else {
      break;
    }
  }
  return width;
}

function extractPythonFallbackSymbols(text: string): CodeVisionSymbol[] {
  const symbols: CodeVisionSymbol[] = [];
  const scopes: { symbol: CodeVisionSymbol; indent: number }[] = [];
  const lines = text.split(/\r?\n/);
  let abstractIndent: number | undefined;
  let triple = "";
  let depth = 0;
  let statement = "";
  let start = 0;

  // Fold logical lines before checking indentation. Closing parentheses and
  // unindented docstring content do not dedent the surrounding class.
  for (const [i, raw] of lines.entries()) {
    if (!statement) start = i;
    let clean = "";
    for (let pos = 0; pos < raw.length; pos++) {
      const ch = raw[pos];
      if (triple) {
        if (raw.startsWith(triple, pos)) {
          pos += 2;
          triple = "";
        } else if (ch === "\\") pos++;
        continue;
      }
      if (ch === "#") break;
      if (ch === "'" || ch === '"') {
        clean += "_";
        if (raw.startsWith(ch.repeat(3), pos)) {
          triple = ch.repeat(3);
          pos += 2;
        } else {
          while (++pos < raw.length) {
            if (raw[pos] === "\\") pos++;
            else if (raw[pos] === ch) break;
          }
        }
        continue;
      }
      if (ch === "(" || ch === "[" || ch === "{") depth++;
      if (ch === ")" || ch === "]" || ch === "}") depth = Math.max(0, depth - 1);
      clean += ch;
    }
    statement += clean;
    if (i + 1 < lines.length && (triple || depth || clean.trimEnd().endsWith("\\"))) {
      statement += "\n";
      continue;
    }

    const header = statement;
    statement = "";
    if (!header.trim()) continue;
    const indent = measureIndentWidth(header);
    while (scopes.length && indent <= scopes.at(-1)!.indent) scopes.pop();
    for (const scope of scopes) scope.symbol.endLine = i + 1;

    if (header.trimStart().startsWith("@")) {
      if (/^\s*@(?:\w+\.)*abstractmethod\b/.test(header)) abstractIndent = indent;
      continue;
    }
    const isAbstract = abstractIndent === indent;
    abstractIndent = undefined;
    const match = /^\s*(?:async\s+)?(class|def)\s+([A-Za-z_]\w*)\b/.exec(header);
    const parent = scopes.at(-1)?.symbol;
    if (!match?.[2] || (parent && parent.kind !== 5 && parent.kind !== 11)) continue;
    const name = match[2];
    const isClass = match[1] === "class";
    const bases = isClass ? header.slice(match[0].length).split(":")[0] : "";
    const kind = isClass
      ? /\bProtocol\b/.test(bases ?? "")
        ? 11
        : 5
      : !parent
        ? 12
        : name === "__init__" || name === "__new__"
          ? 9
          : 6;
    const symbol = fallbackSymbol(
      name,
      kind,
      start + 1,
      i + 1,
      start + 1,
      match[0].length - name.length + 1,
      isClass
        ? /\b(?:ABC|ABCMeta|Protocol)\b/.test(bases ?? "")
        : isAbstract || parent?.kind === 11,
      parent?.name,
    );
    symbols.push(symbol);
    scopes.push({ symbol, indent });
  }
  return symbols;
}

/**
 * Local fallback symbol extractor for C#, TypeScript/JS/Vue, and Python
 * when no host LSP server is active or when LSP returns no document symbols.
 */
export function extractFallbackSymbols(
  text: string,
  languageId: string,
  options: { includeSingleLineProperties?: boolean } = {},
): CodeVisionSymbol[] {
  if (!text.trim()) {
    return [];
  }
  const normalized = languageId.trim().toLowerCase();
  if (normalized === "csharp" || normalized === "cs" || normalized.endsWith(".cs")) {
    return extractCSharpFallbackSymbols(text, options.includeSingleLineProperties === true);
  }
  if (normalized === "python" || normalized === "py" || normalized.endsWith(".py")) {
    return extractPythonFallbackSymbols(text);
  }
  if (normalized === "vue" || normalized.endsWith(".vue")) {
    return extractTsJsFallbackSymbols(text, "vue");
  }
  if (
    normalized === "typescript" ||
    normalized === "typescriptreact" ||
    normalized === "javascript" ||
    normalized === "javascriptreact" ||
    normalized === "ts" ||
    normalized === "tsx" ||
    normalized === "js" ||
    normalized === "jsx" ||
    /\.[cm]?[jt]sx?$/.test(normalized)
  ) {
    return extractTsJsFallbackSymbols(text, normalized);
  }
  return [];
}

function formatIsoDate(unixSeconds: number): string {
  const date = new Date(unixSeconds * 1000);
  const year = date.getUTCFullYear();
  const month = String(date.getUTCMonth() + 1).padStart(2, "0");
  const day = String(date.getUTCDate()).padStart(2, "0");
  return `${year}-${month}-${day}`;
}

/**
 * Formats a Unix epoch timestamp (seconds) into Rider-style relative time:
 * `刚刚`, `X 分钟前`, `X 小时前`, `X 天前`, or `YYYY-MM-DD`.
 */
export function formatCodeVisionRelativeTime(
  authorTimeUnix: number,
  nowMs = Date.now(),
  locale: CodeVisionLocale = "zh-CN",
): string {
  if (!Number.isFinite(authorTimeUnix) || authorTimeUnix <= 0) {
    return locale === "en-US" ? "just now" : "刚刚";
  }
  const nowSec = Math.floor(nowMs / 1000);
  const diffSec = Math.max(0, nowSec - Math.floor(authorTimeUnix));

  if (diffSec < 60) {
    return locale === "en-US" ? "just now" : "刚刚";
  }
  if (diffSec < 3600) {
    const mins = Math.floor(diffSec / 60);
    return locale === "en-US" ? `${mins}m ago` : `${mins} 分钟前`;
  }
  if (diffSec < 86_400) {
    const hours = Math.floor(diffSec / 3600);
    return locale === "en-US" ? `${hours}h ago` : `${hours} 小时前`;
  }
  if (diffSec < 86_400 * 30) {
    const days = Math.floor(diffSec / 86_400);
    return locale === "en-US" ? `${days}d ago` : `${days} 天前`;
  }
  return formatIsoDate(authorTimeUnix);
}

function isUncommittedBlameLine(entry: GitBlameLineDto): boolean {
  if (entry.uncommitted) {
    return true;
  }
  const sha = entry.sha.trim();
  return !sha || /^0+$/.test(sha);
}

// Cached blame is sorted once per file. Sparse line numbers need a lower
// bound rather than array indexing by line number.
function blameSpan(lines: readonly GitBlameLineDto[], start: number, end: number) {
  let lo = 0;
  let hi = lines.length;
  while (lo < hi) {
    const mid = (lo + hi) >>> 1;
    if (lines[mid]!.line < start) lo = mid + 1;
    else hi = mid;
  }
  let stop = lo;
  while (stop < lines.length && lines[stop]!.line <= end) stop++;
  return lines.slice(lo, stop);
}

export interface AggregateBlameOptions {
  nowMs?: number;
  locale?: CodeVisionLocale;
}

/**
 * Aggregates Git blame line records across a symbol's `[startLine, endLine]` span.
 */
export function aggregateSymbolBlame(
  blameLines: readonly GitBlameLineDto[],
  startLine: number,
  endLine: number,
  options: AggregateBlameOptions = {},
): SymbolBlameSummary | null {
  if (
    !blameLines.length ||
    !Number.isFinite(startLine) ||
    !Number.isFinite(endLine) ||
    endLine < startLine
  ) {
    return null;
  }

  const locale = options.locale ?? "zh-CN";
  const nowMs = options.nowMs ?? Date.now();

  let matchedCount = 0;
  let hasUncommitted = false;
  let latestCommitted: GitBlameLineDto | null = null;
  const distinctAuthors = new Set<string>();

  for (let i = 0; i < blameLines.length; i++) {
    const entry = blameLines[i];
    if (!entry || !Number.isInteger(entry.line) || entry.line < startLine || entry.line > endLine) {
      continue;
    }
    matchedCount++;
    if (isUncommittedBlameLine(entry)) {
      hasUncommitted = true;
      continue;
    }
    const cleanAuthor = entry.author.trim();
    if (cleanAuthor && cleanAuthor.toLowerCase() !== "not committed yet") {
      distinctAuthors.add(cleanAuthor);
    }
    if (
      !latestCommitted ||
      !Number.isFinite(latestCommitted.authorTimeUnix) ||
      entry.authorTimeUnix > latestCommitted.authorTimeUnix
    ) {
      latestCommitted = entry;
    }
  }

  if (matchedCount === 0) {
    return null;
  }

  if (!latestCommitted) {
    const uncommittedLabel = locale === "en-US" ? "Uncommitted changes" : "未提交修改";
    return {
      hasUncommitted: true,
      allUncommitted: true,
      latestSha: "",
      shortSha: "",
      author: "",
      authors: [],
      extraAuthorCount: 0,
      authorTimeUnix: 0,
      relativeTime: locale === "en-US" ? "just now" : "刚刚",
      summary: uncommittedLabel,
      label: uncommittedLabel,
      tooltip:
        locale === "en-US"
          ? "Contains only uncommitted working tree lines"
          : "当前符号范围内均为尚未提交的本地修改",
    };
  }

  const primaryAuthor =
    latestCommitted.author.trim() || (locale === "en-US" ? "Unknown" : "未知作者");
  const orderedAuthors = [
    primaryAuthor,
    ...Array.from(distinctAuthors).filter((a) => a !== primaryAuthor),
  ];
  const extraAuthorCount = Math.max(0, orderedAuthors.length - 1);
  const relativeTime = formatCodeVisionRelativeTime(latestCommitted.authorTimeUnix, nowMs, locale);
  const shortSha = latestCommitted.shortSha.trim() || latestCommitted.sha.trim().slice(0, 7);

  const authorBadge =
    extraAuthorCount > 0
      ? locale === "en-US"
        ? `${primaryAuthor} (+${extraAuthorCount})`
        : `${primaryAuthor} (+${extraAuthorCount} 人)`
      : primaryAuthor;

  const uncommittedSuffix = hasUncommitted
    ? locale === "en-US"
      ? " (uncommitted)"
      : " (含未提交修改)"
    : "";

  const label = `${authorBadge} · ${relativeTime}${uncommittedSuffix}`;
  const summaryText = latestCommitted.summary.trim();
  const tooltipParts = [
    `${shortSha}${summaryText ? ` · ${summaryText}` : ""}`,
    orderedAuthors.length > 1
      ? locale === "en-US"
        ? `Authors: ${orderedAuthors.join(", ")}`
        : `参与作者: ${orderedAuthors.join("、")}`
      : `${locale === "en-US" ? "Author" : "作者"}: ${primaryAuthor}`,
  ];
  if (hasUncommitted) {
    tooltipParts.push(locale === "en-US" ? "Includes uncommitted edits" : "包含未提交的本地修改");
  }

  return {
    hasUncommitted,
    allUncommitted: false,
    latestSha: latestCommitted.sha.trim(),
    shortSha,
    author: primaryAuthor,
    authors: orderedAuthors,
    extraAuthorCount,
    authorTimeUnix: latestCommitted.authorTimeUnix,
    relativeTime,
    summary: summaryText,
    label,
    tooltip: tooltipParts.join("\n"),
  };
}

export interface ParseLocationsOptions {
  rootPath: string;
  excludeDeclaration?: {
    relativePath: string;
    line: number;
    column: number;
  };
}

/**
 * Parses and deduplicates LSP `Location | Location[] | LocationLink[]` payloads,
 * converting workspace file URIs to relative paths and excluding self-declarations when requested.
 */
export function parseAndDedupeLspLocations(
  raw: unknown,
  options: ParseLocationsOptions,
): CodeVisionLocationItem[] {
  if (!raw) {
    return [];
  }
  const entries = Array.isArray(raw) ? raw : [raw];
  const seen = new Set<string>();
  const items: CodeVisionLocationItem[] = [];
  const decl = options.excludeDeclaration;

  for (const entry of entries) {
    if (!isRecord(entry)) {
      continue;
    }
    let uri = "";
    let range: RawRange | null = null;

    if (typeof entry.uri === "string") {
      uri = entry.uri;
      range = parseRawRange(entry.range);
    } else if (typeof entry.targetUri === "string") {
      uri = entry.targetUri;
      range = parseRawRange(entry.targetSelectionRange) ?? parseRawRange(entry.targetRange);
    }

    if (!uri || !range) {
      continue;
    }

    const relativePath = fromFileUri(uri, options.rootPath);
    if (!relativePath) continue; // Only workspace files can be read or opened by the peek dialog.
    const line = range.start.line + 1;
    const column = range.start.character + 1;
    const endLine = Math.max(line, range.end.line + 1);
    const endColumn =
      endLine === line
        ? Math.max(column, range.end.character + 1)
        : Math.max(1, range.end.character + 1);

    if (
      decl &&
      relativePath === decl.relativePath &&
      line === decl.line &&
      decl.column >= column &&
      (endLine > line || decl.column < endColumn || decl.column === column)
    ) {
      continue;
    }

    const key = `${relativePath}:${line}:${column}:${endLine}:${endColumn}`;
    if (seen.has(key)) {
      continue;
    }
    seen.add(key);

    items.push({
      uri,
      relativePath,
      line,
      column,
      endLine,
      endColumn,
    });
  }

  return items.sort((a, b) => {
    if (a.relativePath !== b.relativePath) {
      return a.relativePath.localeCompare(b.relativePath);
    }
    return a.line - b.line || a.column - b.column;
  });
}

// Monaco can request the same lens several times with independent lifetimes.
interface SharedRequest<T> {
  promise: Promise<T>;
  abort: AbortController;
  waiting: number;
  settled: boolean;
}

function subscribe<T>(
  promise: Promise<T>,
  token: CancellableToken,
  signal: AbortSignal,
  onCancel?: () => void,
): Promise<T> {
  let subscription: Monaco.IDisposable | void;
  let cancel: () => void;
  const result = new Promise<T>((resolve, reject) => {
    cancel = () => {
      onCancel?.();
      reject(new CodeVisionCancelledError());
    };
    subscription = token.onCancellationRequested?.(cancel);
    signal.addEventListener("abort", cancel, { once: true });
    if (token.isCancellationRequested || signal.aborted) cancel();
    promise.then(resolve, reject);
  });
  return result.finally(() => {
    signal.removeEventListener("abort", cancel);
    subscription?.dispose();
  });
}

function shareRequest<T>(
  cache: Map<string, SharedRequest<T>>,
  key: string,
  token: CancellableToken,
  signal: AbortSignal,
  factory: (token: CancellableToken) => Promise<T>,
): Promise<T> {
  let entry = cache.get(key);
  if (!entry) {
    const abort = new AbortController();
    const sharedToken = {
      get isCancellationRequested() {
        return abort.signal.aborted;
      },
      onCancellationRequested(listener: () => void) {
        abort.signal.addEventListener("abort", listener, { once: true });
        return { dispose: () => abort.signal.removeEventListener("abort", listener) };
      },
    };
    const request = { abort, waiting: 0, settled: false, promise: factory(sharedToken) };
    cache.set(key, request);
    void request.promise.then(
      () => {
        request.settled = true;
      },
      () => {
        if (cache.get(key) === request) cache.delete(key);
      },
    );
    entry = request;
  }
  const current = entry;
  current.waiting++;
  // Release synchronously when cancelled so a queued factory cannot start
  // in the microtask between the caller leaving and promise cleanup.
  let released = false;
  const release = () => {
    if (released) return;
    released = true;
    if (--current.waiting === 0 && !current.settled) {
      if (cache.get(key) === current) cache.delete(key);
      current.abort.abort();
    }
  };
  return subscribe(current.promise, token, signal, release).finally(release);
}

interface ModelState {
  key: string;
  generation: AbortController;
  timer?: ReturnType<typeof setTimeout>;
  debounce?: Promise<void>;
  symbols: Map<string, SharedRequest<CodeVisionSymbol[]>>;
  locations: Map<string, SharedRequest<CodeVisionLocationItem[]>>;
  dispose(): void;
}

interface PendingCodeLensMeta {
  kind: "references" | "implementations";
  rootPath: string;
  relativePath: string;
  modelVersion: number;
  symbol: CodeVisionSymbol;
}

type CodeVisionCodeLens = Monaco.languages.CodeLens & {
  __mistyberryMeta?: PendingCodeLensMeta;
};

let nextCodeVisionInstanceId = 1;

/**
 * Registers Rider-style Code Vision (References count, Implementations count, and Git Author/Time hints)
 * on Monaco Editor models with lazy `resolveCodeLens` resolution, concurrency limiting, and version caching.
 */
export function bindCodeVision(
  api: typeof Monaco,
  options: BindCodeVisionOptions,
): CodeVisionController {
  const instanceId = nextCodeVisionInstanceId++;
  const peekLocationsCmdId = `mistyberry.codeVision.peekLocations.${instanceId}`;
  const peekCommitCmdId = `mistyberry.codeVision.peekCommit.${instanceId}`;
  const noopCmdId = `mistyberry.codeVision.noop.${instanceId}`;

  const debounceMs = Math.max(0, options.debounceMs ?? 500);
  const limiter = createConcurrencyLimiter(options.maxConcurrency ?? 3);
  const nowFn = options.now ?? (() => Date.now());

  const readEnabled = (): CodeVisionEnabledOptions => {
    if (!options.enabled) {
      return { references: true, gitBlame: true };
    }
    return typeof options.enabled === "function" ? options.enabled() : options.enabled;
  };

  let disposed = false;

  function isCurrentTarget(current: CodeVisionModelTarget | null, expected: CodeVisionModelTarget) {
    return (
      current?.rootPath === expected.rootPath && current.relativePath === expected.relativePath
    );
  }

  const models = new Map<Monaco.editor.ITextModel, ModelState>();
  const blameCache = new Map<string, Promise<GitBlameResponseDto | null>>();
  const changeEmitter = new api.Emitter<Monaco.languages.CodeLensProvider>();

  function invalidate(state: ModelState, clear = false) {
    state.generation.abort();
    state.generation = new AbortController();
    if (clear) {
      state.symbols.clear();
      state.locations.clear();
    }
  }

  function trackModelEdits(model: Monaco.editor.ITextModel): ModelState {
    const existing = models.get(model);
    if (existing) return existing;
    const state: ModelState = {
      key: "",
      generation: new AbortController(),
      symbols: new Map(),
      locations: new Map(),
      dispose() {
        state.generation.abort();
        clearTimeout(state.timer);
        contentSub.dispose();
        disposeSub.dispose();
        models.delete(model);
      },
    };
    const refreshAfterEdit = () => {
      if (disposed || model.isDisposed()) return;
      for (const other of models.values()) {
        if (other === state) continue;
        invalidate(other);
        other.locations.clear();
      }
      changeEmitter.fire(provider);
    };
    const contentSub = model.onDidChangeContent(() => {
      invalidate(state, true);
      clearTimeout(state.timer);
      if (debounceMs === 0) {
        refreshAfterEdit();
        return;
      }
      state.debounce = new Promise<void>((resolve) => {
        state.timer = setTimeout(() => {
          state.debounce = undefined;
          resolve();
          refreshAfterEdit();
        }, debounceMs);
      });
    });
    const disposeSub = model.onWillDispose(state.dispose);
    models.set(model, state);
    return state;
  }

  const loadSymbolsForModel = (
    model: Monaco.editor.ITextModel,
    target: CodeVisionModelTarget,
    bridge: CodeVisionLspAdapter | null | undefined,
    state: ModelState,
    token: CancellableToken,
  ): Promise<CodeVisionSymbol[]> => {
    const lspReady = bridge?.currentState === "ready";
    return shareRequest(
      state.symbols,
      lspReady ? "lsp" : "fallback",
      token,
      state.generation.signal,
      async (shared) => {
        const text = model.getValue();
        const lines = text.split(/\r?\n/);
        const lang = target.languageId ?? model.getLanguageId();

        if (lspReady && bridge) {
          try {
            const uri = toFileUri(target.rootPath, target.relativePath);
            const raw = await limiter.run(
              () =>
                bridge.sendCustomRequest("textDocument/documentSymbol", {
                  textDocument: { uri },
                }),
              shared,
            );
            const parsed = parseLspDocumentSymbols(raw, {
              expectedUri: uri,
              lines,
              includeSingleLineProperties: options.includeSingleLineProperties,
            });
            if (parsed.length > 0) {
              return parsed;
            }
          } catch (error) {
            if (error instanceof CodeVisionCancelledError) throw error;
            // Fall back cleanly to local declaration scanner when LSP documentSymbol fails or is unsupported
          }
        }

        return extractFallbackSymbols(text, lang, {
          includeSingleLineProperties: options.includeSingleLineProperties,
        });
      },
    );
  };

  const loadGitBlame = (target: CodeVisionModelTarget): Promise<GitBlameResponseDto | null> => {
    if (!options.fetchGitBlame) {
      return Promise.resolve(null);
    }
    const cacheKey = target.rootPath + "\0" + target.relativePath;
    const existing = blameCache.get(cacheKey);
    if (existing) {
      return existing;
    }
    const fetchFn = options.fetchGitBlame;
    const promise = Promise.resolve()
      .then(() => fetchFn(target))
      .then((res) =>
        res ? { ...res, lines: [...res.lines].sort((a, b) => a.line - b.line) } : null,
      )
      .catch(() => null);
    blameCache.set(cacheKey, promise);
    void promise.then((result) => {
      if (!result && blameCache.get(cacheKey) === promise) blameCache.delete(cacheKey);
    });
    if (blameCache.size > 128) {
      const oldest = blameCache.keys().next().value;
      if (typeof oldest === "string" && oldest !== cacheKey) {
        blameCache.delete(oldest);
      }
    }
    return promise;
  };

  const resolveLocationsWithCache = (
    bridge: CodeVisionLspAdapter,
    meta: PendingCodeLensMeta,
    token: CancellableToken,
    state: ModelState,
  ): Promise<CodeVisionLocationItem[]> => {
    const key = [meta.kind, meta.symbol.selectionLine, meta.symbol.selectionColumn].join(":");
    return shareRequest(state.locations, key, token, state.generation.signal, (shared) =>
      limiter.run(async () => {
        if (bridge.currentState !== "ready") throw new CodeVisionCancelledError();
        const uri = toFileUri(meta.rootPath, meta.relativePath);
        const position = {
          line: Math.max(0, meta.symbol.selectionLine - 1),
          character: Math.max(0, meta.symbol.selectionColumn - 1),
        };
        const raw =
          meta.kind === "references"
            ? await bridge.sendCustomRequest("textDocument/references", {
                textDocument: { uri },
                position,
                context: { includeDeclaration: false },
              })
            : await bridge.sendCustomRequest("textDocument/implementation", {
                textDocument: { uri },
                position,
              });

        return parseAndDedupeLspLocations(raw, {
          rootPath: meta.rootPath,
          excludeDeclaration: {
            relativePath: meta.relativePath,
            line: meta.symbol.selectionLine,
            column: meta.symbol.selectionColumn,
          },
        });
      }, shared),
    );
  };

  const provider: Monaco.languages.CodeLensProvider = {
    onDidChange: changeEmitter.event,

    async provideCodeLenses(model, token) {
      if (disposed || model.isDisposed() || token.isCancellationRequested) {
        return { lenses: [], dispose: () => {} };
      }
      const enabled = readEnabled();
      if (!enabled.references && !enabled.gitBlame) {
        return { lenses: [], dispose: () => {} };
      }
      const target = options.resolveModel(model);
      if (!target || !target.rootPath || !target.relativePath) {
        return { lenses: [], dispose: () => {} };
      }

      const state = trackModelEdits(model);
      const modelVersion = model.getVersionId();
      const key = JSON.stringify([
        target.rootPath,
        target.relativePath,
        target.languageId ?? model.getLanguageId(),
        modelVersion,
      ]);
      if (state.key !== key) {
        invalidate(state, true);
        state.key = key;
      }
      const { signal } = state.generation;
      const stale = () =>
        signal.aborted ||
        disposed ||
        model.isDisposed() ||
        token.isCancellationRequested ||
        model.getVersionId() !== modelVersion ||
        !isCurrentTarget(options.resolveModel(model), target);
      if (state.debounce) {
        const ready = await subscribe(state.debounce, token, signal).then(
          () => true,
          () => false,
        );
        if (!ready || stale()) return { lenses: [], dispose: () => {} };
      }

      const bridge = options.getLspBridge?.(target);
      const lspReady = Boolean(bridge && bridge.currentState === "ready");
      const wantRefs = enabled.references && lspReady;
      const wantBlame =
        enabled.gitBlame && Boolean(options.fetchGitBlame) && !options.isDirty?.(target);

      if (!wantRefs && !wantBlame) {
        return { lenses: [], dispose: () => {} };
      }

      const result = await Promise.all([
        loadSymbolsForModel(model, target, bridge, state, token),
        wantBlame ? subscribe(loadGitBlame(target), token, signal) : null,
      ]).catch((error: unknown) => {
        if (error instanceof CodeVisionCancelledError) return null;
        throw error;
      });
      if (!result || stale()) return { lenses: [], dispose: () => {} };
      const [symbols, blameDto] = result;
      const showBlame = wantBlame && !options.isDirty?.(target);

      const locale = resolveCodeVisionLocale(options.locale);
      const currentNowMs = nowFn();
      const lenses: CodeVisionCodeLens[] = [];

      for (const symbol of symbols) {
        const lensLine = Math.max(1, Math.min(model.getLineCount(), symbol.selectionLine));
        const range = new api.Range(lensLine, 1, lensLine, 1);

        if (wantRefs) {
          lenses.push({
            id: `${symbol.id}:refs:v${modelVersion}`,
            range,
            __mistyberryMeta: {
              kind: "references",
              rootPath: target.rootPath,
              relativePath: target.relativePath,
              modelVersion,
              symbol,
            },
          });

          if (symbol.supportsImplementations) {
            lenses.push({
              id: `${symbol.id}:impls:v${modelVersion}`,
              range,
              __mistyberryMeta: {
                kind: "implementations",
                rootPath: target.rootPath,
                relativePath: target.relativePath,
                modelVersion,
                symbol,
              },
            });
          }
        }

        if (showBlame && blameDto && blameDto.isTracked && blameDto.lines.length > 0) {
          const summary = aggregateSymbolBlame(
            blameSpan(blameDto.lines, symbol.startLine, symbol.endLine),
            symbol.startLine,
            symbol.endLine,
            { nowMs: currentNowMs, locale },
          );
          if (summary) {
            if (summary.allUncommitted || !summary.latestSha) {
              lenses.push({
                id: `${symbol.id}:blame:uncommitted:v${modelVersion}`,
                range,
                command: {
                  id: noopCmdId,
                  title: summary.label,
                  tooltip: summary.tooltip,
                },
              });
            } else {
              const payload: CodeVisionPeekCommitPayload = {
                mode: "commit",
                sha: summary.latestSha,
                shortSha: summary.shortSha,
                author: summary.author,
                authors: summary.authors,
                extraAuthorCount: summary.extraAuthorCount,
                authorTimeUnix: summary.authorTimeUnix,
                summary: summary.summary,
                symbolName: symbol.name,
                rootPath: target.rootPath,
                relativePath: target.relativePath,
                line: lensLine,
                hasUncommitted: summary.hasUncommitted,
              };
              lenses.push({
                id: `${symbol.id}:blame:${summary.shortSha}:v${modelVersion}`,
                range,
                command: {
                  id: peekCommitCmdId,
                  title: summary.label,
                  tooltip: summary.tooltip,
                  arguments: [payload],
                },
              });
            }
          }
        }
      }

      return {
        lenses,
        dispose: () => {},
      };
    },

    async resolveCodeLens(model, codeLens, token) {
      const typedLens = codeLens as CodeVisionCodeLens;
      if (typedLens.command) {
        return typedLens;
      }
      const meta = typedLens.__mistyberryMeta;
      if (!meta || disposed || model.isDisposed() || token.isCancellationRequested) {
        return typedLens;
      }

      const locale = resolveCodeVisionLocale(options.locale);
      const state = models.get(model);
      if (!state) return typedLens;
      const { signal } = state.generation;
      const stale = () =>
        signal.aborted ||
        disposed ||
        model.isDisposed() ||
        token.isCancellationRequested ||
        model.getVersionId() !== meta.modelVersion ||
        !readEnabled().references;
      if (stale()) return typedLens;
      const target = options.resolveModel(model);
      if (!target || !isCurrentTarget(target, meta)) return typedLens;
      const bridge = options.getLspBridge?.(target);
      if (bridge?.currentState !== "ready") return typedLens;
      try {
        const locations = await resolveLocationsWithCache(bridge, meta, token, state);
        if (stale() || !isCurrentTarget(options.resolveModel(model), meta)) return typedLens;
        const count = locations.length;
        const title =
          meta.kind === "references"
            ? locale === "en-US"
              ? `${count} ${count === 1 ? "reference" : "references"}`
              : `${count} 个引用`
            : locale === "en-US"
              ? `${count} ${count === 1 ? "implementation" : "implementations"}`
              : `${count} 个实现`;

        if (count === 0) {
          typedLens.command = {
            id: noopCmdId,
            title,
            tooltip:
              locale === "en-US"
                ? `No ${meta.kind} found for ${meta.symbol.name}`
                : `${meta.symbol.name} 暂无${meta.kind === "references" ? "引用" : "实现"}`,
          };
          return typedLens;
        }

        const payload: CodeVisionPeekLocationsPayload = {
          mode: "locations",
          title: `${meta.symbol.name} — ${title}`,
          symbolName: meta.symbol.name,
          kind: meta.kind,
          rootPath: meta.rootPath,
          sourceRelativePath: meta.relativePath,
          sourceLine: meta.symbol.selectionLine,
          locations,
        };

        typedLens.command = {
          id: peekLocationsCmdId,
          title,
          tooltip:
            locale === "en-US"
              ? `Click to preview ${title} of ${meta.symbol.name}`
              : `点击预览 ${meta.symbol.name} 的 ${title}`,
          arguments: [payload],
        };
        return typedLens;
      } catch {
        // A failed or cancelled lookup is not evidence of zero references.
        // Leave the lens unresolved so it can be retried on the next refresh.
        return typedLens;
      }
    },
  };

  const stopWatching = watch(
    [() => readEnabled().references, () => readEnabled().gitBlame],
    () => {
      for (const state of models.values()) invalidate(state);
      changeEmitter.fire(provider);
    },
    { flush: "sync" },
  );

  const cmdLocationsDisposable = api.editor.registerCommand(
    peekLocationsCmdId,
    (_accessor: unknown, payload: unknown) => {
      if (!disposed && isRecord(payload) && payload.mode === "locations") {
        options.onPeekLocations?.(payload as unknown as CodeVisionPeekLocationsPayload);
      }
    },
  );

  const cmdCommitDisposable = api.editor.registerCommand(
    peekCommitCmdId,
    (_accessor: unknown, payload: unknown) => {
      if (!disposed && isRecord(payload) && payload.mode === "commit") {
        options.onPeekCommit?.(payload as unknown as CodeVisionPeekCommitPayload);
      }
    },
  );

  const cmdNoopDisposable = api.editor.registerCommand(noopCmdId, () => {
    // Non-actionable informational CodeLens (e.g. 0 references / uncommitted-only span)
  });

  const providerDisposable = api.languages.registerCodeLensProvider("*", provider);

  return {
    refresh(): void {
      if (!disposed) {
        changeEmitter.fire(provider);
      }
    },
    invalidateBlame(relativePath?: string): void {
      if (disposed) {
        return;
      }
      if (!relativePath) {
        blameCache.clear();
      } else {
        for (const key of blameCache.keys()) {
          if (key.endsWith("\0" + relativePath)) blameCache.delete(key);
        }
      }
      for (const state of models.values()) invalidate(state);
      changeEmitter.fire(provider);
    },
    clearCaches(): void {
      for (const state of models.values()) invalidate(state, true);
      blameCache.clear();
      if (!disposed) {
        changeEmitter.fire(provider);
      }
    },
    dispose(): void {
      if (disposed) {
        return;
      }
      disposed = true;
      stopWatching();
      for (const state of models.values()) state.dispose();
      blameCache.clear();
      providerDisposable.dispose();
      cmdLocationsDisposable.dispose();
      cmdCommitDisposable.dispose();
      cmdNoopDisposable.dispose();
      changeEmitter.dispose();
    },
  };
}
