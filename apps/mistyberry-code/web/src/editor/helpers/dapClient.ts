import type { IdeWebSocketTicket } from "./lspClient";
import { resolveWebSocketUrl } from "./lspClient";

export interface DapAdapterItem {
  adapterId: string;
  displayName: string;
  languages: string[];
  available: boolean;
  binaryPath: string | null;
  installHint: string;
}

export interface DapBreakpoint {
  relativePath: string;
  line: number;
  enabled: boolean;
  verified?: boolean;
  condition?: string;
  hitCondition?: string;
}

export interface DapStackFrame {
  id: number;
  name: string;
  relativePath: string | null;
  line: number;
  column: number;
}

export interface DapScope {
  name: string;
  variablesReference: number;
}

export interface DapVariable {
  evaluateName?: string;
  name: string;
  value: string;
  type: string;
  variablesReference: number;
}

export interface DapWatchItem {
  expression: string;
  value: string;
  error?: string;
}

export interface DapConsoleEntry {
  id: number;
  category: string;
  text: string;
}

export interface DapCapabilities {
  supportsSetVariable: boolean;
  supportsSetExpression: boolean;
  supportsEvaluateForHovers: boolean;
  supportsConditionalBreakpoints: boolean;
}

export interface DapSetValueResult {
  value: string;
  type?: string;
  variablesReference: number;
}

export interface DapApi {
  prepareDotNetDebug?(input: {
    rootPath: string;
    projectRelativePath: string;
    configuration?: string;
  }): Promise<{
    succeeded: boolean;
    programPath: string | null;
    cwd: string | null;
    diagnostics: Array<{
      severity: string;
      code: string;
      message: string;
      relativePath: string;
      line: number;
      column: number;
    }>;
    output: string;
  }>;
  listDapAdapters(rootPath: string): Promise<{ items: DapAdapterItem[] }>;
  createDapTicket(input: { rootPath: string; adapterId: string }): Promise<IdeWebSocketTicket>;
}

export type DapSessionState =
  | "idle"
  | "connecting"
  | "running"
  | "stopped"
  | "terminated"
  | "error";

export interface DapStoppedEvent {
  reason: string;
  threadId: number;
  description?: string;
  allThreadsStopped?: boolean;
}

export interface DapLaunchConfig {
  program: string;
  args?: string[];
  cwd?: string;
  stopOnEntry?: boolean;
  noDebug?: boolean;
  scriptName?: string;
  packageManager?: string;
  env?: Record<string, string>;
  targetKind?: string;
  adapterArgs?: string[];
}

export interface DapThread {
  id: number;
  name: string;
}

export interface DapEvaluateResult {
  result: string;
  type?: string;
  variablesReference: number;
}

export interface DapSessionClientOptions {
  rootPath: string;
  adapterId: string;
  ticket: IdeWebSocketTicket;
  requestTimeoutMs?: number;
  onStateChange?: (state: DapSessionState, detail?: string) => void;
  onStopped?: (event: DapStoppedEvent) => void;
  onOutput?: (entry: DapConsoleEntry) => void;
  onTerminated?: (detail?: string) => void;
}

interface DapProtocolMessage {
  seq?: number;
  type?: string;
  command?: string;
  event?: string;
  request_seq?: number;
  success?: boolean;
  message?: string;
  arguments?: unknown;
  body?: unknown;
}

interface PendingDapRequest {
  command: string;
  resolve: (body: Record<string, unknown>) => void;
  reject: (reason: Error) => void;
  timer: ReturnType<typeof setTimeout>;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

function normalizePath(path: string): string {
  const replaced = path.replace(/\\/g, "/");
  if (replaced === "/") {
    return "/";
  }
  return replaced.replace(/\/+$/, "");
}

function isAbsolutePath(path: string): boolean {
  return path.startsWith("/") || /^[a-zA-Z]:[\\/]/.test(path);
}

export function resolveWorkspacePath(rootPath: string, relativeOrAbsolute: string): string {
  const trimmed = relativeOrAbsolute.trim();
  if (!trimmed) {
    return normalizePath(rootPath);
  }
  if (isAbsolutePath(trimmed)) {
    return trimmed;
  }
  const normalizedRoot = normalizePath(rootPath);
  const cleanRel = trimmed.replace(/\\/g, "/").replace(/^\/+/, "");
  return normalizedRoot === "/" ? `/${cleanRel}` : `${normalizedRoot}/${cleanRel}`;
}

export function toWorkspaceRelativePath(absolutePath: string, rootPath: string): string | null {
  const normalizedFile = normalizePath(absolutePath);
  const normalizedRoot = normalizePath(rootPath);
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

export class DapSessionClient {
  private readonly rootPath: string;
  private readonly adapterId: string;
  private readonly ticket: IdeWebSocketTicket;
  private readonly requestTimeoutMs: number;
  private readonly onStateChange?: (state: DapSessionState, detail?: string) => void;
  private readonly onStopped?: (event: DapStoppedEvent) => void;
  private readonly onOutput?: (entry: DapConsoleEntry) => void;
  private readonly onTerminated?: (detail?: string) => void;

  private ws: WebSocket | null = null;
  private nextSeq = 1;
  private nextConsoleId = 1;
  private state: DapSessionState = "idle";
  private disposed = false;
  private activeThreadId = 1;
  public readonly capabilities: DapCapabilities = {
    supportsSetVariable: false,
    supportsSetExpression: false,
    supportsEvaluateForHovers: false,
    supportsConditionalBreakpoints: false,
  };
  public exitCode: number | null = null;
  private readonly breakpointSources = new Set<string>();
  private stopRevision = 0;
  private initializedEventReceived = false;
  private readonly initializedWaiters: Array<() => void> = [];
  private readonly pending = new Map<number, PendingDapRequest>();

  constructor(options: DapSessionClientOptions) {
    this.rootPath = options.rootPath;
    this.adapterId = options.adapterId;
    this.ticket = options.ticket;
    this.requestTimeoutMs = options.requestTimeoutMs ?? 20_000;
    this.onStateChange = options.onStateChange;
    this.onStopped = options.onStopped;
    this.onOutput = options.onOutput;
    this.onTerminated = options.onTerminated;
  }

  public get currentState(): DapSessionState {
    return this.state;
  }

  public get currentThreadId(): number {
    return this.activeThreadId;
  }

  public async connect(): Promise<void> {
    if (this.disposed) {
      throw new Error("DAP session client has been disposed");
    }
    this.setState("connecting");
    const wsUrl = resolveWebSocketUrl(this.ticket.wsUrl || this.ticket.wsPath);

    await new Promise<void>((resolve, reject) => {
      let settled = false;
      const fail = (err: Error): void => {
        if (settled) {
          return;
        }
        settled = true;
        if (!this.disposed) this.setState("error", err.message);
        reject(err);
      };

      let socket: WebSocket;
      try {
        socket = new WebSocket(wsUrl);
      } catch (err) {
        fail(err instanceof Error ? err : new Error(String(err)));
        return;
      }

      this.ws = socket;

      socket.addEventListener("open", () => {
        if (this.disposed) {
          socket.close();
          fail(new Error("DAP session disposed during connect"));
          return;
        }
        settled = true;
        resolve();
      });

      socket.addEventListener("message", (event: MessageEvent) => {
        this.handleRawMessage(event.data);
      });

      socket.addEventListener("error", () => {
        fail(new Error("DAP WebSocket connection error"));
      });

      socket.addEventListener("close", (event: CloseEvent) => {
        const reason = event.reason || `code ${event.code}`;
        this.resolveInitializedWaiters();
        this.rejectAllPending(new Error(`DAP WebSocket closed (${reason})`));
        if (!settled) {
          fail(new Error(`DAP WebSocket closed before open (${reason})`));
        } else if (!this.disposed && this.state !== "terminated") {
          this.setState("terminated", reason);
          this.onTerminated?.(reason);
        }
      });
    });

    const capabilities = await this.sendRequest("initialize", {
      clientID: "mistyberry-workbench",
      clientName: "MistyBerry",
      adapterID: this.adapterId,
      locale: (typeof document !== "undefined" && document.documentElement.lang) || "zh-CN",
      linesStartAt1: true,
      columnsStartAt1: true,
      pathFormat: "path",
      supportsVariableType: true,
      supportsRunInTerminalRequest: false,
    });
    for (const key of Object.keys(this.capabilities) as Array<keyof DapCapabilities>) {
      this.capabilities[key] = capabilities[key] === true;
    }
  }

  public async launch(
    config: DapLaunchConfig,
    breakpoints: readonly DapBreakpoint[] = [],
  ): Promise<void> {
    const program = resolveWorkspacePath(this.rootPath, config.program);
    const cwd = config.cwd ? resolveWorkspacePath(this.rootPath, config.cwd) : this.rootPath;

    const launchPromise = this.sendRequest("launch", {
      type: this.adapterId,
      request: "launch",
      name: `MistyBerry Debug (${this.adapterId})`,
      program,
      args: config.args ?? [],
      cwd,
      stopOnEntry: Boolean(config.stopOnEntry),
      stopAtEntry: Boolean(config.stopOnEntry),
      noDebug: config.noDebug,
      console: "internalConsole",
      scriptName: config.scriptName,
      packageManager: config.packageManager,
      env: config.env,
      targetKind: config.targetKind,
      adapterArgs: config.adapterArgs,
    });

    // Some adapters delay the launch response until configurationDone. Observe both
    // promises immediately so a failed launch never becomes an unhandled rejection.
    let launchFailed = false;
    const configure = async () => {
      await this.waitForInitializedEvent(1_500);
      if (this.state === "terminated" || launchFailed) return;
      await this.syncAllBreakpoints(breakpoints);
      if (!launchFailed) await this.configurationDone().catch(() => undefined);
    };
    try {
      await Promise.all([launchPromise, configure()]);
    } catch (error) {
      launchFailed = true;
      this.resolveInitializedWaiters();
      throw error;
    }
    if (this.state === "connecting" || this.state === "idle") {
      this.setState("running");
    }
  }

  public async setBreakpoints(
    relativePath: string,
    lines: readonly (number | Pick<DapBreakpoint, "line" | "condition" | "hitCondition">)[],
  ): Promise<Array<{ line: number; verified: boolean }>> {
    const absPath = resolveWorkspacePath(this.rootPath, relativePath);
    const byLine = new Map<number, Pick<DapBreakpoint, "line" | "condition" | "hitCondition">>();
    for (const entry of lines) {
      const { line, condition, hitCondition } = typeof entry === "number" ? { line: entry } : entry;
      if (line > 0) byLine.set(line, { line, condition, hitCondition });
    }
    const uniqueLines = [...byLine.keys()].sort((a, b) => a - b);
    const body = await this.sendRequest("setBreakpoints", {
      source: {
        name: relativePath.split("/").pop() ?? relativePath,
        path: absPath,
      },
      breakpoints: uniqueLines.map((line) => byLine.get(line)),
      lines: uniqueLines,
      sourceModified: false,
    });
    if (uniqueLines.length) this.breakpointSources.add(relativePath);
    else this.breakpointSources.delete(relativePath);
    const rawList = Array.isArray(body.breakpoints) ? body.breakpoints : [];
    return rawList.map((entry, index) => {
      if (isRecord(entry)) {
        return {
          line: typeof entry.line === "number" ? entry.line : (uniqueLines[index] ?? 0),
          verified: Boolean(entry.verified),
        };
      }
      return {
        line: uniqueLines[index] ?? 0,
        verified: false,
      };
    });
  }

  public async syncAllBreakpoints(
    breakpoints: readonly DapBreakpoint[],
  ): Promise<Map<string, Map<number, boolean>>> {
    // DAP replaces a source's full list. Explicitly clear files whose last point was removed.
    const grouped = new Map<string, DapBreakpoint[]>();
    for (const path of this.breakpointSources) grouped.set(path, []);
    for (const bp of breakpoints) {
      const list = grouped.get(bp.relativePath) ?? [];
      if (bp.enabled) {
        list.push(bp);
      }
      grouped.set(bp.relativePath, list);
    }

    const verifiedMap = new Map<string, Map<number, boolean>>();
    for (const [relativePath, lines] of grouped.entries()) {
      const results = await this.setBreakpoints(relativePath, lines);
      const fileMap = new Map<number, boolean>();
      for (const item of results) {
        fileMap.set(item.line, item.verified);
      }
      verifiedMap.set(relativePath, fileMap);
    }
    return verifiedMap;
  }

  public async configurationDone(): Promise<void> {
    await this.sendRequest("configurationDone", {});
  }

  public async setExceptionBreakpoints(filters: readonly string[] = []): Promise<void> {
    await this.sendRequest("setExceptionBreakpoints", { filters });
  }

  private async resume(command: string, threadId = this.activeThreadId): Promise<void> {
    const revision = this.stopRevision;
    await this.sendRequest(command, { threadId });
    // A very short step can stop again before the corresponding response arrives.
    if (revision === this.stopRevision && this.state !== "terminated") this.setState("running");
  }

  public continue(threadId?: number): Promise<void> {
    return this.resume("continue", threadId);
  }

  public next(threadId?: number): Promise<void> {
    return this.resume("next", threadId);
  }

  public stepIn(threadId?: number): Promise<void> {
    return this.resume("stepIn", threadId);
  }

  public stepOut(threadId?: number): Promise<void> {
    return this.resume("stepOut", threadId);
  }

  public async pause(threadId?: number): Promise<void> {
    await this.sendRequest("pause", {
      threadId: threadId ?? this.activeThreadId,
    });
  }

  public async disconnect(terminateDebuggee = true): Promise<void> {
    if (this.ws && this.ws.readyState === WebSocket.OPEN) {
      try {
        await this.sendRequest("disconnect", {
          restart: false,
          terminateDebuggee,
        });
      } catch {
        // Ignore disconnect errors if adapter already terminated.
      }
    }
    this.dispose();
  }

  public async getThreads(): Promise<DapThread[]> {
    const body = await this.sendRequest("threads", {});
    const rawThreads = Array.isArray(body.threads) ? body.threads : [];
    const threads: DapThread[] = [];
    for (const item of rawThreads) {
      if (isRecord(item) && typeof item.id === "number") {
        threads.push({
          id: item.id,
          name: typeof item.name === "string" ? item.name : `Thread #${item.id}`,
        });
      }
    }
    return threads;
  }

  public async getStackTrace(
    threadId: number,
    startFrame = 0,
    levels = 40,
  ): Promise<DapStackFrame[]> {
    const body = await this.sendRequest("stackTrace", {
      threadId,
      startFrame,
      levels,
    });
    const rawFrames = Array.isArray(body.stackFrames) ? body.stackFrames : [];
    const frames: DapStackFrame[] = [];
    for (const item of rawFrames) {
      if (!isRecord(item) || typeof item.id !== "number") {
        continue;
      }
      let relativePath: string | null = null;
      if (isRecord(item.source) && typeof item.source.path === "string") {
        relativePath =
          toWorkspaceRelativePath(
            resolveWorkspacePath(this.rootPath, item.source.path),
            this.rootPath,
          ) || null;
      }
      frames.push({
        id: item.id,
        name: typeof item.name === "string" ? item.name : "<unknown>",
        relativePath,
        line: typeof item.line === "number" ? item.line : 1,
        column: typeof item.column === "number" ? item.column : 1,
      });
    }
    return frames;
  }

  public async getScopes(frameId: number): Promise<DapScope[]> {
    const body = await this.sendRequest("scopes", { frameId });
    const rawScopes = Array.isArray(body.scopes) ? body.scopes : [];
    const scopes: DapScope[] = [];
    for (const item of rawScopes) {
      if (
        isRecord(item) &&
        typeof item.name === "string" &&
        typeof item.variablesReference === "number"
      ) {
        scopes.push({
          name: item.name,
          variablesReference: item.variablesReference,
        });
      }
    }
    return scopes;
  }

  public async getVariables(variablesReference: number, count?: number): Promise<DapVariable[]> {
    if (variablesReference <= 0) {
      return [];
    }
    const body = await this.sendRequest("variables", { variablesReference, count });
    const rawVars = Array.isArray(body.variables) ? body.variables : [];
    const variables: DapVariable[] = [];
    for (const item of rawVars) {
      if (count && variables.length >= count) break;
      if (!isRecord(item) || typeof item.name !== "string") {
        continue;
      }
      variables.push({
        name: item.name,
        evaluateName: typeof item.evaluateName === "string" ? item.evaluateName : undefined,
        value: typeof item.value === "string" ? item.value : String(item.value ?? ""),
        type: typeof item.type === "string" ? item.type : "",
        variablesReference:
          typeof item.variablesReference === "number" ? item.variablesReference : 0,
      });
    }
    return variables;
  }

  public setVariable(
    variablesReference: number,
    name: string,
    value: string,
  ): Promise<DapSetValueResult> {
    return this.assign("setVariable", { variablesReference, name, value });
  }

  public setExpression(
    expression: string,
    value: string,
    frameId?: number,
  ): Promise<DapSetValueResult> {
    return this.assign("setExpression", { expression, value, frameId });
  }

  private async assign(command: string, args: Record<string, unknown>): Promise<DapSetValueResult> {
    const body = await this.sendRequest(command, args);
    return {
      value: String(body.value ?? args.value),
      type: typeof body.type === "string" ? body.type : undefined,
      variablesReference: typeof body.variablesReference === "number" ? body.variablesReference : 0,
    };
  }

  public async evaluate(
    expression: string,
    frameId?: number,
    context: "watch" | "repl" | "hover" | "variables" = "watch",
  ): Promise<DapEvaluateResult> {
    const args: Record<string, unknown> = {
      expression,
      context,
    };
    if (frameId !== undefined) {
      args.frameId = frameId;
    }
    const body = await this.sendRequest("evaluate", args);
    return {
      result: typeof body.result === "string" ? body.result : String(body.result ?? ""),
      type: typeof body.type === "string" ? body.type : undefined,
      variablesReference: typeof body.variablesReference === "number" ? body.variablesReference : 0,
    };
  }

  public dispose(): void {
    if (this.disposed) {
      return;
    }
    this.disposed = true;
    const socket = this.ws;
    this.ws = null;
    this.resolveInitializedWaiters();
    this.rejectAllPending(new Error("DAP session disposed"));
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
    if (this.state !== "terminated") {
      this.setState("terminated");
      this.onTerminated?.();
    }
  }

  private waitForInitializedEvent(timeoutMs: number): Promise<void> {
    if (this.initializedEventReceived) {
      return Promise.resolve();
    }
    return new Promise<void>((resolve) => {
      let done = false;
      const finish = (): void => {
        if (done) {
          return;
        }
        done = true;
        clearTimeout(timer);
        resolve();
      };
      const timer = setTimeout(finish, timeoutMs);
      this.initializedWaiters.push(finish);
    });
  }

  private resolveInitializedWaiters(): void {
    while (this.initializedWaiters.length > 0) {
      const fn = this.initializedWaiters.shift();
      fn?.();
    }
  }

  private setState(next: DapSessionState, detail?: string): void {
    if (this.state === next && detail === undefined) {
      return;
    }
    this.state = next;
    this.onStateChange?.(next, detail);
  }

  private sendRequest(
    command: string,
    args: Record<string, unknown>,
  ): Promise<Record<string, unknown>> {
    const socket = this.ws;
    if (!socket || this.state === "terminated" || socket.readyState !== WebSocket.OPEN) {
      return Promise.reject(
        new Error(`Cannot send DAP request "${command}": WebSocket is not open`),
      );
    }
    const seq = this.nextSeq++;
    return new Promise<Record<string, unknown>>((resolve, reject) => {
      const timer = setTimeout(() => {
        this.pending.delete(seq);
        reject(new Error(`DAP request "${command}" timed out after ${this.requestTimeoutMs}ms`));
      }, this.requestTimeoutMs);

      this.pending.set(seq, { command, resolve, reject, timer });

      try {
        socket.send(
          JSON.stringify({
            seq,
            type: "request",
            command,
            arguments: args,
          }),
        );
      } catch (err) {
        clearTimeout(timer);
        this.pending.delete(seq);
        reject(err instanceof Error ? err : new Error(String(err)));
      }
    });
  }

  private handleRawMessage(rawData: unknown): void {
    if (this.disposed || typeof rawData !== "string") {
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
    const msg = parsed as DapProtocolMessage;

    if (msg.type === "response" && typeof msg.request_seq === "number") {
      const pending = this.pending.get(msg.request_seq);
      if (!pending) {
        return;
      }
      this.pending.delete(msg.request_seq);
      clearTimeout(pending.timer);
      if (msg.success) {
        pending.resolve(isRecord(msg.body) ? msg.body : {});
      } else {
        const message =
          typeof msg.message === "string" && msg.message.length > 0
            ? msg.message
            : `DAP command "${pending.command}" failed`;
        pending.reject(new Error(message));
      }
      return;
    }

    if (msg.type === "event" && typeof msg.event === "string") {
      this.handleEvent(msg.event, isRecord(msg.body) ? msg.body : {});
    }
  }

  private handleEvent(eventName: string, body: Record<string, unknown>): void {
    if (this.state === "terminated" && eventName !== "output" && eventName !== "exited") return;
    switch (eventName) {
      case "initialized": {
        this.initializedEventReceived = true;
        this.resolveInitializedWaiters();
        break;
      }
      case "stopped": {
        this.stopRevision++;
        const threadId = typeof body.threadId === "number" ? body.threadId : this.activeThreadId;
        this.activeThreadId = threadId;
        const reason = typeof body.reason === "string" ? body.reason : "pause";
        const description = typeof body.description === "string" ? body.description : undefined;
        const allThreadsStopped =
          typeof body.allThreadsStopped === "boolean" ? body.allThreadsStopped : undefined;
        this.setState("stopped", reason);
        this.onStopped?.({
          reason,
          threadId,
          description,
          allThreadsStopped,
        });
        break;
      }
      case "continued": {
        this.setState("running");
        break;
      }
      case "output": {
        const text = typeof body.output === "string" ? body.output : "";
        if (text.length > 0) {
          const category = typeof body.category === "string" ? body.category : "console";
          this.onOutput?.({
            id: this.nextConsoleId++,
            category,
            text,
          });
        }
        break;
      }
      case "exited": {
        this.exitCode = typeof body.exitCode === "number" ? body.exitCode : 0;
        this.onOutput?.({
          id: this.nextConsoleId++,
          category: "console",
          text: `[exit ${this.exitCode}]\n`,
        });
        break;
      }
      case "terminated": {
        this.resolveInitializedWaiters();
        this.setState("terminated");
        this.rejectAllPending(new Error("DAP session terminated"));
        this.onTerminated?.("terminated");
        break;
      }
      default:
        break;
    }
  }

  private rejectAllPending(error: Error): void {
    for (const pending of this.pending.values()) {
      clearTimeout(pending.timer);
      pending.reject(error);
    }
    this.pending.clear();
  }
}
