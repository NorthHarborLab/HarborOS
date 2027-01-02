import { unpack } from "./packedResources";
import workerUrl from "@typefox/pyright-browser/dist/pyright.worker.js?url";
import { definitionPath } from "./languageProtocol";
import { object } from "./projectConfig";
import type { PythonProject } from "./pythonSources";

export const fileUri = (path: string) =>
  "file:///project/" + path.split("/").map(encodeURIComponent).join("/");

export function connectPyright(
  project: PythonProject,
  path: string,
  version: number,
  diagnostics: (version: number, issues: unknown[]) => void,
  fail: () => void,
) {
  const uri = fileUri(path);
  const worker = new Worker(workerUrl);
  let next = 0,
    closed = false;
  const calls = new Map<number, (result?: unknown) => void>();
  const post = (message: object) => {
    if (!closed) worker.postMessage({ jsonrpc: "2.0", ...message });
  };
  function request(method: string, params: object): Promise<unknown> {
    if (closed) return Promise.resolve(undefined);
    const id = ++next;
    return new Promise((resolve) => {
      const timeout = setTimeout(() => {
        calls.delete(id);
        post({ method: "$/cancelRequest", params: { id } });
        resolve(undefined);
      }, 12000);
      calls.set(id, (result) => {
        clearTimeout(timeout);
        calls.delete(id);
        resolve(result);
      });
      post({ id, method, params });
    });
  }
  worker.onerror = worker.onmessageerror = () => {
    if (!closed) fail();
  };
  worker.onmessage = ({ data }: MessageEvent<unknown>) => {
    if (closed || !object(data)) return;
    const { method, id, params } = data;
    if (method === "workspace/configuration" && object(params) && Array.isArray(params.items)) {
      const settings = {
        extraPaths: project.extraPaths.map((dir) => "/project/" + dir),
        autoSearchPaths: false,
        diagnosticMode: "openFilesOnly",
        useLibraryCodeForTypes: false,
        typeCheckingMode: project.mode,
        autoImportCompletions: false,
        logLevel: "Error",
      };
      post({
        id,
        result: params.items.map((item) =>
          object(item) && item.section === "python.analysis" ? settings : {},
        ),
      });
    } else if (method === "textDocument/publishDiagnostics" && object(params)) {
      if (
        definitionPath(params.uri, project.sources) === path &&
        typeof params.version === "number" &&
        Array.isArray(params.diagnostics)
      )
        diagnostics(params.version, params.diagnostics);
    } else if (typeof method === "string" && id != null) {
      // 仅支持查询设置，不能由语言服务请求写入工作区或调用客户端命令。
      post({ id, error: { code: -32601, message: "Method not supported" } });
    } else if (typeof id === "number") calls.get(id)?.(data.result);
  };
  const ready = (async () => {
    const { default: stdlib } = await import("virtual:mistyberry-code/pythonStdlib");
    if (closed) return false;
    const files: Record<string, string> = unpack(stdlib);
    for (const [name, content] of project.sources) files["/project/" + name] = content;
    worker.postMessage({ type: "browser/boot", mode: "foreground" });
    const result = await request("initialize", {
      processId: null,
      rootUri: "file:///project",
      workspaceFolders: [{ uri: "file:///project", name: "project" }],
      capabilities: {
        workspace: { configuration: true },
        textDocument: { publishDiagnostics: { versionSupport: true } },
      },
      initializationOptions: { files },
    });
    if (closed) return false;
    if (!object(result) || !object(result.capabilities)) throw new Error("Python 语言服务未就绪");
    post({ method: "initialized", params: {} });
    post({
      method: "textDocument/didOpen",
      params: {
        textDocument: { uri, version, languageId: "python", text: project.sources.get(path) },
      },
    });
    return true;
  })().catch(() => {
    if (!closed) fail();
    return false;
  });
  return {
    ready,
    change(text: string, version: number) {
      post({
        method: "textDocument/didChange",
        params: { textDocument: { uri, version }, contentChanges: [{ text }] },
      });
    },
    query(kind: "completion" | "definition" | "hover", line: number, character: number) {
      return request("textDocument/" + kind, {
        textDocument: { uri },
        position: { line, character },
      });
    },
    dispose() {
      if (closed) return;
      closed = true;
      for (const done of calls.values()) done();
      worker.terminate();
    },
  };
}
