import type * as Monaco from "monaco-editor";
import Worker from "./csharp.worker?worker";
import type { LanguageContext } from "./projectLanguage";
import { bindProjectLanguage, publishDiagnostics } from "./projectLanguage";
import { loadCSharpProject } from "./csharpProject";
import { byteLimit, fileByteLimit } from "./projectFiles";

const STARTUP_STALL_TIMEOUT_MS = 45_000;
const STARTUP_MAX_TIMEOUT_MS = 180_000;
const ANALYSIS_TIMEOUT_MS = 90_000;
const IDLE_DISPOSE_MS = 60_000;
const DEFAULT_ERROR = "C# 项目分析不可用，请确认文件读取权限、分析大小与本地 Roslyn 语言包";
const STARTUP_TIMEOUT_ERROR = "C# 项目分析加载超时，请检查网络连接后重试";
const ANALYSIS_TIMEOUT_ERROR = "C# 项目分析超时，请缩小项目范围或稍后重试";

interface WorkerMessage {
  type?: "progress" | "ready";
  loaded?: number;
  total?: number;
  id?: number;
  value?: unknown;
  failed?: boolean;
  cancelled?: boolean;
  error?: string;
}

interface WorkerOwner {
  onMessage(data: WorkerMessage): void;
  onProgress(loaded: number, total: number): void;
  onReady(): void;
  onError(reason: string): void;
}

let sharedWorker: Worker | undefined;
let runtimeReady = false;
let workerSequence = 0;
let idleTimer: ReturnType<typeof setTimeout> | undefined;
let activeOwner: WorkerOwner | undefined;
let lastProgress: { loaded: number; total: number } | undefined;

export function resetCSharpWorkerForTests() {
  clearTimeout(idleTimer);
  idleTimer = undefined;
  activeOwner = undefined;
  sharedWorker?.terminate();
  sharedWorker = undefined;
  runtimeReady = false;
  lastProgress = undefined;
  workerSequence = 0;
}

function terminateSharedWorker() {
  clearTimeout(idleTimer);
  idleTimer = undefined;
  sharedWorker?.terminate();
  sharedWorker = undefined;
  runtimeReady = false;
  lastProgress = undefined;
}

function acquireSharedWorker(owner: WorkerOwner): Worker {
  clearTimeout(idleTimer);
  idleTimer = undefined;
  activeOwner = owner;
  if (!sharedWorker) {
    const worker = new Worker();
    worker.onerror = () => {
      if (sharedWorker !== worker) return;
      terminateSharedWorker();
      activeOwner?.onError("Roslyn Worker 运行异常");
    };
    worker.onmessageerror = () => {
      if (sharedWorker !== worker) return;
      terminateSharedWorker();
      activeOwner?.onError("Roslyn Worker 消息反序列化失败");
    };
    worker.onmessage = ({ data }: MessageEvent<WorkerMessage>) => {
      if (sharedWorker !== worker || !data || typeof data !== "object") return;
      if (data.type === "progress") {
        const loaded = typeof data.loaded === "number" ? data.loaded : 0;
        const total = typeof data.total === "number" ? data.total : 0;
        lastProgress = { loaded, total };
        activeOwner?.onProgress(loaded, total);
        return;
      }
      if (data.type === "ready") {
        runtimeReady = true;
        activeOwner?.onReady();
        return;
      }
      if (!data.failed && !data.cancelled) {
        runtimeReady = true;
      }
      activeOwner?.onMessage(data);
    };
    sharedWorker = worker;
    worker.postMessage({ kind: "warmup" });
  } else if (lastProgress && !runtimeReady) {
    owner.onProgress(lastProgress.loaded, lastProgress.total);
  }
  return sharedWorker;
}

function releaseSharedWorker(owner: WorkerOwner) {
  if (activeOwner === owner) {
    activeOwner = undefined;
  }
  if (!activeOwner && sharedWorker) {
    clearTimeout(idleTimer);
    idleTimer = setTimeout(() => {
      if (!activeOwner) {
        terminateSharedWorker();
      }
    }, IDLE_DISPOSE_MS);
  }
}

export function bindCSharpProject(
  api: typeof Monaco,
  model: Monaco.editor.ITextModel,
  context: LanguageContext,
) {
  const encoder = new TextEncoder();
  const { rootPath, relativePath: path } = context.entry;
  let disposed = false;
  let project: Awaited<ReturnType<typeof loadCSharpProject>> | undefined;
  let overhead = 0;
  let debounce: ReturnType<typeof setTimeout> | undefined;
  const pending = new Map<
    number,
    {
      resolve: (value?: unknown) => void;
      refresh: () => void;
      cancel: () => void;
    }
  >();
  const valid = () => !disposed && context.valid() && !model.isDisposed();
  const current = (version: number) => valid() && version === model.getVersionId();
  function fail(message = DEFAULT_ERROR, detail?: string, resetWorker = false) {
    if (detail) {
      console.error("[mistyberry-code] C# Roslyn analysis failed:", detail);
    }
    if (resetWorker) {
      terminateSharedWorker();
    }
    if (!valid()) return;
    dispose();
    context.fail(message);
  }
  const owner: WorkerOwner = {
    onProgress(loaded, total) {
      if (!valid()) return;
      for (const item of pending.values()) item.refresh();
      if (total > 0 && loaded >= total) {
        context.state({
          label: "分析中",
          detail: "本地 Roslyn 语言包下载完成，正在初始化并分析 C# 项目",
        });
      } else {
        const percent = total > 0 ? Math.min(99, Math.round((loaded / total) * 100)) : 0;
        context.state({
          label: total > 0 ? `加载 ${percent}%` : "加载中",
          detail:
            total > 0
              ? `正在加载本地 Roslyn 语言包 (${loaded}/${total})`
              : "正在加载本地 Roslyn 语言包",
        });
      }
    },
    onReady() {
      if (!valid()) return;
      for (const item of pending.values()) item.refresh();
      if (pending.size > 0) {
        context.state({ label: "分析中", detail: "本地 Roslyn 已就绪，正在分析 C# 项目" });
      }
    },
    onMessage(data) {
      if (typeof data.id !== "number") return;
      const entry = pending.get(data.id);
      if (!entry) return;
      if (data.failed) {
        fail(DEFAULT_ERROR, data.error, !runtimeReady);
      } else if (data.cancelled) {
        entry.cancel();
      } else {
        entry.resolve(data.value);
      }
    },
    onError(reason) {
      fail(DEFAULT_ERROR, reason, true);
    },
  };
  const worker = acquireSharedWorker(owner);

  function request(payload: object): Promise<unknown> {
    if (!valid()) return Promise.resolve(undefined);
    const id = ++workerSequence;
    return new Promise((resolve) => {
      const loading = !runtimeReady;
      let stallTimer: ReturnType<typeof setTimeout> | undefined;
      let maxTimer: ReturnType<typeof setTimeout> | undefined;
      const clearTimers = () => {
        clearTimeout(stallTimer);
        clearTimeout(maxTimer);
        stallTimer = undefined;
        maxTimer = undefined;
      };
      const onTimeout = () => {
        clearTimers();
        pending.delete(id);
        const stillLoading = !runtimeReady;
        resolve(undefined);
        fail(
          stillLoading ? STARTUP_TIMEOUT_ERROR : ANALYSIS_TIMEOUT_ERROR,
          stillLoading ? "Roslyn runtime download/startup timeout" : "Roslyn analysis timeout",
          true,
        );
      };
      const armStall = () => {
        clearTimeout(stallTimer);
        stallTimer = setTimeout(
          onTimeout,
          runtimeReady ? ANALYSIS_TIMEOUT_MS : STARTUP_STALL_TIMEOUT_MS,
        );
      };
      armStall();
      if (loading) {
        maxTimer = setTimeout(onTimeout, STARTUP_MAX_TIMEOUT_MS);
      }
      pending.set(id, {
        resolve(value) {
          clearTimers();
          pending.delete(id);
          resolve(value);
        },
        refresh() {
          armStall();
        },
        cancel() {
          clearTimers();
          pending.delete(id);
          resolve(undefined);
        },
      });
      worker.postMessage({ ...payload, id });
    });
  }
  const client = {
    query: (kind: string, line: number, column: number) => request({ kind, line, column }),
  };
  async function prepare(version: number) {
    const text = model.getValue();
    const bytes = encoder.encode(text).length;
    if (bytes > fileByteLimit || bytes + overhead > byteLimit)
      throw Error("C# 文件超出分析大小限制");
    let diagnostics: unknown;
    if (!project) {
      context.state({
        label: runtimeReady ? "读取中" : "加载中",
        detail: runtimeReady ? "正在读取 C# 项目" : "正在读取 C# 项目并加载本地 Roslyn",
      });
      const snapshot = await loadCSharpProject(
        context.reader,
        { ...context.entry, content: text },
        context.tabs(),
        () => current(version),
      );
      if (!current(version)) return;
      project = snapshot;
      overhead = project.bytes - bytes;
      diagnostics = await request({
        kind: "initialize",
        project: { path, projects: project.projects },
      });
    } else {
      project.sources.set(path, text);
      diagnostics = await request({ kind: "change", text });
    }
    if (!current(version)) return;
    if (!Array.isArray(diagnostics)) throw Error("Roslyn 未返回有效诊断结果");
    publishDiagnostics(api, model, diagnostics, "Roslyn");
    const count = project.sources.size - 1;
    const detail = [
      "Roslyn · " + (project.config || "当前目录"),
      project.projects.length + " 个项目",
      count + " 个依赖",
      Math.ceil((bytes + overhead) / 1024) + " KiB",
      "常用 .NET 11 参考程序集",
    ];
    if (project.limited) detail.push("已达分析上限");
    if (project.partial) detail.push("部分配置或依赖未解析");
    context.state({
      label: (project.limited || project.partial ? "部分 " : "") + count,
      detail: detail.join(" · "),
    });
    return client;
  }
  let running: { version: number; ready: ReturnType<typeof prepare> } | undefined;
  function analyze() {
    if (!valid()) return Promise.resolve(undefined);
    clearTimeout(debounce);
    const version = model.getVersionId();
    if (running?.version === version) return running.ready;
    const ready = prepare(version).catch((error) => {
      if (current(version)) {
        fail(DEFAULT_ERROR, error instanceof Error ? error.message : String(error));
      }
      return undefined;
    });
    running = { version, ready };
    return ready;
  }
  const language = bindProjectLanguage(
    "csharp",
    api,
    model,
    rootPath,
    analyze,
    valid,
    () => project?.sources ?? new Map(),
    context.open,
  );
  const changes = model.onDidChangeContent(() => {
    clearTimeout(debounce);
    publishDiagnostics(api, model, [], "Roslyn");
    debounce = setTimeout(analyze, 300);
  });
  const closing = model.onWillDispose(dispose);
  function dispose() {
    if (disposed) return;
    disposed = true;
    clearTimeout(debounce);
    for (const item of pending.values()) item.cancel();
    pending.clear();
    releaseSharedWorker(owner);
    project = undefined;
    language.dispose();
    changes.dispose();
    closing.dispose();
    publishDiagnostics(api, model, [], "Roslyn");
  }
  void analyze();
  return { dispose };
}
