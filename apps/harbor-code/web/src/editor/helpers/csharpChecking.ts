import type * as Monaco from "monaco-editor";
import Worker from "./csharp.worker?worker";
import type { LanguageContext } from "./projectLanguage";
import { bindProjectLanguage, publishDiagnostics } from "./projectLanguage";
import { loadCSharpProject } from "./csharpProject";
import { byteLimit } from "./projectFiles";

export function bindCSharpProject(
  api: typeof Monaco,
  model: Monaco.editor.ITextModel,
  context: LanguageContext,
) {
  const worker = new Worker();
  const encoder = new TextEncoder();
  const { rootPath, relativePath: path } = context.entry;
  let disposed = false;
  let sequence = 0;
  let project: Awaited<ReturnType<typeof loadCSharpProject>> | undefined;
  let overhead = 0;
  let debounce: ReturnType<typeof setTimeout> | undefined;
  const pending = new Map<number, (value?: unknown) => void>();
  const valid = () => !disposed && context.valid() && !model.isDisposed();
  const current = (version: number) => valid() && version === model.getVersionId();
  function fail() {
    if (!valid()) return;
    dispose();
    context.fail("C# 项目分析不可用，请确认文件读取权限、分析大小与本地 Roslyn 语言包");
  }
  worker.onerror = worker.onmessageerror = fail;
  worker.onmessage = ({ data }) => {
    if (data.failed) fail();
    else pending.get(data.id)?.(data.value);
  };
  function request(payload: object): Promise<unknown> {
    if (!valid()) return Promise.resolve(undefined);
    const id = ++sequence;
    return new Promise((resolve) => {
      const deadline = setTimeout(fail, 25000);
      pending.set(id, (value) => {
        clearTimeout(deadline);
        pending.delete(id);
        resolve(value);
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
    if (bytes > 512 * 1024 || bytes + overhead > byteLimit) throw Error();
    let diagnostics: unknown;
    if (!project) {
      context.state({ label: "读取中", detail: "正在读取 C# 项目并加载本地 Roslyn" });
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
    if (!Array.isArray(diagnostics)) throw Error();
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
    const ready = prepare(version).catch(() => {
      if (current(version)) fail();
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
    for (const cancel of pending.values()) cancel();
    worker.terminate();
    project = undefined;
    language.dispose();
    changes.dispose();
    closing.dispose();
    publishDiagnostics(api, model, [], "Roslyn");
  }
  void analyze();
  return { dispose };
}
