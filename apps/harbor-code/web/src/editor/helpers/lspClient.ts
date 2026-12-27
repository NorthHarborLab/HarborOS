export interface LspServerItem {
  languageId: string;
  serverId: string;
  displayName: string;
  available: boolean;
  binaryPath: string | null;
  installHint: string;
}

export interface IdeWebSocketTicket {
  ticket: string;
  wsPath: string;
  wsUrl: string;
  protocol: "lsp" | "dap";
  id: string;
  displayName: string;
  expiresAt: string;
}

export interface LspApi {
  listLspServers(rootPath: string): Promise<{ items: LspServerItem[] }>;
  createLspTicket(input: { rootPath: string; languageId: string }): Promise<IdeWebSocketTicket>;
}

export interface LspPosition {
  line: number;
  character: number;
}

export interface LspRange {
  start: LspPosition;
  end: LspPosition;
}

export interface LspLocation {
  uri: string;
  relativePath: string | null;
  range: LspRange;
}

export type LspMarkerSeverity = "error" | "warning" | "info" | "hint";

export interface LspDiagnosticMarker {
  severity: LspMarkerSeverity;
  message: string;
  code?: string | number;
  source?: string;
  startLineNumber: number;
  startColumn: number;
  endLineNumber: number;
  endColumn: number;
}

export interface LspTextEdit {
  range: LspRange;
  newText: string;
}

export interface LspCompletionItem {
  label: string;
  kind?: number;
  detail?: string;
  documentation?: string;
  insertText?: string;
  insertTextFormat?: number;
  sortText?: string;
  filterText?: string;
  textEdit?: LspTextEdit;
}

export interface LspHoverResult {
  contents: string;
  range?: LspRange;
}

export interface LspWorkspaceEdit {
  versions?: Record<string, number>;
  changes: Record<string, LspTextEdit[]>;
}

export type LspBridgeState = "idle" | "connecting" | "ready" | "closed" | "error";

export interface MonacoLspBridgeOptions {
  rootPath: string;
  languageId: string;
  ticket: IdeWebSocketTicket;
  connectTimeoutMs?: number;
  requestTimeoutMs?: number;
  onDiagnostics?: (relativePath: string, markers: LspDiagnosticMarker[]) => void;
  onDiagnosticsRefresh?: () => void;
  onStateChange?: (state: LspBridgeState, detail?: string) => void;
}

interface JsonRpcError {
  code: number;
  message: string;
  data?: unknown;
}

interface JsonRpcMessage {
  jsonrpc?: string;
  id?: number | string;
  method?: string;
  params?: unknown;
  result?: unknown;
  error?: JsonRpcError;
}

interface PendingRequest {
  resolve: (value: unknown) => void;
  reject: (reason: Error) => void;
  timer: ReturnType<typeof setTimeout>;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

function normalizePosixPath(path: string): string {
  const replaced = path.replace(/\\/g, "/");
  if (replaced === "/") {
    return "/";
  }
  return replaced.replace(/\/+$/, "");
}

function encodeUriPath(path: string): string {
  return path
    .split("/")
    .map((segment, index) => {
      if (index === 0 && /^[a-zA-Z]:$/.test(segment)) {
        return segment;
      }
      return encodeURIComponent(segment);
    })
    .join("/");
}

export function toFileUri(rootPath: string, relativePath?: string): string {
  const normalizedRoot = normalizePosixPath(rootPath);
  const cleanRelative = relativePath ? relativePath.replace(/\\/g, "/").replace(/^\/+/, "") : "";
  const joined = cleanRelative
    ? normalizedRoot === "/"
      ? `/${cleanRelative}`
      : `${normalizedRoot}/${cleanRelative}`
    : normalizedRoot;
  const prefixed = /^[a-zA-Z]:/.test(joined)
    ? `/${joined}`
    : joined.startsWith("/")
      ? joined
      : `/${joined}`;
  return `file://${encodeUriPath(prefixed)}`;
}

export function fromFileUri(uri: string, rootPath: string): string | null {
  if (!uri.startsWith("file://")) {
    return null;
  }
  let rawPath = uri.slice("file://".length);
  if (rawPath.startsWith("localhost/")) {
    rawPath = rawPath.slice("localhost".length);
  }
  try {
    rawPath = decodeURIComponent(rawPath);
  } catch {
    return null;
  }
  if (/^\/[a-zA-Z]:/.test(rawPath)) {
    rawPath = rawPath.slice(1);
  }
  const normalizedFile = normalizePosixPath(rawPath);
  const normalizedRoot = normalizePosixPath(rootPath);
  if (!normalizedRoot) {
    return null;
  }

  const isWindowsRoot = /^[a-zA-Z]:/.test(normalizedRoot);
  const fileCmp = isWindowsRoot ? normalizedFile.toLowerCase() : normalizedFile;
  const rootCmp = isWindowsRoot ? normalizedRoot.toLowerCase() : normalizedRoot;

  if (fileCmp === rootCmp) {
    return "";
  }
  const prefix = rootCmp === "/" ? "/" : `${rootCmp}/`;
  if (!fileCmp.startsWith(prefix)) {
    return null;
  }
  const rel = normalizedFile.slice(prefix.length);
  if (rel.split("/").includes("..")) {
    return null;
  }
  return rel;
}

export function resolveWebSocketUrl(urlOrPath: string): string {
  if (/^wss?:\/\//i.test(urlOrPath)) {
    return urlOrPath;
  }
  if (/^https?:\/\//i.test(urlOrPath)) {
    return urlOrPath.replace(/^http/i, "ws");
  }
  if (typeof window !== "undefined" && window.location) {
    const protocol = window.location.protocol === "https:" ? "wss:" : "ws:";
    const path = urlOrPath.startsWith("/") ? urlOrPath : `/${urlOrPath}`;
    return `${protocol}//${window.location.host}${path}`;
  }
  return urlOrPath;
}

function parsePosition(value: unknown): LspPosition | null {
  if (!isRecord(value)) {
    return null;
  }
  if (typeof value.line !== "number" || typeof value.character !== "number") {
    return null;
  }
  return {
    line: Math.max(0, Math.floor(value.line)),
    character: Math.max(0, Math.floor(value.character)),
  };
}

function parseRange(value: unknown): LspRange | null {
  if (!isRecord(value)) {
    return null;
  }
  const start = parsePosition(value.start);
  const end = parsePosition(value.end);
  if (!start || !end) {
    return null;
  }
  return { start, end };
}

function parseSeverity(value: unknown): LspMarkerSeverity {
  switch (value) {
    case 1:
      return "error";
    case 2:
      return "warning";
    case 3:
      return "info";
    default:
      return "hint";
  }
}

function parseDocumentation(value: unknown): string | undefined {
  if (typeof value === "string") {
    return value;
  }
  if (isRecord(value) && typeof value.value === "string") {
    return value.value;
  }
  return undefined;
}

function parseHoverContents(value: unknown): string {
  if (typeof value === "string") {
    return value;
  }
  if (Array.isArray(value)) {
    return value
      .map((entry) => parseHoverContents(entry))
      .filter((text) => text.length > 0)
      .join("\n\n");
  }
  if (isRecord(value)) {
    if (typeof value.value === "string") {
      if (typeof value.language === "string" && value.language.length > 0) {
        return `\`\`\`${value.language}\n${value.value}\n\`\`\``;
      }
      return value.value;
    }
  }
  return "";
}

function parseTextEdit(value: unknown): LspTextEdit | null {
  if (!isRecord(value) || typeof value.newText !== "string") {
    return null;
  }
  const range = parseRange(value.range);
  if (
    !range ||
    !Number.isFinite(range.start.line) ||
    !Number.isFinite(range.start.character) ||
    !Number.isFinite(range.end.line) ||
    !Number.isFinite(range.end.character) ||
    range.end.line < range.start.line ||
    (range.end.line === range.start.line && range.end.character < range.start.character)
  ) {
    return null;
  }
  return { range, newText: value.newText };
}

export function normalizeWorkspaceEdit(result: unknown, rootPath: string): LspWorkspaceEdit | null {
  if (!isRecord(result)) {
    return null;
  }

  const changes: Record<string, LspTextEdit[]> = Object.create(null);
  const versions: Record<string, number> = Object.create(null);
  const appendEdit = (uri: string, rawEdits: unknown[], version?: unknown): void => {
    const relPath = fromFileUri(uri, rootPath);
    if (!relPath) {
      return;
    }
    const list = changes[relPath] ?? [];
    for (const rawEdit of rawEdits) {
      const parsed = parseTextEdit(rawEdit);
      if (parsed) {
        list.push(parsed);
      }
    }
    if (list.length > 0) {
      changes[relPath] = list;
      if (typeof version === "number") versions[relPath] = version;
    }
  };

  if (isRecord(result.changes)) {
    for (const [uri, rawEdits] of Object.entries(result.changes)) {
      if (Array.isArray(rawEdits)) {
        appendEdit(uri, rawEdits);
      }
    }
  }

  if (Array.isArray(result.documentChanges)) {
    for (const change of result.documentChanges) {
      if (
        isRecord(change) &&
        isRecord(change.textDocument) &&
        typeof change.textDocument.uri === "string" &&
        Array.isArray(change.edits)
      ) {
        appendEdit(change.textDocument.uri, change.edits, change.textDocument.version);
      }
    }
  }

  return { changes, versions };
}

function parseCompletionItem(value: unknown): LspCompletionItem | null {
  if (!isRecord(value) || typeof value.label !== "string") {
    return null;
  }
  const item: LspCompletionItem = {
    label: value.label,
  };
  if (typeof value.kind === "number") {
    item.kind = value.kind;
  }
  if (typeof value.detail === "string") {
    item.detail = value.detail;
  }
  const doc = parseDocumentation(value.documentation);
  if (doc !== undefined) {
    item.documentation = doc;
  }
  if (typeof value.insertText === "string") {
    item.insertText = value.insertText;
  }
  if (typeof value.insertTextFormat === "number") {
    item.insertTextFormat = value.insertTextFormat;
  }
  if (typeof value.sortText === "string") {
    item.sortText = value.sortText;
  }
  if (typeof value.filterText === "string") {
    item.filterText = value.filterText;
  }
  const edit = parseTextEdit(value.textEdit);
  if (edit) {
    item.textEdit = edit;
  }
  return item;
}

function parseLocation(value: unknown, rootPath: string): LspLocation | null {
  if (!isRecord(value)) {
    return null;
  }
  if (typeof value.uri === "string") {
    const range = parseRange(value.range);
    if (!range) {
      return null;
    }
    return {
      uri: value.uri,
      relativePath: fromFileUri(value.uri, rootPath),
      range,
    };
  }
  if (typeof value.targetUri === "string") {
    const range = parseRange(value.targetSelectionRange) ?? parseRange(value.targetRange);
    if (!range) {
      return null;
    }
    return {
      uri: value.targetUri,
      relativePath: fromFileUri(value.targetUri, rootPath),
      range,
    };
  }
  return null;
}

function workspaceDisplayName(rootPath: string): string {
  const normalized = normalizePosixPath(rootPath);
  const parts = normalized.split("/").filter((part) => part.length > 0);
  return parts[parts.length - 1] ?? "workspace";
}

export class MonacoLspBridge {
  private readonly rootPath: string;
  private readonly languageId: string;
  private readonly ticket: IdeWebSocketTicket;
  private readonly connectTimeoutMs: number;
  private readonly requestTimeoutMs: number;
  private readonly onDiagnostics?: (relativePath: string, markers: LspDiagnosticMarker[]) => void;
  private readonly onDiagnosticsRefresh?: () => void;
  private readonly onStateChange?: (state: LspBridgeState, detail?: string) => void;

  private ws: WebSocket | null = null;
  private nextId = 1;
  private state: LspBridgeState = "idle";
  private disposed = false;
  private pullDiagnosticsSupported = false;
  private connectPromise: Promise<void> | null = null;
  private readonly pending = new Map<number, PendingRequest>();

  constructor(options: MonacoLspBridgeOptions) {
    this.rootPath = options.rootPath;
    this.languageId = options.languageId;
    this.ticket = options.ticket;
    this.requestTimeoutMs = options.requestTimeoutMs ?? 30_000;
    this.connectTimeoutMs = options.connectTimeoutMs ?? Math.min(this.requestTimeoutMs, 15_000);
    this.onDiagnostics = options.onDiagnostics;
    this.onDiagnosticsRefresh = options.onDiagnosticsRefresh;
    this.onStateChange = options.onStateChange;
  }

  public get currentState(): LspBridgeState {
    return this.state;
  }

  public get serverLanguageId(): string {
    return this.languageId;
  }

  public get supportsPullDiagnostics(): boolean {
    return this.pullDiagnosticsSupported;
  }

  public sendCustomRequest(method: string, params: unknown): Promise<unknown> {
    return this.sendRequest(method, params);
  }

  public connect(): Promise<void> {
    if (this.disposed) {
      return Promise.reject(new Error("LSP bridge has been disposed"));
    }
    if (this.connectPromise) {
      return this.connectPromise;
    }

    this.setState("connecting");
    const wsUrl = resolveWebSocketUrl(this.ticket.wsUrl || this.ticket.wsPath);

    this.connectPromise = new Promise<void>((resolve, reject) => {
      let settled = false;
      let connectTimer: ReturnType<typeof setTimeout> | undefined;
      const clearConnectTimer = (): void => {
        if (connectTimer !== undefined) {
          clearTimeout(connectTimer);
          connectTimer = undefined;
        }
      };
      const failConnect = (err: Error): void => {
        if (settled) {
          return;
        }
        settled = true;
        clearConnectTimer();
        this.setState("error", err.message);
        reject(err);
      };

      let socket: WebSocket;
      try {
        socket = new WebSocket(wsUrl);
      } catch (err) {
        failConnect(err instanceof Error ? err : new Error(String(err)));
        return;
      }

      this.ws = socket;
      connectTimer = setTimeout(() => {
        try {
          socket.close();
        } catch {
          // Ignore close error on timed-out WebSocket handshake.
        }
        failConnect(
          new Error(`LSP WebSocket handshake timed out after ${this.connectTimeoutMs}ms`),
        );
      }, this.connectTimeoutMs);

      socket.addEventListener("open", () => {
        clearConnectTimer();
        if (this.disposed) {
          socket.close();
          failConnect(new Error("LSP bridge disposed during connect"));
          return;
        }
        const rootUri = toFileUri(this.rootPath);
        void this.sendRequest("initialize", {
          processId: null,
          clientInfo: {
            name: "HarborWorkbench",
            version: "1.0.0",
          },
          rootPath: this.rootPath,
          rootUri,
          workspaceFolders: [
            {
              uri: rootUri,
              name: workspaceDisplayName(this.rootPath),
            },
          ],
          capabilities: {
            workspace: {
              workspaceFolders: true,
              configuration: true,
              diagnostics: {
                refreshSupport: true,
              },
            },
            textDocument: {
              synchronization: {
                dynamicRegistration: false,
                willSave: false,
                willSaveWaitUntil: false,
                didSave: true,
              },
              completion: {
                dynamicRegistration: false,
                completionItem: {
                  snippetSupport: true,
                  documentationFormat: ["markdown", "plaintext"],
                },
              },
              hover: {
                dynamicRegistration: false,
                contentFormat: ["markdown", "plaintext"],
              },
              definition: {
                dynamicRegistration: false,
                linkSupport: true,
              },
              implementation: {
                dynamicRegistration: false,
                linkSupport: true,
              },
              references: {
                dynamicRegistration: false,
              },
              documentSymbol: {
                dynamicRegistration: false,
                hierarchicalDocumentSymbolSupport: true,
              },
              codeAction: {
                dynamicRegistration: false,
                codeActionLiteralSupport: {
                  codeActionKind: {
                    valueSet: [
                      "",
                      "quickfix",
                      "refactor",
                      "refactor.extract",
                      "refactor.inline",
                      "refactor.rewrite",
                      "source",
                      "source.organizeImports",
                      "source.fixAll",
                    ],
                  },
                },
              },
              formatting: {
                dynamicRegistration: false,
              },
              inlayHint: {
                dynamicRegistration: false,
              },
              rename: {
                dynamicRegistration: false,
                prepareSupport: false,
              },
              diagnostic: {
                dynamicRegistration: false,
                relatedDocumentSupport: false,
              },
              publishDiagnostics: {
                relatedInformation: true,
              },
            },
          },
        })
          .then((initResult: unknown) => {
            if (this.disposed) {
              failConnect(new Error("LSP bridge disposed during initialize"));
              return;
            }
            if (isRecord(initResult) && isRecord(initResult.capabilities)) {
              this.pullDiagnosticsSupported = Boolean(initResult.capabilities.diagnosticProvider);
            }
            this.sendNotification("initialized", {});
            this.setState("ready");
            settled = true;
            resolve();
          })
          .catch((err: unknown) => {
            failConnect(err instanceof Error ? err : new Error(String(err)));
          });
      });

      socket.addEventListener("message", (event: MessageEvent) => {
        this.handleRawMessage(event.data);
      });

      socket.addEventListener("error", () => {
        failConnect(new Error("LSP WebSocket connection error"));
      });

      socket.addEventListener("close", (event: CloseEvent) => {
        const reason = event.reason || `code ${event.code}`;
        this.rejectAllPending(new Error(`LSP WebSocket closed (${reason})`));
        if (!settled) {
          failConnect(new Error(`LSP WebSocket closed before ready (${reason})`));
        } else if (!this.disposed) {
          this.setState("closed", reason);
        }
      });
    });

    return this.connectPromise;
  }

  public didOpen(relativePath: string, languageId: string, version: number, text: string): void {
    if (this.state !== "ready") {
      return;
    }
    this.sendNotification("textDocument/didOpen", {
      textDocument: {
        uri: toFileUri(this.rootPath, relativePath),
        languageId,
        version,
        text,
      },
    });
  }

  public didChange(relativePath: string, version: number, text: string): void {
    if (this.state !== "ready") {
      return;
    }
    this.sendNotification("textDocument/didChange", {
      textDocument: {
        uri: toFileUri(this.rootPath, relativePath),
        version,
      },
      contentChanges: [{ text }],
    });
  }

  public didSave(relativePath: string, text?: string): void {
    if (this.state !== "ready") {
      return;
    }
    const params: Record<string, unknown> = {
      textDocument: {
        uri: toFileUri(this.rootPath, relativePath),
      },
    };
    if (text !== undefined) {
      params.text = text;
    }
    this.sendNotification("textDocument/didSave", params);
  }

  public didClose(relativePath: string): void {
    if (this.state !== "ready") {
      return;
    }
    this.sendNotification("textDocument/didClose", {
      textDocument: {
        uri: toFileUri(this.rootPath, relativePath),
      },
    });
  }

  public async requestCompletion(
    relativePath: string,
    line: number,
    character: number,
  ): Promise<LspCompletionItem[]> {
    if (this.state !== "ready") {
      return [];
    }
    const result = await this.sendRequest("textDocument/completion", {
      textDocument: {
        uri: toFileUri(this.rootPath, relativePath),
      },
      position: { line, character },
    });
    const rawItems = Array.isArray(result)
      ? result
      : isRecord(result) && Array.isArray(result.items)
        ? result.items
        : [];
    const items: LspCompletionItem[] = [];
    for (const raw of rawItems) {
      const parsed = parseCompletionItem(raw);
      if (parsed) {
        items.push(parsed);
      }
    }
    return items;
  }

  public async requestHover(
    relativePath: string,
    line: number,
    character: number,
  ): Promise<LspHoverResult | null> {
    if (this.state !== "ready") {
      return null;
    }
    const result = await this.sendRequest("textDocument/hover", {
      textDocument: {
        uri: toFileUri(this.rootPath, relativePath),
      },
      position: { line, character },
    });
    if (!isRecord(result)) {
      return null;
    }
    const contents = parseHoverContents(result.contents).trim();
    if (!contents) {
      return null;
    }
    const range = parseRange(result.range) ?? undefined;
    return { contents, range };
  }

  public async requestDefinition(
    relativePath: string,
    line: number,
    character: number,
  ): Promise<LspLocation[]> {
    if (this.state !== "ready") {
      return [];
    }
    const result = await this.sendRequest("textDocument/definition", {
      textDocument: {
        uri: toFileUri(this.rootPath, relativePath),
      },
      position: { line, character },
    });
    if (!result) {
      return [];
    }
    const entries = Array.isArray(result) ? result : [result];
    const locations: LspLocation[] = [];
    for (const entry of entries) {
      const parsed = parseLocation(entry, this.rootPath);
      if (parsed) {
        locations.push(parsed);
      }
    }
    return locations;
  }

  public async requestDocumentDiagnostics(relativePath: string): Promise<LspDiagnosticMarker[]> {
    if (this.state !== "ready" || !this.pullDiagnosticsSupported) {
      return [];
    }
    const result = await this.sendRequest("textDocument/diagnostic", {
      textDocument: {
        uri: toFileUri(this.rootPath, relativePath),
      },
    });
    if (!isRecord(result)) {
      return [];
    }
    if (result.kind === "unchanged") {
      return [];
    }
    const rawItems = Array.isArray(result.items) ? result.items : [];
    const markers = this.parseDiagnosticList(rawItems);
    this.onDiagnostics?.(relativePath, markers);
    return markers;
  }

  public async requestRename(
    relativePath: string,
    line: number,
    character: number,
    newName: string,
  ): Promise<LspWorkspaceEdit | null> {
    if (this.state !== "ready") {
      return null;
    }
    const result = await this.sendRequest("textDocument/rename", {
      textDocument: {
        uri: toFileUri(this.rootPath, relativePath),
      },
      position: { line, character },
      newName,
    });
    return normalizeWorkspaceEdit(result, this.rootPath);
  }

  public dispose(): void {
    if (this.disposed) {
      return;
    }
    this.disposed = true;
    const socket = this.ws;
    this.ws = null;

    if (socket && socket.readyState === WebSocket.OPEN) {
      try {
        socket.send(
          JSON.stringify({
            jsonrpc: "2.0",
            id: this.nextId++,
            method: "shutdown",
            params: null,
          }),
        );
        socket.send(
          JSON.stringify({
            jsonrpc: "2.0",
            method: "exit",
            params: null,
          }),
        );
      } catch {
        // Ignore shutdown write errors during teardown.
      }
    }

    this.rejectAllPending(new Error("LSP bridge disposed"));
    if (
      socket &&
      (socket.readyState === WebSocket.OPEN || socket.readyState === WebSocket.CONNECTING)
    ) {
      try {
        socket.close();
      } catch {
        // Ignore close errors.
      }
    }
    this.setState("closed");
  }

  private setState(next: LspBridgeState, detail?: string): void {
    if (this.state === next && detail === undefined) {
      return;
    }
    this.state = next;
    this.onStateChange?.(next, detail);
  }

  private sendRequest(method: string, params: unknown): Promise<unknown> {
    const socket = this.ws;
    if (!socket || socket.readyState !== WebSocket.OPEN) {
      return Promise.reject(
        new Error(`Cannot send LSP request "${method}": WebSocket is not open`),
      );
    }
    const id = this.nextId++;
    return new Promise<unknown>((resolve, reject) => {
      const timer = setTimeout(() => {
        this.pending.delete(id);
        reject(new Error(`LSP request "${method}" timed out after ${this.requestTimeoutMs}ms`));
      }, this.requestTimeoutMs);

      this.pending.set(id, { resolve, reject, timer });

      try {
        socket.send(
          JSON.stringify({
            jsonrpc: "2.0",
            id,
            method,
            params,
          }),
        );
      } catch (err) {
        clearTimeout(timer);
        this.pending.delete(id);
        reject(err instanceof Error ? err : new Error(String(err)));
      }
    });
  }

  private sendNotification(method: string, params: unknown): void {
    const socket = this.ws;
    if (!socket || socket.readyState !== WebSocket.OPEN) {
      return;
    }
    try {
      socket.send(
        JSON.stringify({
          jsonrpc: "2.0",
          method,
          params,
        }),
      );
    } catch {
      // Ignore send errors if socket is closing.
    }
  }

  private sendResponse(id: number | string, result: unknown): void {
    const socket = this.ws;
    if (!socket || socket.readyState !== WebSocket.OPEN) {
      return;
    }
    try {
      socket.send(
        JSON.stringify({
          jsonrpc: "2.0",
          id,
          result,
        }),
      );
    } catch {
      // Ignore send errors.
    }
  }

  private handleRawMessage(rawData: unknown): void {
    if (typeof rawData !== "string") {
      return;
    }
    let parsed: unknown;
    try {
      parsed = JSON.parse(rawData);
    } catch {
      return;
    }
    if (!isRecord(parsed)) {
      return;
    }
    const message = parsed as JsonRpcMessage;

    if (typeof message.id === "number" && message.method === undefined) {
      const pending = this.pending.get(message.id);
      if (!pending) {
        return;
      }
      this.pending.delete(message.id);
      clearTimeout(pending.timer);
      if (message.error) {
        pending.reject(new Error(message.error.message || `LSP error ${message.error.code}`));
      } else {
        pending.resolve(message.result);
      }
      return;
    }

    if (typeof message.method === "string" && message.id !== undefined) {
      // Server-initiated request: acknowledge with null or empty array to avoid blocking server.
      if (message.method === "workspace/configuration") {
        const items =
          isRecord(message.params) && Array.isArray(message.params.items)
            ? message.params.items.map(() => null)
            : [];
        this.sendResponse(message.id, items);
      } else {
        this.sendResponse(message.id, null);
        if (message.method === "workspace/diagnostic/refresh") {
          this.onDiagnosticsRefresh?.();
        }
      }
      return;
    }

    if (message.method === "textDocument/publishDiagnostics") {
      this.handlePublishDiagnostics(message.params);
      return;
    }

    if (
      message.method === "window/logMessage" &&
      isRecord(message.params) &&
      typeof message.params.message === "string" &&
      /finished loading solution|solution loaded/i.test(message.params.message)
    ) {
      this.onDiagnosticsRefresh?.();
    }
  }

  private parseDiagnosticList(rawDiagnostics: unknown[]): LspDiagnosticMarker[] {
    const markers: LspDiagnosticMarker[] = [];
    for (const entry of rawDiagnostics) {
      if (!isRecord(entry) || typeof entry.message !== "string") {
        continue;
      }
      const range = parseRange(entry.range);
      if (!range) {
        continue;
      }
      const marker: LspDiagnosticMarker = {
        severity: parseSeverity(entry.severity),
        message: entry.message,
        startLineNumber: range.start.line + 1,
        startColumn: range.start.character + 1,
        endLineNumber: range.end.line + 1,
        endColumn: Math.max(range.end.character + 1, range.start.character + 1),
      };
      if (typeof entry.code === "string" || typeof entry.code === "number") {
        marker.code = entry.code;
      }
      if (typeof entry.source === "string") {
        marker.source = entry.source;
      }
      markers.push(marker);
    }
    return markers;
  }

  private handlePublishDiagnostics(params: unknown): void {
    if (!this.onDiagnostics || !isRecord(params) || typeof params.uri !== "string") {
      return;
    }
    const relativePath = fromFileUri(params.uri, this.rootPath);
    if (relativePath === null) {
      return;
    }
    const rawDiagnostics = Array.isArray(params.diagnostics) ? params.diagnostics : [];
    this.onDiagnostics(relativePath, this.parseDiagnosticList(rawDiagnostics));
  }

  private rejectAllPending(error: Error): void {
    for (const pending of this.pending.values()) {
      clearTimeout(pending.timer);
      pending.reject(error);
    }
    this.pending.clear();
  }
}
