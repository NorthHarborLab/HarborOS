import type { DesktopDevEditor } from "@desktop/contracts";
import { canOpenApp, type AppManifest } from "@desktop/core";
import { parseAiJson } from "../aiAdmin/json";
import { request } from "../auth/api";
import { requestUrl, type RequestQueryValue } from "../auth/requestUrl";
import { canUseModulePermission } from "../desktop/moduleAccess";
import {
  parseDevDapAdapterList,
  parseDevEditorCopyFromHostResult,
  parseDevEditorDeleteEntryResult,
  parseDevEditorEntryMutationResult,
  parseDevEditorFile,
  parseDevEditorFileDiff,
  parseDevEditorInspectResult,
  parseDevEditorReplaceResult,
  parseDevEditorSearchResult,
  parseDevEditorTreeResult,
  parseDevEditorUploadFileResult,
  parseDevEditorWorkspaceList,
  parseDevEditorWriteFileResult,
  parseDevIdeWebSocketTicket,
  parseDevLspServerList,
  parseDevSolutionBuildResult,
  parseDevSolutionInspectResult,
  parseDevSolutionMutationResult,
  parseDevSolutionTestResult,
} from "./json";

export function canUseDevEditor(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  permission: string,
): boolean {
  return Boolean(
    installed &&
    running.devEditor === true &&
    installed.devEditor === true &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    canUseModulePermission(running, installed, permissions, "dev.editor/read") &&
    canUseModulePermission(running, installed, permissions, permission),
  );
}

function queryValues(input?: object): Record<string, RequestQueryValue> | undefined {
  if (!input) return undefined;
  const entries = Object.entries(input).filter(
    ([, value]) => value !== undefined && value !== null && value !== "",
  );
  return entries.length ? Object.fromEntries(entries) : undefined;
}

export function createDevEditorBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
}): DesktopDevEditor {
  const permission = (action: "read" | "write") => `dev.editor/${action}`;

  function requireAccess(action: "read" | "write"): void {
    if (options.signal.aborted || !options.active() || !options.can(permission(action))) {
      throw Object.assign(new Error("没有代码编辑器操作权限，或模块权限已撤销"), {
        code: "FORBIDDEN",
        status: 403,
      });
    }
  }

  async function send<T>(
    action: "read" | "write",
    path: string,
    method: "GET" | "POST" | "PUT",
    parse: (value: unknown) => T,
    query?: object,
    body?: unknown,
  ): Promise<T> {
    requireAccess(action);
    const result = await request<T>(
      requestUrl(path, queryValues(query)),
      {
        method,
        signal: options.signal,
        ...(body === undefined ? {} : { body: JSON.stringify(body) }),
      },
      (text) => parse(parseAiJson(text)),
    );
    requireAccess(action);
    return result;
  }

  return {
    workspaces: () =>
      send("read", "/api/dev-agent/editor/workspaces", "GET", parseDevEditorWorkspaceList),
    inspectPath: (rootPath) =>
      send("read", "/api/dev-agent/editor/inspect", "GET", parseDevEditorInspectResult, {
        rootPath,
      }),
    tree: (query) =>
      send("read", "/api/dev-agent/editor/tree", "GET", parseDevEditorTreeResult, query),
    readFile: (rootPath, relativePath) =>
      send("read", "/api/dev-agent/editor/file", "GET", parseDevEditorFile, {
        rootPath,
        relativePath,
      }),
    writeFile: (input) =>
      send("write", "/api/dev-agent/editor/file", "PUT", parseDevEditorWriteFileResult, undefined, {
        ...input,
      }),
    fileDiff: (rootPath, relativePath) =>
      send("read", "/api/dev-agent/editor/file-diff", "GET", parseDevEditorFileDiff, {
        rootPath,
        relativePath,
      }),
    createEntry: (input) =>
      send(
        "write",
        "/api/dev-agent/editor/entries",
        "POST",
        parseDevEditorEntryMutationResult,
        undefined,
        input,
      ),
    renameEntry: (input) =>
      send(
        "write",
        "/api/dev-agent/editor/entries/rename",
        "POST",
        parseDevEditorEntryMutationResult,
        undefined,
        input,
      ),
    deleteEntry: (input) =>
      send(
        "write",
        "/api/dev-agent/editor/entries/delete",
        "POST",
        parseDevEditorDeleteEntryResult,
        undefined,
        input,
      ),
    uploadFile: (input) =>
      send(
        "write",
        "/api/dev-agent/editor/entries/upload",
        "POST",
        parseDevEditorUploadFileResult,
        undefined,
        input,
      ),
    copyFromHost: (input) =>
      send(
        "write",
        "/api/dev-agent/editor/entries/copy-from-host",
        "POST",
        parseDevEditorCopyFromHostResult,
        undefined,
        input,
      ),
    search: (input) =>
      send(
        "read",
        "/api/dev-agent/editor/search",
        "POST",
        parseDevEditorSearchResult,
        undefined,
        input,
      ),
    replace: (input) =>
      send(
        "write",
        "/api/dev-agent/editor/replace",
        "POST",
        parseDevEditorReplaceResult,
        undefined,
        input,
      ),
    inspectSolution: (rootPath) =>
      send("read", "/api/dev-agent/editor/solution/inspect", "GET", parseDevSolutionInspectResult, {
        rootPath,
      }),
    buildSolution: (input) =>
      send(
        "write",
        "/api/dev-agent/editor/solution/build",
        "POST",
        parseDevSolutionBuildResult,
        undefined,
        input,
      ),
    testSolution: (input) =>
      send(
        "write",
        "/api/dev-agent/editor/solution/test",
        "POST",
        parseDevSolutionTestResult,
        undefined,
        input,
      ),
    manageSolutionPackage: (input) =>
      send(
        "write",
        "/api/dev-agent/editor/solution/packages",
        "POST",
        parseDevSolutionMutationResult,
        undefined,
        input,
      ),
    manageSolutionReference: (input) =>
      send(
        "write",
        "/api/dev-agent/editor/solution/references",
        "POST",
        parseDevSolutionMutationResult,
        undefined,
        input,
      ),
    listLspServers: (rootPath) =>
      send("read", "/api/dev-agent/editor/lsp/servers", "GET", parseDevLspServerList, { rootPath }),
    createLspTicket: (input) =>
      send(
        "read",
        "/api/dev-agent/editor/lsp/ticket",
        "POST",
        parseDevIdeWebSocketTicket,
        undefined,
        input,
      ),
    listDapAdapters: (rootPath) =>
      send("read", "/api/dev-agent/editor/dap/adapters", "GET", parseDevDapAdapterList, {
        rootPath,
      }),
    createDapTicket: (input) =>
      send(
        "write",
        "/api/dev-agent/editor/dap/ticket",
        "POST",
        parseDevIdeWebSocketTicket,
        undefined,
        input,
      ),
  };
}
