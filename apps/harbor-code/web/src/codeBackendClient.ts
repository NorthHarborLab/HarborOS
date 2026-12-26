import { createDesktopClient, type DesktopOpenParams } from "@harbor/desktop-sdk";

type BaseClient = ReturnType<typeof createDesktopClient>;

const APP_ID_ALIASES: Record<string, string> = {
  "dev-workbench": "harbor-agent",
};

function normalizeCodeOpenParams(
  params?: DesktopOpenParams | null,
): DesktopOpenParams | undefined {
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

export function createCodeStudioHostClient(): BaseClient {
  const base = createDesktopClient();
  const devEditorAdapter = {
    workspaces: () => callBackend(base, "GET", "/workspaces"),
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
    createLspTicket: (input: { rootPath: string; serverId: string }) =>
      callBackend(base, "POST", "/lsp/ticket", input),
    listDapAdapters: (rootPath: string) =>
      callBackend(base, "GET", "/dap/adapters", undefined, { rootPath }),
    createDapTicket: (input: { rootPath: string; adapterId: string }) =>
      callBackend(base, "POST", "/dap/ticket", input),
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
    projects: () => callBackend(base, "GET", "/projects"),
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
    gitCompare: (workspaceId: string, baseRef: string, headRef: string) =>
      callBackend(base, "GET", "/git/compare", undefined, { workspaceId, baseRef, headRef }),
    gitRemotes: (workspaceId: string) =>
      callBackend(base, "GET", "/git/remotes", undefined, { workspaceId }),
    gitSaveRemote: (workspaceId: string, input: unknown) =>
      callBackend(base, "POST", "/git/remotes", { workspaceId, input }),
    gitRemoveRemote: (workspaceId: string, name: string) =>
      callBackend(base, "DELETE", "/git/remotes", undefined, { workspaceId, name }),
    gitFetch: (workspaceId: string, remote?: string) =>
      callBackend(base, "POST", "/git/fetch", { workspaceId, remote }),
    gitPull: (workspaceId: string, input?: unknown) =>
      callBackend(base, "POST", "/git/pull", { workspaceId, input }),
    gitPush: (workspaceId: string, input?: unknown) =>
      callBackend(base, "POST", "/git/push", { workspaceId, input }),
    gitStashes: (workspaceId: string) =>
      callBackend(base, "GET", "/git/stashes", undefined, { workspaceId }),
    gitStashPush: (workspaceId: string, message?: string) =>
      callBackend(base, "POST", "/git/stash/push", { workspaceId, message }),
    gitStashApply: (workspaceId: string, ref: string) =>
      callBackend(base, "POST", "/git/stash/apply", { workspaceId, ref }),
    gitStashDrop: (workspaceId: string, ref: string) =>
      callBackend(base, "POST", "/git/stash/drop", { workspaceId, ref }),
    testGitConnection: (workspaceId: string, remote: string) =>
      callBackend(base, "POST", "/git/test-connection", { workspaceId, remote }),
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

  return {
    ...base,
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
