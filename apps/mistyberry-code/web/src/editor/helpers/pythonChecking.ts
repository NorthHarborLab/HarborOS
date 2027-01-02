import type * as Monaco from "monaco-editor";
import SyntaxWorker from "./nativeSyntax.worker?worker";
import type { PythonImports } from "./pythonImports";
import { loadPythonSources, type PythonProject } from "./pythonSources";
import { byteLimit, fileByteLimit } from "./projectFiles";

import { connectPyright } from "./pyrightClient";
import { type LanguageContext, bindProjectLanguage, publishDiagnostics } from "./projectLanguage";
type PythonClient = ReturnType<typeof connectPyright>;

export function bindPythonProject(
  api: typeof Monaco,
  model: Monaco.editor.ITextModel,
  context: LanguageContext,
) {
  const { rootPath, relativePath } = context.entry;
  const parser = new SyntaxWorker();
  let disposed = false;
  let client: PythonClient | undefined;
  let files = new Map<string, string>();
  let signature = "";
  let dependencyBytes = 0;
  const encoder = new TextEncoder();
  let running: { version: number; ready: Promise<PythonClient | undefined> } | undefined;
  let debounce: ReturnType<typeof setTimeout> | undefined;
  let deadline: ReturnType<typeof setTimeout> | undefined;
  let revision = 0;
  const requests = new Map<number, (value?: PythonImports) => void>();
  const valid = () => !disposed && context.valid() && !model.isDisposed();
  const current = (version: number) => valid() && model.getVersionId() === version;
  function fail() {
    if (!valid()) return;
    dispose();
    context.fail("Python 项目分析不可用，请确认读取权限、文件大小与本地语言包");
  }
  parser.onerror = parser.onmessageerror = fail;
  parser.onmessage = ({ data }: MessageEvent<{ version: number; result?: PythonImports }>) => {
    requests.get(data.version)?.(data.result);
  };
  function inspect(text: string): Promise<PythonImports> {
    if (!valid() || text.length > fileByteLimit || encoder.encode(text).length > fileByteLimit)
      throw new Error("Python 文件超出分析范围");
    const id = ++revision;
    return new Promise((resolve, reject) => {
      requests.set(id, (value) => {
        requests.delete(id);
        if (value) resolve(value);
        else reject(new Error("Python 导入解析已中止"));
      });
      parser.postMessage({ version: id, text, language: "python", importsOnly: true });
    });
  }
  function report(project: PythonProject) {
    const count = project.sources.size - 1;
    const detail = [
      "Pyright · " + (project.config || "默认配置"),
      count + " 个依赖",
      Math.ceil((dependencyBytes + encoder.encode(model.getValue()).length) / 1024) + " KiB",
    ];
    if (project.limited) detail.push("已达分析上限");
    if (project.partial) detail.push("部分导入或配置未解析");
    context.state({
      label: (project.limited || project.partial ? "部分 " : "") + count,
      detail: detail.join(" · "),
    });
  }
  async function prepare(version: number) {
    const text = model.getValue();
    const first = await inspect(text);
    if (!current(version)) return;
    const key = JSON.stringify(first);
    if (client && signature === key && dependencyBytes + encoder.encode(text).length <= byteLimit) {
      if (!(await client.ready) || !current(version)) return;
      client.change(text, version);
      files.set(relativePath, text);
      return client;
    }
    client?.dispose();
    client = undefined;
    files.clear();
    context.state({ label: "读取中", detail: "正在读取 Python 项目依赖" });
    const entry = { ...context.entry, content: text };
    const project = await loadPythonSources(
      context.reader,
      entry,
      context.tabs(),
      () => current(version),
      inspect,
      first,
    );
    if (!current(version)) return;
    signature = key;
    dependencyBytes = project.bytes - encoder.encode(text).length;
    files = new Map(project.sources);
    const next = connectPyright(
      project,
      relativePath,
      version,
      (checked, items) => {
        if (client !== next || !current(checked)) return;
        clearTimeout(deadline);
        publishDiagnostics(api, model, items, "Pyright");
        report(project);
      },
      fail,
    );
    client = next;
    if ((await next.ready) && current(version)) return next;
  }
  function analyze() {
    if (!valid()) return Promise.resolve(undefined);
    const version = model.getVersionId();
    if (running?.version === version) return running.ready;
    clearTimeout(debounce);
    clearTimeout(deadline);
    deadline = setTimeout(fail, 25000);
    const ready = prepare(version).catch(() => {
      if (current(version)) fail();
      return undefined;
    });
    running = { version, ready };
    return ready;
  }
  const language = bindProjectLanguage(
    "python",
    api,
    model,
    rootPath,
    analyze,
    valid,
    () => files,
    context.open,
  );
  const changes = model.onDidChangeContent(() => {
    clearTimeout(debounce);
    clearTimeout(deadline);
    publishDiagnostics(api, model, [], "Pyright");
    debounce = setTimeout(analyze, 300);
  });
  const closing = model.onWillDispose(dispose);
  function dispose() {
    if (disposed) return;
    disposed = true;
    clearTimeout(debounce);
    clearTimeout(deadline);
    for (const cancel of requests.values()) cancel();
    parser.terminate();
    client?.dispose();
    files.clear();
    language.dispose();
    changes.dispose();
    closing.dispose();
    publishDiagnostics(api, model, [], "Pyright");
  }
  void analyze();
  return { dispose };
}
