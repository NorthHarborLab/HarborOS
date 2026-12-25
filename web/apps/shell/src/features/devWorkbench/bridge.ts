import { isDevExtensionBindingName, isEntityId } from "@desktop/contracts";
import type {
  DesktopDevBrowserPlan,
  DesktopDevLiveCommand,
  DesktopDevSessionStreamEvent,
  DesktopDevWorkbench,
} from "@desktop/contracts";
import { canOpenApp, createSnowflakeId, type AppManifest } from "@desktop/core";
import { createSseDecoder, parseAiJson } from "../aiAdmin/json";
import { request, requestStream } from "../auth/api";
import { requestUrl, type RequestQueryValue } from "../auth/requestUrl";
import { parsePortPreviewTicket } from "../hostPorts/json";
import { parseTerminalTicket } from "../hostTerminal/json";
import { createIsolatedAgentBridge } from "./isolatedAgent";
import { createContainerBridge } from "./containers";
import { canUseModulePermission } from "../desktop/moduleAccess";
import {
  parseBrowserApproval,
  parseBrowserRun,
  parseBrowserLive,
  parseSessionBrowserLive,
  parseEditPreview,
  parseTaskPreview,
  parseDevDeleteResult,
  parseDevEnginesResult,
  parseDevMaintenanceSettings,
  parseMcpTools,
  parseWorkflowList,
  parseWorkflow,
  workflowName,
  parseExtensionChange,
  parseExtensions,
  parseDevEngineCatalog,
  parseDevGitBranchList,
  parseDevGitBranchOperationResult,
  parseDevGitCommitDetail,
  parseDevGitCompareResult,
  parseDevGitCommitMessageResult,
  parseDevGitCommitResult,
  parseDevGitConnectionTestResult,
  parseDevGitDiff,
  parseDevGitLogResult,
  parseDevGitRemoteList,
  parseDevGitStashList,
  parseDevCheckpoints,
  parseDevCheckpointPreview,
  parseDevGitStatus,
  parseDevGitSyncResult,
  parseDevProject,
  parseDevProjects,
  parseDevSession,
  parseSourcePage,
  parseWorkspaceFile,
  parseSourcePreview,
  parseAttachment,
  parseAttachments,
  parseAttachmentPart,
  parseAttachmentIndex,
  parseAttachmentPreview,
  parseReview,
  parseReviewPage,
  parseReviewThread,
  parseShare,
  parseShareExcerpt,
  parseSharePage,
  parseQuotePreview,
  parseDevSessionMatches,
  parseDevMerge,
  parseDevTeam,
  parseDevGoal,
  parseDevTaskPage,
  parseDevTurnQueue,
  parseForgePage,
  parseForgeResult,
  parseProjectKnowledge,
  parseDevHistoryPage,
  parseDevHistoryPreview,
  parseDevSessionDetail,
  parseDevSessionEvent,
  parseDevSessionEventsResult,
  parseDevSessions,
  parseDevSshKeyItem,
  parseDevSshKeyList,
  parseDevWorkspace,
  parseDevWorkspaces,
} from "./json";

export function canUseDevWorkbench(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  permission: string,
): boolean {
  return Boolean(
    installed &&
    running.devWorkbench === true &&
    installed.devWorkbench === true &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    canUseModulePermission(running, installed, permissions, "dev.project/read") &&
    canUseModulePermission(running, installed, permissions, permission),
  );
}

// 权限策略限定到本次 iframe 的入口来源, 不跟随跨来源导航。
export function devWorkbenchMediaPolicy(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
): string | undefined {
  if (running.id !== "dev-workbench") return undefined;
  const granted =
    installed?.id === running.id &&
    installed.entryUrl === running.entryUrl &&
    ["dev.session/media", "dev.session/read", "dev.session/execute"].every(
      (permission) =>
        permissions.includes(permission) &&
        [running, installed].every(
          (app) =>
            app.permissions.includes(permission) || app.optionalPermissions?.includes(permission),
        ) &&
        canUseDevWorkbench(running, installed, permissions, permission),
    );
  return granted
    ? "microphone 'src'; on-device-speech-recognition 'src'"
    : "microphone 'none'; on-device-speech-recognition 'none'";
}
function queryValues(input?: object): Record<string, RequestQueryValue> | undefined {
  if (!input) return undefined;
  const entries = Object.entries(input).filter(
    ([, value]) => value !== undefined && value !== null && value !== "",
  );
  return entries.length ? Object.fromEntries(entries) : undefined;
}

export function createDevWorkbenchBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
  origin?: () => string;
  emitStream?(event: DesktopDevSessionStreamEvent): void;
}): DesktopDevWorkbench {
  const streams = new Map<string, AbortController>();

  options.signal.addEventListener(
    "abort",
    () => {
      for (const controller of streams.values()) controller.abort();
      streams.clear();
    },
    { once: true },
  );

  function requireAnyAccess(...allowedPermissions: string[]): void {
    if (
      options.signal.aborted ||
      !options.active() ||
      !allowedPermissions.some((permission) => options.can(permission))
    ) {
      throw Object.assign(new Error("没有 AI 研发工作台操作权限，或模块权限已撤销"), {
        code: "FORBIDDEN",
        status: 403,
      });
    }
  }

  async function send<T>(
    allowedPermissions: string[],
    path: string,
    method: "GET" | "POST" | "PUT" | "DELETE",
    parse: (value: unknown) => T,
    query?: object,
    body?: unknown,
  ): Promise<T> {
    requireAnyAccess(...allowedPermissions);
    const result = await request<T>(
      requestUrl(path, queryValues(query)),
      {
        method,
        signal: options.signal,
        ...(body === undefined ? {} : { body: JSON.stringify(body) }),
      },
      (text) => parse(parseAiJson(text)),
    );
    requireAnyAccess(...allowedPermissions);
    return result;
  }

  async function share<T>(
    path: string,
    permissions: string[],
    parse: (value: unknown) => T,
    body?: object,
  ) {
    for (const permission of permissions) requireAnyAccess(permission);
    const result = await send(
      permissions,
      "/api/dev-agent/shares" + path,
      "POST",
      parse,
      undefined,
      body,
    );
    for (const permission of permissions) requireAnyAccess(permission);
    return result;
  }
  const shareAction = (direction: "sent" | "received") =>
    direction === "sent" ? "dev.share/manage" : "dev.share/read";
  async function withWorkflow<T>(invoke: () => Promise<T>): Promise<T> {
    const required = [
      "dev.session/workflow",
      "dev.session/read",
      "dev.session/execute",
      "dev.editor/read",
    ];
    for (const p of required) requireAnyAccess(p);
    const result = await invoke();
    for (const p of required) requireAnyAccess(p);
    return result;
  }
  function requireMcp() {
    for (const permission of [
      "dev.session/mcp",
      "dev.session/approve",
      "dev.session/read",
      "dev.session/execute",
    ])
      requireAnyAccess(permission);
  }
  async function withContext<T>(
    required: boolean,
    quotes: boolean,
    invoke: () => Promise<T>,
    tools = false,
    edits = false,
    browser = false,
    knowledge = false,
    mcp = false,
  ): Promise<T> {
    if (mcp) requireMcp();
    if (knowledge) requireKnowledge();
    if (browser) requireBrowser();
    if (edits) requireAnyAccess("dev.editor/write");
    if (tools) for (const permission of toolPermissions) requireAnyAccess(permission);
    if (required) requireAnyAccess("dev.editor/read");
    if (quotes || knowledge) requireAnyAccess("dev.session/read");
    const result = await invoke();
    if (mcp) requireMcp();
    if (knowledge) requireKnowledge();
    if (browser) requireBrowser();
    if (edits) requireAnyAccess("dev.editor/write");
    if (tools) for (const permission of toolPermissions) requireAnyAccess(permission);
    if (required) requireAnyAccess("dev.editor/read");
    if (quotes || knowledge) requireAnyAccess("dev.session/read");
    return result;
  }
  const projectTarget = (id: string) => `/api/dev-agent/projects/${encodeURIComponent(id)}`;
  const workspaceTarget = (id: string) => `/api/dev-agent/workspaces/${encodeURIComponent(id)}`;
  const extensionPermissions = [
    "dev.session/extensions",
    "dev.session/execute",
    "dev.session/read",
  ];
  const lifecyclePermissions = ["dev.session/extensions-manage", "dev.session/extensions-install"];
  function attachment<T>(
    workspaceId: string,
    path: string,
    parse: (value: unknown) => T,
    body?: unknown,
  ) {
    return withContext(false, true, () =>
      send(
        executeSession,
        `${workspaceTarget(workspaceId)}/attachments/${path}`,
        "POST",
        parse,
        undefined,
        body,
      ),
    );
  }
  const sessionTarget = (id: string) => `/api/dev-agent/sessions/${encodeURIComponent(id)}`;

  const readProject = ["dev.project/read"];
  const manageProject = ["dev.project/manage"];
  const writeGit = ["dev.project/manage", "dev.session/execute"];
  const readSession = ["dev.session/read", "dev.project/read"];
  const executeSession = ["dev.session/execute"];
  const customPermissions = ["dev.session/read", "dev.session/execute", "dev.session/custom"];
  const toolPermissions = [...customPermissions, "dev.session/approve", "dev.editor/read"];
  async function withCustom<T>(requested: boolean, invoke: () => Promise<T>): Promise<T> {
    if (requested) for (const permission of customPermissions) requireAnyAccess(permission);
    const result = await invoke();
    if (requested) for (const permission of customPermissions) requireAnyAccess(permission);
    return result;
  }
  async function checkpoint<T>(
    workspaceId: string,
    operation: "list" | "create" | "preview" | "restore" | "delete",
    parse: (value: unknown) => T,
    body?: object,
  ) {
    const required = ["dev.project/read", "dev.editor/read"];
    if (operation !== "list" && operation !== "preview") required.push("dev.session/execute");
    if (operation === "restore") required.push("dev.editor/write");
    for (const p of required) requireAnyAccess(p);
    const root = workspaceTarget(workspaceId) + "/git/checkpoints";
    const result = await send(
      readProject,
      operation === "list" ? root : root + "/" + operation,
      operation === "list" ? "GET" : "POST",
      parse,
      undefined,
      body,
    );
    for (const p of required) requireAnyAccess(p);
    return result;
  }
  const approveSession = ["dev.session/approve"];
  async function withGoal<T>(run: () => Promise<T>) {
    const required = ["dev.session/goal", "dev.session/execute", "dev.session/read"];
    for (const p of required) requireAnyAccess(p);
    const value = await run();
    for (const p of required) requireAnyAccess(p);
    return value;
  }

  function requireForge(write = false) {
    requireAnyAccess("dev.project/read");
    requireAnyAccess("dev.project/forge");
    if (write) requireAnyAccess("dev.project/forge-write");
  }
  function requireCustomApproval() {
    for (const access of [
      "dev.project/read",
      "dev.session/read",
      "dev.session/execute",
      "dev.session/approve",
      "dev.session/custom",
      "dev.editor/read",
    ])
      requireAnyAccess(access);
  }
  function requireKnowledge() {
    for (const permission of ["dev.project/read", "dev.project/knowledge"])
      requireAnyAccess(permission);
  }
  function requireWorkspaceBrowser() {
    for (const permission of ["dev.project/read", "dev.project/browser", "host.ports/preview"])
      requireAnyAccess(permission);
  }
  async function prepareBrowser(plan: DesktopDevBrowserPlan, check: () => void) {
    check();
    const ticket = await send(
      ["host.ports/preview"],
      `/api/host/ports/${plan.port}/preview-ticket`,
      "POST",
      parsePortPreviewTicket,
      undefined,
      { path: plan.path },
    );
    check();
    if (ticket.port !== plan.port || ticket.targetPath !== plan.path || !ticket.ticket)
      throw new Error("签票范围有变化，请核对预览路径");
    return {
      port: plan.port,
      path: plan.path,
      steps: plan.steps,
      postPaths: plan.postPaths,
      screenshot: plan.screenshot,
      ticket: ticket.ticket,
    };
  }
  async function liveBody(command: DesktopDevLiveCommand, check: () => void) {
    check();
    if (command.kind === "start")
      return { kind: "start", sequence: 0, browser: await prepareBrowser(command.plan, check) };
    if (command.kind === "finish")
      return { kind: command.kind, sequence: command.sequence, controlId: command.controlId };
    return command;
  }
  function requireBrowser() {
    for (const permission of [
      "dev.session/read",
      "dev.session/execute",
      "dev.session/approve",
      "dev.session/browser",
      "host.ports/preview",
    ])
      requireAnyAccess(permission);
  }

  return {
    maintenanceSettings: () =>
      send(
        ["dev.project/read"],
        "/api/dev-agent/maintenance-settings",
        "GET",
        parseDevMaintenanceSettings,
      ),
    updateMaintenanceSettings: (input) =>
      send(
        ["dev.project/manage"],
        "/api/dev-agent/maintenance-settings",
        "PUT",
        parseDevMaintenanceSettings,
        undefined,
        input,
      ),
    mcpTools: async (workspaceId) => {
      requireMcp();
      const items = await send(
        executeSession,
        workspaceTarget(workspaceId) + "/mcp-tools",
        "GET",
        (value) => parseMcpTools(value, workspaceId),
      );
      requireMcp();
      return items;
    },
    approveDocument: async (sessionId, approvalId, document) => {
      requireCustomApproval();
      const result = await send(
        approveSession,
        sessionTarget(sessionId) + "/approvals/" + encodeURIComponent(approvalId),
        "POST",
        parseDevSession,
        undefined,
        { approved: true, document },
      );
      requireCustomApproval();
      if (
        result.id !== sessionId ||
        result.workspaceId !== document.workspaceId ||
        result.engine !== "custom" ||
        result.model !== document.model
      )
        throw new Error("文档审批接收方已变化，请刷新会话");
      return result;
    },
    approveKnowledge: async (sessionId, approvalId, knowledge) => {
      function check() {
        requireKnowledge();
        requireCustomApproval();
      }
      check();
      const result = await send(
        approveSession,
        sessionTarget(sessionId) + "/approvals/" + encodeURIComponent(approvalId),
        "POST",
        parseDevSession,
        undefined,
        { approved: true, knowledge },
      );
      check();
      if (result.id !== sessionId || result.engine !== "custom" || result.model !== knowledge.model)
        throw new Error("知识审批接收方已变化，请刷新会话");
      return result;
    },
    approveMcp: async (sessionId, approvalId) => {
      requireMcp();
      const result = await send(
        approveSession,
        sessionTarget(sessionId) + "/approvals/" + encodeURIComponent(approvalId),
        "POST",
        parseDevSession,
        undefined,
        { approved: true, mcp: true },
      );
      requireMcp();
      return result;
    },
    listWorkflows: (sessionId) =>
      withWorkflow(() =>
        send(executeSession, sessionTarget(sessionId) + "/workflows", "POST", (v) =>
          parseWorkflowList(v, sessionId),
        ),
      ),
    previewWorkflow: (sessionId, name) =>
      withWorkflow(() =>
        send(
          executeSession,
          sessionTarget(sessionId) + "/workflows/preview",
          "POST",
          (v) => {
            const result = parseWorkflow(v, sessionId, name);
            if (result.engine === "custom") requireAnyAccess("dev.session/custom");
            return result;
          },
          undefined,
          { name: workflowName(name) },
        ),
      ),
    runWorkflowStep: (sessionId, input) =>
      withWorkflow(() => {
        const { revision, step, clientRequestId, expectedSequence } = input;
        if (
          !Number.isInteger(step) ||
          step < 1 ||
          step > 12 ||
          !Number.isSafeInteger(expectedSequence) ||
          expectedSequence < 0 ||
          typeof revision !== "string" ||
          !/^[A-F0-9]{64}$/u.test(revision) ||
          typeof clientRequestId !== "string" ||
          !/^[a-f0-9]{32}$/u.test(clientRequestId)
        )
          throw new Error("工作流步骤无效");
        return send(
          executeSession,
          sessionTarget(sessionId) + "/turns",
          "POST",
          (v) => {
            const result = parseDevSession(v);
            if (result.id !== sessionId) throw new Error("工作流会话不匹配");
            if (result.engine === "custom") requireAnyAccess("dev.session/custom");
            return result;
          },
          undefined,
          {
            clientRequestId,
            expectedSequence,
            workflow: { name: workflowName(input.name), revision, step },
          },
        );
      }),
    changeExtension: async (workspaceId, engine, kind, name, enabled, reviewId) => {
      if (
        (engine !== "agy" && engine !== "codex") ||
        (kind !== "mcp" && kind !== "plugin" && !(kind === "hook" && engine === "codex")) ||
        !isDevExtensionBindingName(engine, kind, name) ||
        typeof enabled !== "boolean" ||
        (reviewId !== null && (typeof reviewId !== "string" || !/^[a-f0-9]{32}$/u.test(reviewId)))
      )
        throw new Error("扩展变更无效");
      const required = [...extensionPermissions, "dev.session/extensions-manage"];
      if (kind === "hook") required.push("dev.session/hooks");
      for (const permission of required) requireAnyAccess(permission);
      const result = await send(
        executeSession,
        workspaceTarget(workspaceId) + "/engines/" + engine + "/extensions/" + kind + "/change",
        "POST",
        (value) =>
          parseExtensionChange(value, workspaceId, engine, kind, name, enabled, reviewId === null),
        undefined,
        { name, enabled, reviewId },
      );
      for (const permission of required) requireAnyAccess(permission);
      return result;
    },
    extensionLifecycle: async (workspaceId, engine, kind, name, operation, reviewId) => {
      if (
        !isEntityId(workspaceId) ||
        (engine !== "agy" && engine !== "codex") ||
        (kind !== "mcp" && kind !== "plugin") ||
        !isDevExtensionBindingName(engine, kind, name) ||
        (operation !== "install" && operation !== "remove") ||
        (reviewId !== null && (typeof reviewId !== "string" || !/^[a-f0-9]{32}$/u.test(reviewId)))
      )
        throw new Error("扩展安装或移除请求无效");
      const required = [...extensionPermissions, ...lifecyclePermissions];
      for (const permission of required) requireAnyAccess(permission);
      const result = await send(
        executeSession,
        workspaceTarget(workspaceId) + "/engines/" + engine + "/extensions/" + kind + "/lifecycle",
        "POST",
        (value) =>
          parseExtensionChange(
            value,
            workspaceId,
            engine,
            kind,
            name,
            operation,
            reviewId === null,
          ),
        undefined,
        { name, operation, reviewId },
      );
      for (const permission of required) requireAnyAccess(permission);
      return result;
    },
    extensions: async (workspaceId, engine, kind) => {
      if (
        !isEntityId(workspaceId) ||
        (engine !== "agy" && engine !== "codex") ||
        (kind !== "mcp" && kind !== "plugin" && kind !== "hook")
      )
        throw new Error("扩展目录类型无效");
      const includeLifecycle =
        kind !== "hook" && lifecyclePermissions.every((permission) => options.can(permission));
      const required = [...extensionPermissions];
      if (includeLifecycle) required.push(...lifecyclePermissions);
      if (kind === "hook")
        required.push(engine === "agy" ? "dev.session/agy-hooks" : "dev.session/hooks");
      for (const permission of required) requireAnyAccess(permission);
      const catalog = await send(
        executeSession,
        workspaceTarget(workspaceId) + "/engines/" + engine + "/extensions/" + kind,
        "POST",
        (value) => parseExtensions(value, workspaceId, engine, kind, includeLifecycle),
        includeLifecycle ? { includeLifecycle: true } : undefined,
      );
      for (const permission of required) requireAnyAccess(permission);
      return catalog;
    },
    discoverEngine: (workspaceId, engine, query) =>
      withCustom(engine === "custom", () =>
        send(
          executeSession,
          `${workspaceTarget(workspaceId)}/engines/${encodeURIComponent(engine)}/discover`,
          "POST",
          (value) => {
            const catalog = parseDevEngineCatalog(value);
            if (catalog.engine !== engine) throw new Error("引擎目录不匹配");
            return catalog;
          },
          query?.refresh ? { refresh: true } : undefined,
        ),
      ),
    engines: (query) => {
      const includeCustom = customPermissions.every((permission) => options.can(permission));
      const params: { includeCustom?: boolean; refresh?: boolean } = {};
      if (includeCustom) params.includeCustom = true;
      if (query?.refresh) params.refresh = true;
      return withCustom(includeCustom, () =>
        send(
          readProject,
          "/api/dev-agent/engines",
          "GET",
          parseDevEnginesResult,
          Object.keys(params).length ? params : undefined,
        ),
      );
    },
    projects: () => send(readProject, "/api/dev-agent/projects", "GET", parseDevProjects),
    createProject: (input) =>
      send(manageProject, "/api/dev-agent/projects", "POST", parseDevProject, undefined, input),
    updateProject: (id, input) =>
      send(manageProject, projectTarget(id), "PUT", parseDevProject, undefined, input),
    deleteProject: (id) => send(manageProject, projectTarget(id), "DELETE", parseDevDeleteResult),
    ...createIsolatedAgentBridge({
      signal: options.signal,
      active: options.active,
      can: options.can,
      post: (path, body) =>
        send(["dev.project/isolated"], path, "POST", (value) => value, undefined, body),
    }),
    ...createContainerBridge({
      check: requireAnyAccess,
      origin: options.origin,
      post: (permission, path, parse, body) =>
        send([permission], path, "POST", parse, undefined, body),
    }),
    async workspaceTerminal(projectId, workspaceId, expectedRoot, cols, rows) {
      function check() {
        requireAnyAccess("dev.project/read");
        requireAnyAccess("host.terminal/read");
        requireAnyAccess("host.terminal/connect");
      }
      check();
      const spaces = await send(
        readProject,
        `${projectTarget(projectId)}/workspaces`,
        "GET",
        parseDevWorkspaces,
      );
      check();
      const space = spaces.find((item) => item.id === workspaceId && item.projectId === projectId);
      if (
        !space ||
        space.existsOnDisk === false ||
        space.worktreePath !== expectedRoot ||
        !space.worktreePath.startsWith("/")
      )
        throw Object.assign(new Error("工作区已移除或路径已变化，请刷新项目"), {
          status: 409,
          code: "CONFLICT",
        });
      const ticket = await send(
        ["host.terminal/connect"],
        "/api/host/terminal/tickets",
        "POST",
        (raw) => parseTerminalTicket(raw, options.origin?.()),
        undefined,
        {
          targetKind: "local",
          cwd: space.worktreePath,
          cols,
          rows,
        },
      );
      check();
      if (
        ticket.targetKind !== "local" ||
        !/^\/api\/host\/terminal\/ws\/[A-Za-z0-9_-]+$/u.test(ticket.wsPath)
      )
        throw new Error("本地终端票据无效");
      return { wsUrl: ticket.wsUrl };
    },
    workspaces: (projectId) =>
      send(readProject, `${projectTarget(projectId)}/workspaces`, "GET", parseDevWorkspaces),
    createWorkspace: (projectId, input) =>
      send(
        manageProject,
        `${projectTarget(projectId)}/workspaces`,
        "POST",
        parseDevWorkspace,
        undefined,
        input,
      ),
    deleteWorkspace: (workspaceId) =>
      send(manageProject, workspaceTarget(workspaceId), "DELETE", parseDevDeleteResult),
    gitStatus: (workspaceId) =>
      send(readProject, `${workspaceTarget(workspaceId)}/git/status`, "GET", parseDevGitStatus),
    gitDiff: (workspaceId, query) =>
      send(readProject, `${workspaceTarget(workspaceId)}/git/diff`, "GET", parseDevGitDiff, query),
    gitStage: (workspaceId, input) =>
      send(
        writeGit,
        `${workspaceTarget(workspaceId)}/git/stage`,
        "POST",
        parseDevGitStatus,
        undefined,
        input,
      ),
    gitDiscard: (workspaceId, input) =>
      send(
        writeGit,
        `${workspaceTarget(workspaceId)}/git/discard`,
        "POST",
        parseDevGitStatus,
        undefined,
        input,
      ),
    gitCommit: (workspaceId, input) =>
      send(
        writeGit,
        `${workspaceTarget(workspaceId)}/git/commit`,
        "POST",
        parseDevGitCommitResult,
        undefined,
        input,
      ),
    draftGitCommitMessage: async (workspaceId, input) => {
      const check = () => {
        requireAnyAccess("dev.project/read");
        requireAnyAccess("dev.session/read");
        requireAnyAccess("dev.session/execute");
        if (input.engine === "custom") requireAnyAccess("dev.session/custom");
      };
      check();
      const result = await send(
        executeSession,
        `${workspaceTarget(workspaceId)}/git/commit-message`,
        "POST",
        parseDevGitCommitMessageResult,
        undefined,
        input,
      );
      check();
      if (result.workspaceId !== workspaceId || result.engine !== input.engine) {
        throw new Error("Git 提交说明目标工作区或引擎不匹配");
      }
      return result;
    },
    listSshKeys: () => send(readProject, "/api/dev-agent/ssh-keys", "GET", parseDevSshKeyList),
    generateSshKey: (input) =>
      send(manageProject, "/api/dev-agent/ssh-keys", "POST", parseDevSshKeyItem, undefined, input),
    gitLog: (workspaceId, limit) =>
      send(
        readProject,
        `${workspaceTarget(workspaceId)}/git/log`,
        "GET",
        parseDevGitLogResult,
        limit === undefined ? undefined : { limit },
      ),
    gitCommitDetail: (workspaceId, commitHash) =>
      send(
        readProject,
        `${workspaceTarget(workspaceId)}/git/commits/${encodeURIComponent(commitHash)}`,
        "GET",
        parseDevGitCommitDetail,
      ),
    gitCompare: (workspaceId, baseRef, targetRef, limit) =>
      send(
        readProject,
        `${workspaceTarget(workspaceId)}/git/compare`,
        "GET",
        parseDevGitCompareResult,
        limit === undefined ? { baseRef, targetRef } : { baseRef, targetRef, limit },
      ),
    gitBranches: (workspaceId) =>
      send(
        readProject,
        `${workspaceTarget(workspaceId)}/git/branches`,
        "GET",
        parseDevGitBranchList,
      ),
    gitCheckout: (workspaceId, input) =>
      send(
        writeGit,
        `${workspaceTarget(workspaceId)}/git/checkout`,
        "POST",
        parseDevGitStatus,
        undefined,
        input,
      ),
    gitDeleteBranch: (workspaceId, input) =>
      send(
        writeGit,
        `${workspaceTarget(workspaceId)}/git/branches/delete`,
        "POST",
        parseDevGitBranchOperationResult,
        undefined,
        input,
      ),
    gitRenameBranch: (workspaceId, input) =>
      send(
        writeGit,
        `${workspaceTarget(workspaceId)}/git/branches/rename`,
        "POST",
        parseDevGitBranchOperationResult,
        undefined,
        input,
      ),
    gitMergeBranch: (workspaceId, input) =>
      send(
        writeGit,
        `${workspaceTarget(workspaceId)}/git/merge`,
        "POST",
        parseDevGitBranchOperationResult,
        undefined,
        input,
      ),
    gitRebaseBranch: (workspaceId, input) =>
      send(
        writeGit,
        `${workspaceTarget(workspaceId)}/git/rebase`,
        "POST",
        parseDevGitBranchOperationResult,
        undefined,
        input,
      ),
    gitCherryPick: (workspaceId, input) =>
      send(
        writeGit,
        `${workspaceTarget(workspaceId)}/git/cherry-pick`,
        "POST",
        parseDevGitBranchOperationResult,
        undefined,
        input,
      ),
    gitRemotes: (projectId) =>
      send(readProject, `${projectTarget(projectId)}/git/remotes`, "GET", parseDevGitRemoteList),
    gitSaveRemote: (projectId, input) =>
      send(
        manageProject,
        `${projectTarget(projectId)}/git/remotes`,
        "POST",
        parseDevGitRemoteList,
        undefined,
        input,
      ),
    gitRemoveRemote: (projectId, remoteName) =>
      send(
        manageProject,
        `${projectTarget(projectId)}/git/remotes/${encodeURIComponent(remoteName)}`,
        "DELETE",
        parseDevGitRemoteList,
      ),
    testGitConnection: (projectId, input) =>
      send(
        readProject,
        `${projectTarget(projectId)}/git/test-connection`,
        "POST",
        parseDevGitConnectionTestResult,
        undefined,
        input ?? {},
      ),
    gitFetch: (workspaceId, input) =>
      send(
        writeGit,
        `${workspaceTarget(workspaceId)}/git/fetch`,
        "POST",
        parseDevGitSyncResult,
        undefined,
        input ?? {},
      ),
    gitPull: (workspaceId, input) =>
      send(
        writeGit,
        `${workspaceTarget(workspaceId)}/git/pull`,
        "POST",
        parseDevGitSyncResult,
        undefined,
        input ?? {},
      ),
    gitPush: (workspaceId, input) =>
      send(
        writeGit,
        `${workspaceTarget(workspaceId)}/git/push`,
        "POST",
        parseDevGitSyncResult,
        undefined,
        input ?? {},
      ),
    gitCheckpoints: (id) => checkpoint(id, "list", parseDevCheckpoints),
    createCheckpoint: (id, label, paths) =>
      checkpoint(id, "create", parseDevCheckpoints, { label, paths }),
    previewCheckpoint: (workspaceId, id) =>
      checkpoint(
        workspaceId,
        "preview",
        (v) => {
          const response = parseDevCheckpointPreview(v);
          if (response.id !== id) throw new Error("检查点文件不匹配");
          return response;
        },
        { id },
      ),
    restoreCheckpoint: (workspaceId, id, revision, scope) =>
      checkpoint(workspaceId, "restore", parseDevCheckpoints, { id, revision, scope }),
    deleteCheckpoint: (id, groupId) => checkpoint(id, "delete", parseDevCheckpoints, { groupId }),
    gitStashes: (workspaceId) =>
      send(readProject, `${workspaceTarget(workspaceId)}/git/stashes`, "GET", parseDevGitStashList),
    gitStashPush: (workspaceId, input) =>
      send(
        writeGit,
        `${workspaceTarget(workspaceId)}/git/stashes`,
        "POST",
        parseDevGitStashList,
        undefined,
        input ?? {},
      ),
    gitStashApply: (workspaceId, input) =>
      send(
        writeGit,
        `${workspaceTarget(workspaceId)}/git/stashes/apply`,
        "POST",
        parseDevGitStashList,
        undefined,
        input,
      ),
    gitStashDrop: (workspaceId, input) =>
      send(
        writeGit,
        `${workspaceTarget(workspaceId)}/git/stashes/drop`,
        "POST",
        parseDevGitStashList,
        undefined,
        input,
      ),
    sessions: (workspaceId) =>
      send(readSession, `${workspaceTarget(workspaceId)}/sessions`, "GET", parseDevSessions),
    createSession: (workspaceId, input) => {
      const initialPrompt = input?.initialPrompt ?? input?.prompt;
      const body = input
        ? {
            ...(input.title === undefined ? {} : { title: input.title }),
            ...(input.engine === undefined ? {} : { engine: input.engine }),
            ...(input.model === undefined ? {} : { model: input.model }),
            ...(input.effort === undefined ? {} : { effort: input.effort }),
            ...(input.native === undefined ? {} : { native: input.native }),
            ...(input.clientRequestId === undefined
              ? {}
              : { clientRequestId: input.clientRequestId }),
            ...(input.attachments === undefined ? {} : { attachments: input.attachments }),
            ...(input.knowledge ? { knowledge: input.knowledge } : {}),
            ...(input.quotes === undefined ? {} : { quotes: input.quotes }),
            ...(input.references === undefined ? {} : { references: input.references }),
            ...(input.mcpTool ? { mcpTool: input.mcpTool } : {}),
            ...(input.browserPreview ? { browserPreview: true } : {}),
            ...(input.workspaceTools ? { workspaceTools: true } : {}),
            ...(input.serviceTier === undefined ? {} : { serviceTier: input.serviceTier }),
            ...(input.mode === undefined ? {} : { mode: input.mode }),
            ...(initialPrompt === undefined ? {} : { initialPrompt }),
          }
        : {};
      return withCustom(input?.engine === "custom", () =>
        withContext(
          !!input?.references,
          !!input?.quotes || !!input?.attachments,
          () =>
            send(
              executeSession,
              `${workspaceTarget(workspaceId)}/sessions`,
              "POST",
              parseDevSession,
              undefined,
              body,
            ),
          input?.workspaceTools,
          input?.workspaceTools && input?.mode === "accept-edits",
          input?.browserPreview,
          !!input?.knowledge,
          !!input?.mcpTool,
        ),
      );
    },
    listAttachments: (workspaceId) => attachment(workspaceId, "mine", parseAttachments),
    beginAttachment: (workspaceId, input) =>
      attachment(workspaceId, "begin", parseAttachment, input),
    uploadAttachmentPart: (workspaceId, id, index, content) =>
      attachment(workspaceId, `${encodeURIComponent(id)}/parts/${index}`, parseAttachment, {
        content,
      }),
    completeAttachment: (workspaceId, id) =>
      attachment(workspaceId, encodeURIComponent(id) + "/complete", parseAttachment),
    downloadAttachmentPart: (workspaceId, id, index) =>
      attachment(workspaceId, `${encodeURIComponent(id)}/download/${index}`, parseAttachmentPart),
    cancelAttachment: (workspaceId, id) =>
      attachment(workspaceId, encodeURIComponent(id) + "/cancel", () => undefined),
    inspectAttachment: (workspaceId, attachmentId) =>
      attachment(workspaceId, encodeURIComponent(attachmentId) + "/inspect", parseAttachmentIndex),
    previewAttachment: (workspaceId, target) =>
      attachment(workspaceId, "preview", parseAttachmentPreview, target),
    createReview: (input) =>
      share(
        "/reviews",
        ["dev.share/manage", "dev.share/review", "dev.session/read", "dev.session/execute"],
        (value) => {
          const result = parseReview(value);
          if (
            result.first !== input.first ||
            result.last !== input.last ||
            result.recipientAccountId !== (input.recipientAccountId ?? null)
          )
            throw new Error("审阅范围或接收人变化");
          return result;
        },
        input,
      ),
    listReviews: (direction, query) =>
      share(
        "/reviews/" + direction,
        ["dev.share/review", shareAction(direction), ...(query.source ? ["dev.session/read"] : [])],
        (value) => {
          const result = parseReviewPage(value);
          if (
            result.items.some(
              (item) =>
                (query.beforeReviewId && BigInt(item.reviewId) >= BigInt(query.beforeReviewId)) ||
                (direction === "received" && (item.revoked || !item.recipientAccountId)),
            )
          )
            throw new Error("审阅列表不匹配");
          return result;
        },
        query,
      ),
    reviewThread: (direction, reviewId, input) =>
      share(
        "/reviews/" + encodeURIComponent(reviewId) + "/" + direction,
        [
          "dev.share/review",
          shareAction(direction),
          ...(direction === "sent" && input.action !== "revoke" ? ["dev.session/read"] : []),
        ],
        (value) => {
          const result = parseReviewThread(value);
          if (
            result.reviewId !== reviewId ||
            (direction === "received" && (result.revoked || !result.recipientAccountId)) ||
            (input.action === "revoke") !== (result.excerpt === null)
          )
            throw new Error("审阅记录不匹配");
          return result;
        },
        input,
      ),
    createShare: (input) =>
      share(
        "",
        ["dev.share/manage", "dev.session/read", "dev.session/execute"],
        (value) => {
          const result = parseShare(value);
          if (result.recipientAccountId !== input.recipientAccountId)
            throw new Error("分享接收人不一致");
          return result;
        },
        input,
      ),
    listShares: (direction, beforeShareId) =>
      share(
        direction === "sent" ? "/sent" : "/received",
        [shareAction(direction)],
        (value) => {
          const result = parseSharePage(value);
          if (
            beforeShareId &&
            result.items.some((item) => BigInt(item.shareId) >= BigInt(beforeShareId))
          )
            throw new Error("分享游标不匹配");
          return result;
        },
        { beforeShareId },
      ),
    viewShare: (direction, shareId) =>
      share(
        "/" + encodeURIComponent(shareId) + (direction === "sent" ? "/preview" : "/open"),
        direction === "sent"
          ? [shareAction(direction), "dev.session/read"]
          : [shareAction(direction)],
        (value) => {
          const result = parseShareExcerpt(value);
          if (result.shareId !== shareId) throw new Error("分享编号不一致");
          return result;
        },
      ),
    revokeShare: (shareId) =>
      share("/" + encodeURIComponent(shareId) + "/revoke", ["dev.share/manage"], (value) => {
        const result = parseShare(value);
        if (result.shareId !== shareId) throw new Error("分享编号不一致");
        return result;
      }),
    previewQuote: (workspaceId, target) =>
      withContext(false, true, () =>
        send(
          executeSession,
          `${workspaceTarget(workspaceId)}/quotes/preview`,
          "POST",
          parseQuotePreview,
          undefined,
          target,
        ),
      ),
    sourceCandidates: (workspaceId, query, changedOnly) =>
      withContext(true, false, () =>
        send(
          executeSession,
          `${workspaceTarget(workspaceId)}/sources/search`,
          "POST",
          parseSourcePage,
          undefined,
          { query, changedOnly },
        ),
      ),
    inspectWorkspaceFile: (workspaceId, path, openRevision) =>
      withContext(true, true, () =>
        send(
          executeSession,
          `${workspaceTarget(workspaceId)}/sources/file`,
          "POST",
          parseWorkspaceFile,
          undefined,
          { path, openRevision },
        ),
      ),
    downloadWorkspacePart: (workspaceId, path, index, sha256) =>
      withContext(true, true, () =>
        send(
          executeSession,
          `${workspaceTarget(workspaceId)}/sources/part`,
          "POST",
          parseAttachmentPart,
          undefined,
          { path, index, sha256 },
        ),
      ),
    previewSource: (workspaceId, target) =>
      withContext(true, false, () =>
        send(
          executeSession,
          `${workspaceTarget(workspaceId)}/sources/preview`,
          "POST",
          parseSourcePreview,
          undefined,
          target,
        ),
      ),
    organizeSession: async (sessionId, change) => {
      requireAnyAccess("dev.session/read");
      const result = await send(
        executeSession,
        `${sessionTarget(sessionId)}/organize`,
        "POST",
        parseDevSession,
        undefined,
        { revision: change.revision, [change.field]: change.value },
      );
      requireAnyAccess("dev.session/read");
      return result;
    },
    searchMessages: (workspaceId, query, beforeSessionId) =>
      send(
        ["dev.session/read"],
        `${workspaceTarget(workspaceId)}/sessions/search`,
        "POST",
        parseDevSessionMatches,
        undefined,
        { query, beforeSessionId },
      ),
    nativeHistory: (workspaceId, engine, cursor) =>
      send(
        executeSession,
        `${workspaceTarget(workspaceId)}/engines/${encodeURIComponent(engine)}/history/list`,
        "POST",
        parseDevHistoryPage,
        undefined,
        cursor ? { cursor } : {},
      ),
    previewHistory: (workspaceId, engine, input) =>
      send(
        executeSession,
        `${workspaceTarget(workspaceId)}/engines/${encodeURIComponent(engine)}/history/preview`,
        "POST",
        parseDevHistoryPreview,
        undefined,
        input,
      ),
    connectHistory: (workspaceId, engine, input) =>
      send(
        executeSession,
        `${workspaceTarget(workspaceId)}/engines/${encodeURIComponent(engine)}/history/connect`,
        "POST",
        parseDevSession,
        undefined,
        input,
      ),
    compactSession: (sessionId, clientRequestId, expectedSequence) =>
      send(
        executeSession,
        `${sessionTarget(sessionId)}/turns`,
        "POST",
        parseDevSession,
        undefined,
        { compact: true, native: true, clientRequestId, expectedSequence },
      ),
    sessionDetail: (sessionId) =>
      send(readSession, sessionTarget(sessionId), "GET", parseDevSessionDetail),
    handoffSession: async (sessionId, input) => {
      function check() {
        requireAnyAccess("dev.session/read");
        requireAnyAccess("dev.session/execute");
        if (input.sourceEngine === "custom" || input.engine === "custom")
          requireAnyAccess("dev.session/custom");
      }
      check();
      const result = await send(
        executeSession,
        sessionTarget(sessionId) + "/handoff",
        "POST",
        parseDevSession,
        undefined,
        input,
      );
      check();
      if (result.id !== sessionId || result.engine !== input.engine || result.model !== input.model)
        throw new Error("交接接收方已变化，请刷新会话");
      return result;
    },
    sendTurn: (sessionId, input) =>
      withContext(
        !!input.references,
        !!input.quotes || !!input.attachments,
        () =>
          send(
            executeSession,
            `${sessionTarget(sessionId)}/turns`,
            "POST",
            (value) => {
              const session = parseDevSession(value);
              if (input.browserPreview && session.engine === "custom")
                requireAnyAccess("dev.session/custom");
              return session;
            },
            undefined,
            input,
          ),
        input.workspaceTools,
        input.workspaceTools && input.mode === "accept-edits",
        input.browserPreview,
        !!input.knowledge,
        !!input.mcpTool,
      ),
    async mergeTeam(projectId, command) {
      const required = [
        "dev.project/read",
        "dev.project/manage",
        "dev.session/read",
        "dev.session/execute",
        "dev.session/goal",
      ];
      if (command.custom) required.push("dev.session/custom");
      for (const item of required) requireAnyAccess(item);
      const result = await send(
        manageProject,
        projectTarget(projectId) + "/team/merge",
        "POST",
        (value) => parseDevMerge(value, projectId, command),
        undefined,
        command,
      );
      for (const item of required) requireAnyAccess(item);
      return result;
    },
    async projectTeam(projectId, command) {
      const required = [
        "dev.project/read",
        "dev.session/read",
        "dev.session/execute",
        "dev.session/goal",
      ];
      if (command.custom) required.push("dev.session/custom");
      for (const item of required) requireAnyAccess(item);
      const team = await send(
        executeSession,
        `${projectTarget(projectId)}/team`,
        "POST",
        (value) => parseDevTeam(value, projectId, command),
        undefined,
        command,
      );
      for (const item of required) requireAnyAccess(item);
      return team;
    },
    async taskCenter(query) {
      const required = ["dev.project/read", "dev.session/read", "dev.session/execute"];
      if (query.goals) required.push("dev.session/goal");
      if (query.custom) required.push("dev.session/custom");
      for (const item of required) requireAnyAccess(item);
      const page = await send(
        executeSession,
        "/api/dev-agent/tasks/search",
        "POST",
        (value) => parseDevTaskPage(value, query),
        undefined,
        query,
      );
      for (const item of required) requireAnyAccess(item);
      return page;
    },
    sessionGoal: (sessionId, command) =>
      withGoal(() =>
        send(
          ["dev.session/goal"],
          `${sessionTarget(sessionId)}/goal`,
          "POST",
          (value) => parseDevGoal(value, sessionId),
          undefined,
          command,
        ),
      ),
    advanceGoal: (
      sessionId,
      clientRequestId,
      goalRevision,
      expectedSequence,
      automatic,
      teamRevision,
    ) =>
      withGoal(() =>
        send(
          executeSession,
          `${sessionTarget(sessionId)}/turns`,
          "POST",
          (value) => {
            const session = parseDevSession(value);
            if (session.id !== sessionId) throw new Error("目标会话已变化");
            if (session.engine === "custom") requireAnyAccess("dev.session/custom");
            return session;
          },
          undefined,
          {
            clientRequestId,
            goalRevision,
            expectedSequence,
            goalAutomatic: automatic,
            ...(teamRevision === undefined ? {} : { teamRevision }),
          },
        ),
      ),
    turnQueue: (sessionId, command) =>
      withContext(
        command.action === "enqueue" && !!command.turn.references,
        command.action === "enqueue" && (!!command.turn.quotes || !!command.turn.attachments),
        () =>
          send(
            executeSession,
            `${sessionTarget(sessionId)}/queue`,
            "POST",
            parseDevTurnQueue,
            undefined,
            command,
          ),
        command.action === "enqueue" && command.turn.workspaceTools,
        command.action === "enqueue" &&
          command.turn.workspaceTools &&
          command.action === "enqueue" &&
          command.turn.mode === "accept-edits",
        false,
        command.action === "enqueue" && !!command.turn.knowledge,
      ),
    dispatchQueuedTurn: (sessionId, clientRequestId, queueRevision, expectedSequence) =>
      send(
        executeSession,
        `${sessionTarget(sessionId)}/turns`,
        "POST",
        parseDevSession,
        undefined,
        { clientRequestId, queueRevision, expectedSequence },
      ),
    answerInput: (sessionId, inputId, answers) =>
      send(
        executeSession,
        `${sessionTarget(sessionId)}/inputs/${encodeURIComponent(inputId)}`,
        "POST",
        parseDevSession,
        undefined,
        { answers },
      ),
    steerTurn: (sessionId, turnId, clientRequestId, prompt) =>
      send(
        executeSession,
        `${sessionTarget(sessionId)}/turns/${encodeURIComponent(turnId)}/steer`,
        "POST",
        parseDevSession,
        undefined,
        { clientRequestId, prompt },
      ),
    interruptSession: (sessionId) =>
      send(
        executeSession,
        `${sessionTarget(sessionId)}/interrupt`,
        "POST",
        parseDevSession,
        undefined,
        {},
      ),
    previewTask: (sessionId, approvalId) =>
      withContext(
        true,
        true,
        () =>
          send(
            approveSession,
            `${sessionTarget(sessionId)}/approvals/${encodeURIComponent(approvalId)}/task-preview`,
            "POST",
            parseTaskPreview,
            undefined,
            {},
          ),
        true,
      ),
    previewEdit: (sessionId, approvalId) =>
      withContext(
        true,
        true,
        () =>
          send(
            approveSession,
            `${sessionTarget(sessionId)}/approvals/${encodeURIComponent(approvalId)}/preview`,
            "POST",
            parseEditPreview,
            undefined,
            {},
          ),
        true,
        true,
      ),
    forge: async (workspaceId, query) => {
      requireForge();
      const result = await send(
        ["dev.project/forge"],
        workspaceTarget(workspaceId) + "/forge",
        "POST",
        (value) => parseForgePage(value, workspaceId, query),
        undefined,
        query,
      );
      requireForge();
      return result;
    },
    writeForge: async (workspaceId, command) => {
      requireForge(true);
      const result = await send(
        ["dev.project/forge-write"],
        workspaceTarget(workspaceId) + "/forge/write",
        "POST",
        (value) => parseForgeResult(value, command),
        undefined,
        command,
      );
      requireForge(true);
      return result;
    },
    projectKnowledge: async (workspaceId, projectId, command) => {
      requireKnowledge();
      const result = await send(
        ["dev.project/knowledge"],
        `${workspaceTarget(workspaceId)}/knowledge`,
        "POST",
        (value) => parseProjectKnowledge(value, workspaceId, projectId),
        undefined,
        command,
      );
      requireKnowledge();
      return result;
    },
    liveSessionBrowser: async (sessionId, workspaceId, approvalId, command) => {
      const body = await liveBody(command, requireBrowser);
      const result = await send(
        ["dev.session/browser"],
        `${sessionTarget(sessionId)}/browser-live`,
        "POST",
        (value) => parseSessionBrowserLive(value, sessionId, workspaceId, approvalId, command),
        undefined,
        { clientRequestId: approvalId, ...body },
      );
      requireBrowser();
      if (result.engine === "custom") requireAnyAccess("dev.session/custom");
      return result.browser;
    },
    liveBrowser: async (workspaceId, clientRequestId, command) => {
      const body = await liveBody(command, requireWorkspaceBrowser);
      const result = await send(
        ["dev.project/browser"],
        `${workspaceTarget(workspaceId)}/browser-live`,
        "POST",
        (value) => parseBrowserLive(value, workspaceId, clientRequestId, command),
        undefined,
        { clientRequestId, ...body },
      );
      requireWorkspaceBrowser();
      return result;
    },
    runBrowser: async (workspaceId, clientRequestId, plan) => {
      const browser = await prepareBrowser(plan, requireWorkspaceBrowser);
      const report = await send(
        ["dev.project/browser"],
        `${workspaceTarget(workspaceId)}/browser-preview`,
        "POST",
        (value) => parseBrowserRun(value, workspaceId, clientRequestId, plan),
        undefined,
        { clientRequestId, browser },
      );
      requireWorkspaceBrowser();
      return report;
    },
    approveBrowser: async (sessionId, approvalId, plan) => {
      const browser = await prepareBrowser(plan, requireBrowser);
      const result = await send(
        approveSession,
        `${sessionTarget(sessionId)}/approvals/${encodeURIComponent(approvalId)}`,
        "POST",
        (value) => parseBrowserApproval(value, sessionId, plan),
        undefined,
        {
          approved: true,
          browser,
        },
      );
      requireBrowser();
      if (result.session.engine === "custom") requireAnyAccess("dev.session/custom");
      return result;
    },
    approveAction: (sessionId, approvalId, approved, reason, editRevision, task) =>
      withContext(
        false,
        false,
        () =>
          send(
            approveSession,
            `${sessionTarget(sessionId)}/approvals/${encodeURIComponent(approvalId)}`,
            "POST",
            parseDevSession,
            undefined,
            { approved, reason, editRevision, task },
          ),
        editRevision !== undefined || task !== undefined,
        editRevision !== undefined,
      ),
    sessionEvents: (sessionId, afterSeq) =>
      send(
        readSession,
        `${sessionTarget(sessionId)}/events`,
        "GET",
        parseDevSessionEventsResult,
        afterSeq === undefined ? undefined : { afterSeq },
      ),
    async streamSession(sessionId, afterSeq, requestedStreamId) {
      requireAnyAccess(...readSession);
      const streamId = requestedStreamId ?? createSnowflakeId();
      streams.get(streamId)?.abort();
      const controller = new AbortController();
      streams.set(streamId, controller);
      const url = requestUrl(
        `${sessionTarget(sessionId)}/stream`,
        afterSeq === undefined ? undefined : { afterSeq },
      );

      void requestStream(url, { method: "GET", signal: controller.signal }, async (stream) => {
        const reader = stream.getReader();
        const decoder = createSseDecoder((_eventType, data) => {
          if (controller.signal.aborted || !options.active()) return;
          if (!data || data === "[DONE]") return;
          const parsed = parseDevSessionEvent(parseAiJson(data));
          options.emitStream?.({
            streamId,
            sessionId,
            type: "event",
            event: parsed,
          });
        });
        try {
          for (;;) {
            const { done, value } = await reader.read();
            if (done) break;
            decoder.push(value);
          }
          decoder.finish();
          if (!controller.signal.aborted && options.active()) {
            options.emitStream?.({ streamId, sessionId, type: "done" });
          }
        } finally {
          reader.releaseLock();
        }
      })
        .catch((error: unknown) => {
          if (controller.signal.aborted || !options.active()) return;
          options.emitStream?.({
            streamId,
            sessionId,
            type: "error",
            error: error instanceof Error ? error.message : "会话事件流中断",
          });
        })
        .finally(() => {
          if (streams.get(streamId) === controller) {
            streams.delete(streamId);
          }
        });

      return { streamId };
    },
    async stopSessionStream(streamId) {
      const controller = streams.get(streamId);
      if (controller) {
        streams.delete(streamId);
        controller.abort();
      }
    },
  };
}
