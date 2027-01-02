import { createDesktopClient, type DesktopOpenParams } from "@mistyberry/desktop-sdk";
import type {
  CodeRunApi,
  CodeRunSession,
  CodeRunTarget,
} from "./editor/components/ServicesDebugDock.vue";

import type { GitBlameResponseDto } from "./editor/helpers/codeVision";
import type { GitHeadContentResponse } from "./editor/helpers/editorEnhancements";
import { createDefaultIdeAiInvoker, type IdeAiInvokeFn } from "./editor/helpers/ideActionsAndAi";

type BaseClient = ReturnType<typeof createDesktopClient>;

const APP_ID_ALIASES: Record<string, string> = {
  "dev-workbench": "mistyberry-agent",
};

function normalizeCodeOpenParams(params?: DesktopOpenParams | null): DesktopOpenParams | undefined {
  if (!params || typeof params !== "object") {
    return undefined;
  }
  const raw = params as Record<string, unknown>;
  if (raw.intent === "open-workspace" && typeof raw.rootPath === "string" && raw.rootPath.trim()) {
    return params;
  }
  if (typeof raw.filePath === "string" && raw.filePath.startsWith("/")) {
    const filePath = raw.filePath.trim();
    if (raw.isDirectory === true) {
      return {
        ...raw,
        intent: "open-workspace",
        rootPath: filePath,
        filePath: "",
      } as DesktopOpenParams;
    }
    const existingRoot =
      typeof raw.rootPath === "string" && raw.rootPath.trim().startsWith("/")
        ? raw.rootPath.trim()
        : "";
    const slashIdx = filePath.lastIndexOf("/");
    const parentDir = slashIdx > 0 ? filePath.slice(0, slashIdx) : "/";
    const rootPath = existingRoot || parentDir;
    if (rootPath !== "/") {
      return {
        ...raw,
        intent: "open-workspace",
        rootPath,
        filePath,
      } as DesktopOpenParams;
    }
  }
  const fallbackRoot =
    (typeof raw.rootPath === "string" && raw.rootPath.trim()) ||
    (typeof raw.cwd === "string" && raw.cwd.trim()) ||
    (typeof raw.localPath === "string" && raw.localPath.trim()) ||
    "";
  if (fallbackRoot.startsWith("/") && fallbackRoot !== "/") {
    return {
      ...raw,
      intent: "open-workspace",
      rootPath: fallbackRoot,
    } as DesktopOpenParams;
  }
  return params;
}

async function callBackend<T>(
  base: BaseClient,
  method: "GET" | "POST" | "PUT" | "DELETE",
  path: string,
  body?: unknown,
  query?: Record<string, string | number | boolean | null | undefined>,
): Promise<T> {
  const res = await base.appBackend.request({ method, path, body, query });
  const text = res.bodyText.trim();
  const parsed = text ? (JSON.parse(text) as Record<string, unknown>) : undefined;
  if (res.status < 200 || res.status >= 300) {
    throw Object.assign(
      new Error(
        typeof parsed?.message === "string" ? parsed.message : `HTTP ${res.status} on ${path}`,
      ),
      {
        code: typeof parsed?.code === "string" ? parsed.code : `http_${res.status}`,
        status: res.status,
      },
    );
  }
  return parsed as T;
}

export interface CodeStudioExtendedClient extends BaseClient {
  codeRun: CodeRunApi;
  gitBlame(
    workspaceId: string | undefined,
    path: string,
    rootPath?: string,
  ): Promise<GitBlameResponseDto>;
  gitHeadContent(
    workspaceId: string | undefined,
    path: string,
    rootPath?: string,
  ): Promise<GitHeadContentResponse>;
  invokeIdeAi: IdeAiInvokeFn;
  deleteSharedWorkspace(
    workspaceIdOrRootPath: string,
  ): Promise<{ deleted: boolean; workspaceId: string; rootPath: string }>;
}

export function createCodeStudioHostClient(): CodeStudioExtendedClient {
  const base = createDesktopClient();

  const createIdeTicket = async (
    protocol: "lsp" | "dap",
    path: string,
    id: string,
    query: Record<string, string>,
  ) => {
    const ticket = await base.appBackend.createStreamTicket({ path, query });
    return {
      ticket: ticket.ticket,
      wsPath: ticket.wsUrl,
      wsUrl: ticket.wsUrl,
      protocol,
      id,
      displayName: id,
      expiresAt: new Date(ticket.expiresAtMs).toISOString(),
    };
  };

  const devEditorAdapter = {
    workspaces: () => callBackend(base, "GET", "/workspaces"),
    deleteWorkspace: (workspaceIdOrRootPath: string) =>
      callBackend(base, "DELETE", "/workspaces", undefined, {
        workspaceId: workspaceIdOrRootPath,
      }),
    inspectPath: (rootPath: string) => callBackend(base, "POST", "/inspect", { rootPath }),
    tree: (query: { rootPath: string; relativePath?: string; includeIgnored?: boolean }) =>
      callBackend(base, "GET", "/tree", undefined, query),
    readFile: (rootPath: string, relativePath: string) =>
      callBackend(base, "GET", "/file", undefined, { rootPath, relativePath }),
    writeFile: (input: unknown) => callBackend(base, "PUT", "/file", input),
    fileDiff: (rootPath: string, relativePath: string) =>
      callBackend(base, "GET", "/diff", undefined, { rootPath, relativePath }),
    createEntry: (input: unknown) => callBackend(base, "POST", "/entries/create", input),
    renameEntry: (input: unknown) => callBackend(base, "POST", "/entries/rename", input),
    deleteEntry: (input: unknown) => callBackend(base, "POST", "/entries/delete", input),
    search: (input: unknown) => callBackend(base, "POST", "/search", input),
    replace: (input: unknown) => callBackend(base, "POST", "/replace", input),
    uploadFile: (input: unknown) => callBackend(base, "POST", "/upload", input),
    copyFromHost: (input: unknown) => callBackend(base, "POST", "/copy-from-host", input),
    inspectSolution: (rootPath: string) =>
      callBackend(base, "GET", "/solution/inspect", undefined, { rootPath }),
    buildSolution: (input: unknown) => callBackend(base, "POST", "/solution/build", input),
    testSolution: (input: unknown) => callBackend(base, "POST", "/solution/test", input),
    manageSolutionPackage: (input: unknown) =>
      callBackend(base, "POST", "/solution/package", input),
    manageSolutionReference: (input: unknown) =>
      callBackend(base, "POST", "/solution/reference", input),
    listLspServers: (rootPath: string) =>
      callBackend(base, "GET", "/lsp/servers", undefined, { rootPath }),
    createLspTicket: (input: { rootPath: string; languageId?: string; serverId?: string }) =>
      createIdeTicket("lsp", "/lsp/ws", input.languageId ?? input.serverId ?? "", {
        rootPath: input.rootPath,
        languageId: input.languageId ?? input.serverId ?? "",
      }),
    listDapAdapters: (rootPath: string) =>
      callBackend(base, "GET", "/dap/adapters", undefined, { rootPath }),
    createDapTicket: (input: { rootPath: string; adapterId: string }) =>
      createIdeTicket("dap", "/dap/ws", input.adapterId, {
        rootPath: input.rootPath,
        adapterId: input.adapterId,
      }),
    prepareDotNetDebug: (input: {
      rootPath: string;
      projectRelativePath: string;
      configuration?: string;
    }) => callBackend(base, "POST", "/dap/prepare-dotnet", input),
  };

  const devWorkbenchAdapter = {
    engines: (options?: { refresh?: boolean }) =>
      callBackend(
        base,
        "GET",
        "/engines",
        undefined,
        options?.refresh !== undefined ? { refresh: options.refresh } : undefined,
      ),
    discoverEngine: (workspaceId: string, engine: string, options?: { refresh?: boolean }) =>
      callBackend(base, "GET", "/engines", undefined, {
        workspaceId,
        engine,
        ...(options?.refresh !== undefined ? { refresh: options.refresh } : {}),
      }),
    projects: async () => {
      const res = await callBackend<unknown>(base, "GET", "/projects");
      const list = Array.isArray(res)
        ? res
        : res && typeof res === "object" && Array.isArray((res as { items?: unknown[] }).items)
          ? (res as { items: unknown[] }).items
          : [];
      return list.map((entry) => {
        const item = entry as Record<string, unknown>;
        const id = String(item.projectId ?? item.id ?? "");
        const name = String(item.projectName ?? item.name ?? "");
        return {
          ...item,
          id,
          name,
          rootPath: String(item.rootPath ?? ""),
          defaultEngine: (item.defaultEngine as string) ?? "codex",
          defaultModel: (item.defaultModel as string | null) ?? null,
          defaultEffort: (item.defaultEffort as string) ?? "medium",
          defaultMode: (item.defaultMode as string) ?? "agent",
          apiKeySecretReference: (item.apiKeySecretReference as string | null) ?? null,
          ownerAccountId: (item.ownerAccountId as string | null) ?? null,
          version: typeof item.version === "number" ? item.version : 1,
          createdAt: typeof item.createdAt === "string" ? item.createdAt : "",
          updatedAt: typeof item.updatedAt === "string" ? item.updatedAt : "",
        };
      });
    },
    gitStatus: (workspaceId: string) =>
      callBackend(base, "GET", "/git/status", undefined, { workspaceId }),
    gitDiff: (workspaceId: string, query?: { path?: string; staged?: boolean }) =>
      callBackend(base, "GET", "/git/diff", undefined, {
        workspaceId,
        path: query?.path ?? "",
        staged: query?.staged ? "true" : "false",
      }),
    gitStage: (workspaceId: string, input: unknown) =>
      callBackend(base, "POST", "/git/stage", { workspaceId, input }),
    gitDiscard: (workspaceId: string, input: unknown) =>
      callBackend(base, "POST", "/git/discard", { workspaceId, input }),
    gitCommit: (workspaceId: string, input: unknown) =>
      callBackend(base, "POST", "/git/commit", { workspaceId, input }),
    draftGitCommitMessage: (workspaceId: string, input: unknown) =>
      callBackend(base, "POST", "/git/commit-draft", { workspaceId, input }),
    gitBranches: (workspaceId: string) =>
      callBackend(base, "GET", "/git/branches", undefined, { workspaceId }),
    gitCheckout: (workspaceId: string, input: unknown) =>
      callBackend(base, "POST", "/git/checkout", { workspaceId, input }),
    gitDeleteBranch: (workspaceId: string, input: unknown) =>
      callBackend(base, "POST", "/git/branch/delete", { workspaceId, input }),
    gitRenameBranch: (workspaceId: string, input: unknown) =>
      callBackend(base, "POST", "/git/branch/rename", { workspaceId, input }),
    gitMergeBranch: (workspaceId: string, input: unknown) =>
      callBackend(base, "POST", "/git/branch/merge", { workspaceId, input }),
    gitRebaseBranch: (workspaceId: string, input: unknown) =>
      callBackend(base, "POST", "/git/branch/rebase", { workspaceId, input }),
    gitCherryPick: (workspaceId: string, input: unknown) =>
      callBackend(base, "POST", "/git/cherry-pick", { workspaceId, input }),
    gitLog: (workspaceId: string, limit?: number) =>
      callBackend(base, "POST", "/git/log", {
        workspaceId,
        limit: typeof limit === "number" ? limit : 300,
      }),
    gitCommitDetail: (workspaceId: string, sha: string) =>
      callBackend(base, "GET", "/git/commit-detail", undefined, { workspaceId, sha }),
    gitCompare: (workspaceId: string, baseRef: string, targetRef: string, limit?: number) =>
      callBackend(base, "GET", "/git/compare", undefined, {
        workspaceId,
        baseRef,
        targetRef,
        limit: typeof limit === "number" ? limit : 120,
      }),
    gitRemotes: (workspaceId: string) =>
      callBackend(base, "GET", "/git/remotes", undefined, { workspaceId }),
    gitSaveRemote: (workspaceId: string, input: unknown) =>
      callBackend(base, "POST", "/git/remotes", { workspaceId, input }),
    gitRemoveRemote: (workspaceId: string, name: string) =>
      callBackend(base, "DELETE", "/git/remotes", undefined, { workspaceId, name }),
    gitFetch: (workspaceId: string, input?: { remote?: string | null; prune?: boolean }) =>
      callBackend(base, "POST", "/git/fetch", {
        workspaceId,
        input: input ?? {},
      }),
    gitPull: (workspaceId: string, input?: unknown) =>
      callBackend(base, "POST", "/git/pull", { workspaceId, input: input ?? {} }),
    gitPush: (workspaceId: string, input?: unknown) =>
      callBackend(base, "POST", "/git/push", { workspaceId, input: input ?? {} }),
    gitStashes: (workspaceId: string) =>
      callBackend(base, "GET", "/git/stashes", undefined, { workspaceId }),
    gitStashPush: (workspaceId: string, input?: unknown) =>
      callBackend(
        base,
        "POST",
        "/git/stash/push",
        typeof input === "string"
          ? { workspaceId, input: { message: input } }
          : { workspaceId, input: input ?? {} },
      ),
    gitStashApply: (workspaceId: string, input: unknown) =>
      callBackend(
        base,
        "POST",
        "/git/stash/apply",
        typeof input === "string"
          ? { workspaceId, input: { stashRef: input } }
          : { workspaceId, input: input ?? {} },
      ),
    gitStashDrop: (workspaceId: string, input: unknown) =>
      callBackend(
        base,
        "POST",
        "/git/stash/drop",
        typeof input === "string"
          ? { workspaceId, input: { stashRef: input } }
          : { workspaceId, input: input ?? {} },
      ),
    testGitConnection: (workspaceId: string, input?: unknown) =>
      callBackend(
        base,
        "POST",
        "/git/test-connection",
        typeof input === "string"
          ? { workspaceId, input: { remote: input } }
          : { workspaceId, input: input ?? {} },
      ),
    listSshKeys: () => callBackend(base, "GET", "/ssh/keys"),
    generateSshKey: (input: unknown) => callBackend(base, "POST", "/ssh/keys", input),
    workspaceTerminal: (
      projectId: string,
      workspaceId: string,
      root: string,
      cols: number,
      rows: number,
    ) =>
      base.appBackend.createStreamTicket({
        path: "/terminal/ws",
        query: { projectId, workspaceId, root, cols, rows },
      }),
    containerTerminal: (
      _projectId: string,
      workspaceId: string,
      root: string,
      _rev: number,
      cols: number,
      rows: number,
    ) =>
      base.appBackend.createStreamTicket({
        path: "/terminal/ws",
        query: { workspaceId, root, cols, rows },
      }),
  };

  const codeRun: CodeRunApi = {
    listTargets: (rootPath: string) =>
      callBackend<{ rootPath: string; items: CodeRunTarget[] }>(
        base,
        "GET",
        "/run/targets",
        undefined,
        { rootPath },
      ),
    listSessions: () => callBackend<{ items: CodeRunSession[] }>(base, "GET", "/run/sessions"),
    stopSession: (sessionId: string) =>
      callBackend<{ stopped: boolean }>(base, "POST", "/run/stop", { sessionId }),
    openRunStream: async (input) => {
      const ticket = await base.appBackend.createStreamTicket({
        path: "/run/ws",
        query: {
          rootPath: input.rootPath,
          targetId: input.targetId,
          ...(input.extraArgs ? { extraArgs: input.extraArgs } : {}),
        },
      });
      return { wsUrl: ticket.wsUrl };
    },
  };

  return {
    ...base,
    codeRun,
    gitBlame: (workspaceId, path, rootPath) =>
      callBackend<GitBlameResponseDto>(base, "GET", "/git/blame", undefined, {
        ...(workspaceId ? { workspaceId } : {}),
        ...(rootPath ? { rootPath } : {}),
        path,
      }),
    gitHeadContent: (workspaceId, path, rootPath) =>
      callBackend<GitHeadContentResponse>(base, "GET", "/git/head-content", undefined, {
        ...(workspaceId ? { workspaceId } : {}),
        ...(rootPath ? { rootPath } : {}),
        path,
      }),
    invokeIdeAi: createDefaultIdeAiInvoker(base),
    deleteSharedWorkspace: (workspaceIdOrRootPath: string) =>
      callBackend(base, "DELETE", "/workspaces", undefined, {
        workspaceId: workspaceIdOrRootPath,
      }),
    async ready() {
      const ctx = await base.ready();
      return {
        ...ctx,
        params: normalizeCodeOpenParams(ctx.params),
      };
    },
    onWindowOpened(listener) {
      const stopOpened = base.onWindowOpened((params) => {
        listener(normalizeCodeOpenParams(params) ?? params);
      });
      const stopIntent = base.intents.onReceive((envelope) => {
        const payload =
          envelope.payload && typeof envelope.payload === "object"
            ? (envelope.payload as DesktopOpenParams)
            : undefined;
        const normalized = normalizeCodeOpenParams({
          intent: envelope.intent,
          ...(payload ?? {}),
        } as DesktopOpenParams);
        if (normalized) {
          listener(normalized);
        }
      });
      return () => {
        stopOpened();
        stopIntent();
      };
    },
    window: {
      ...base.window,
      open(appId: string, params?: DesktopOpenParams) {
        return base.window.open(APP_ID_ALIASES[appId] ?? appId, params);
      },
    },
    permissions: {
      ...base.permissions,
      can: () => Promise.resolve(true),
      canView: () => true,
      canEdit: () => true,
    },
    devEditor: devEditorAdapter as unknown as BaseClient["devEditor"],
    devWorkbench: devWorkbenchAdapter as unknown as BaseClient["devWorkbench"],
  };
}
