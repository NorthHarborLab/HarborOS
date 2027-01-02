import { isDesktopCliEngine } from "@desktop/contracts";
import { isDevExtensionBindingName } from "@desktop/contracts";
import type {
  DesktopDevBrowserPlan,
  DesktopDevLiveCommand,
  DesktopDevMaintenanceSettings,
  DesktopDevMerge,
  DesktopDevMergeCommand,
  DesktopDevTeam,
  DesktopDevTeamCommand,
  DesktopDevGoal,
  DesktopDevTaskPage,
  DesktopDevTaskQuery,
  DesktopDevWorkflow,
  DesktopDevContainer,
  DesktopDevExtensionCatalog,
  DesktopDevForgePage,
  DesktopDevForgeRepository,
  DesktopDevForgeQuery,
  DesktopDevForgeWrite,
  DesktopDevForgeResult,
  DesktopDevKnowledgeSnapshot,
  DesktopDevKnowledgeSelection,
  DesktopDevLiveResult,
  DesktopDevBrowserReport,
  DesktopDevEffortLevel,
  DesktopDevEngineInfo,
  DesktopDevEngineCatalog,
  DesktopDevEngineKind,
  DesktopDevEnginesResult,
  DesktopDevGitAuthMode,
  DesktopDevGitBranchItem,
  DesktopDevGitBranchList,
  DesktopDevGitBranchOperationResult,
  DesktopDevGitCommitDetail,
  DesktopDevGitCompareFile,
  DesktopDevGitCompareResult,
  DesktopDevGitCommitItem,
  DesktopDevGitCommitMessageResult,
  DesktopDevGitCommitResult,
  DesktopDevGitConnectionTestResult,
  DesktopDevGitDiff,
  DesktopDevGitFileStatus,
  DesktopDevGitLogResult,
  DesktopDevGitRemoteItem,
  DesktopDevGitRemoteList,
  DesktopDevGitStashItem,
  DesktopDevCheckpoint,
  DesktopDevCheckpointPreview,
  DesktopDevCheckpointPart,
  DesktopDevGitStashList,
  DesktopDevGitStatus,
  DesktopDevGitSyncOperation,
  DesktopDevGitSyncResult,
  DesktopDevPendingApproval,
  DesktopDevProject,
  DesktopDevSession,
  DesktopDevAttachment,
  DesktopDevAttachmentPart,
  DesktopDevAttachmentIndex,
  DesktopDevWorkspaceFile,
  DesktopDevAttachmentPreview,
  DesktopDevAttachmentReference,
  DesktopDevReview,
  DesktopDevReviewThread,
  DesktopDevShare,
  DesktopDevShareExcerpt,
  DesktopDevSharePage,
  DesktopDevQuotePreview,
  DesktopDevQuoteReference,
  DesktopDevSourcePage,
  DesktopDevSourcePreview,
  DesktopDevSourceReference,
  DesktopDevSessionMatches,
  DesktopDevSessionEdit,
  DesktopDevHistoryEntry,
  DesktopDevHistoryPreview,
  DesktopDevHistoryPage,
  DesktopDevTurnQueue,
  DesktopDevSessionDetail,
  DesktopDevSessionEvent,
  DesktopDevSessionEventKind,
  DesktopDevSessionEventsResult,
  DesktopDevSessionMode,
  DesktopDevSessionStatus,
  DesktopDevSshKeyItem,
  DesktopDevSshKeyList,
  DesktopDevWorkspace,
} from "@desktop/contracts";

function asRecord(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) {
    throw new Error("研发工作台响应格式无效");
  }
  return value as Record<string, unknown>;
}

function asString(value: unknown): string {
  if (typeof value !== "string") throw new Error("研发工作台响应字符串字段无效");
  return value;
}

function asIdString(value: unknown): string {
  if (typeof value === "string" && value.length > 0) return value;
  if (typeof value === "number" && Number.isSafeInteger(value)) return String(value);
  throw new Error("研发工作台响应标识字段无效");
}

function asNullableIdString(value: unknown): string | null {
  if (value === null || value === undefined) return null;
  return asIdString(value);
}

function asNumber(value: unknown): number {
  if (typeof value === "number" && Number.isFinite(value)) return value;
  if (typeof value === "string" && /^-?\d+$/.test(value)) return Number(value);
  throw new Error("研发工作台响应数值字段无效");
}

function asBool(value: unknown): boolean {
  if (typeof value !== "boolean") throw new Error("研发工作台响应布尔字段无效");
  return value;
}

function asNullableString(value: unknown): string | null {
  if (value === null || value === undefined) return null;
  return asString(value);
}

function extractList(value: unknown, label: string): unknown[] {
  if (Array.isArray(value)) return value;
  const r = asRecord(value);
  if (Array.isArray(r.items)) return r.items;
  throw new Error(`${label}列表响应无效`);
}

function parseEngineKind(value: unknown): DesktopDevEngineKind {
  const raw = asString(value).toLowerCase();
  if (raw === "custom" || isDesktopCliEngine(raw)) return raw;
  throw new Error(`不支持的研发引擎类型: ${raw}`);
}

function parseEffortLevel(value: unknown): DesktopDevEffortLevel {
  const raw = asString(value).toLowerCase();
  if (
    raw === "low" ||
    raw === "medium" ||
    raw === "high" ||
    raw === "xhigh" ||
    raw === "max" ||
    raw === "ultra" ||
    raw === "persistent" ||
    raw === "off" ||
    raw === "none"
  )
    return raw;
  return "medium";
}

function parseSessionMode(value: unknown): DesktopDevSessionMode {
  const raw = asString(value).toLowerCase();
  if (
    raw === "sandbox" ||
    raw === "plan" ||
    raw === "accept-edits" ||
    raw === "auto" ||
    raw === "default"
  )
    return raw;
  if (raw === "acceptedits" || raw === "accept_edits") return "accept-edits";
  return "plan";
}

function parseGitAuthMode(value: unknown): DesktopDevGitAuthMode {
  if (typeof value !== "string") return "default";
  const raw = value.toLowerCase();
  if (
    raw === "default" ||
    raw === "local-ssh-key" ||
    raw === "secret-ssh-key" ||
    raw === "secret-https-token"
  ) {
    return raw;
  }
  return "default";
}

export function parseDevSessionStatus(value: unknown): DesktopDevSessionStatus {
  const raw = asString(value).toLowerCase();
  switch (raw) {
    case "idle":
      return "idle";
    case "running":
      return "running";
    case "waiting-approval":
    case "waitingapproval":
    case "waiting_approval":
      return "waiting-approval";
    case "completed":
    case "succeeded":
      return "completed";
    case "failed":
      return "failed";
    case "interrupted":
    case "cancelled":
      return "interrupted";
    default:
      throw new Error(`未知的研发会话状态: ${raw}`);
  }
}

function parseEventKind(value: unknown): DesktopDevSessionEventKind {
  const raw = asString(value).toLowerCase();
  if (
    raw === "user" ||
    raw === "thinking" ||
    raw === "assistant" ||
    raw === "tool" ||
    raw === "approval" ||
    raw === "segment" ||
    raw === "status" ||
    raw === "error"
  ) {
    return raw;
  }
  return "status";
}

function parseEngineInfo(value: unknown): DesktopDevEngineInfo {
  const r = asRecord(value);
  const engine = parseEngineKind(r.engine);
  return {
    engine,
    displayName:
      typeof r.displayName === "string" && r.displayName
        ? r.displayName
        : engine === "agy"
          ? "Antigravity CLI"
          : engine === "codex"
            ? "Codex CLI"
            : engine === "custom"
              ? "自定义 AI"
              : engine,
    available: asBool(r.available),
    executablePath: asNullableString(r.executablePath),
    version: asNullableString(r.version),
    supportedModes: Array.isArray(r.supportedModes)
      ? r.supportedModes.map(parseSessionMode)
      : ["plan", "accept-edits", "auto"],
    supportedEfforts: Array.isArray(r.supportedEfforts)
      ? r.supportedEfforts.map(parseEffortLevel)
      : ["low", "medium", "high", "xhigh"],
    models: Array.isArray(r.models) ? r.models.map(asString) : [],
  };
}

function catalogEffort(value: unknown): DesktopDevEffortLevel {
  const effort = parseEffortLevel(value);
  if (effort !== value) throw new Error("当前桌面不支持引擎返回的推理强度，请更新桌面");
  return effort;
}

function catalogMode(value: unknown): DesktopDevSessionMode {
  const mode = parseSessionMode(value);
  if (mode !== value) throw new Error("当前桌面不支持引擎返回的执行模式，请更新桌面");
  return mode;
}

export function parseDevEngineCatalog(value: unknown): DesktopDevEngineCatalog {
  const result = asRecord(value);
  const protocol = asString(result.protocol);
  const engine = parseEngineKind(result.engine);
  if (
    (protocol !== "acp" && protocol !== "app-server" && protocol !== "mistyberry-ai") ||
    protocol !== (engine === "codex" ? "app-server" : engine === "custom" ? "mistyberry-ai" : "acp")
  )
    throw new Error("引擎协议与标识不匹配");
  const models = extractList(result.models, "模型").map((item) => {
    const m = asRecord(item);
    return {
      id: asString(m.id),
      name: asString(m.name),
      isDefault: asBool(m.isDefault),
      efforts: extractList(m.efforts, "推理强度").map(catalogEffort),
      defaultEffort: m.defaultEffort == null ? null : catalogEffort(m.defaultEffort),
      inputs: extractList(m.inputs, "输入类型").map(asString),
      serviceTiers: extractList(m.serviceTiers, "加速档").map(asString),
      ...(engine === "custom" && m.workspaceTools != null
        ? { workspaceTools: asBool(m.workspaceTools) }
        : {}),
    };
  });
  if (!models.length && result.loginRequired !== true) throw new Error("引擎未提供模型");
  return {
    engine,
    protocol,
    ...(result.loginRequired === undefined ? {} : { loginRequired: asBool(result.loginRequired) }),
    models,
    modes: extractList(result.modes, "执行模式").map(catalogMode),
    accountType: asNullableString(result.accountType),
    commands: extractList(result.commands, "命令").map((item) => {
      const c = asRecord(item);
      return {
        name: asString(c.name),
        description: asString(c.description),
        scope: asString(c.scope),
      };
    }),
    quotas: extractList(result.quotas, "额度").map((item) => {
      const q = asRecord(item);
      const raw = q.remainingPercent;
      const remainingPercent =
        typeof raw === "string" && /^(?:0|[1-9][0-9]?|100)\.[0-9]+$/.test(raw)
          ? Number(raw)
          : asNumber(raw);
      if (remainingPercent < 0 || remainingPercent > 100) throw new Error("无效的剩余额度");
      return { name: asString(q.name), remainingPercent, resetsAt: asNullableString(q.resetsAt) };
    }),
    capturedAt: asString(result.capturedAt),
    warnings: extractList(result.warnings, "不可用能力").map(asString),
  };
}

export function parseDevEnginesResult(value: unknown): DesktopDevEnginesResult {
  const r = asRecord(value);
  if (!Array.isArray(r.engines)) throw new Error("研发引擎列表无效");
  const rawSecrets = Array.isArray(r.secretReferences)
    ? r.secretReferences
    : Array.isArray(r.apiKeySecretReferences)
      ? r.apiKeySecretReferences
      : [];
  return {
    hostAgentConnected: r.hostAgentConnected === undefined ? true : asBool(r.hostAgentConnected),
    engines: r.engines.map(parseEngineInfo),
    secretReferences: rawSecrets.map((item) =>
      typeof item === "string" ? item : asString(asRecord(item).reference),
    ),
  };
}

export function parseDevProject(value: unknown): DesktopDevProject {
  const r = asRecord(value);
  return {
    id: asIdString(r.id),
    name: asString(r.name),
    rootPath: asString(r.rootPath),
    defaultEngine: parseEngineKind(r.defaultEngine),
    defaultModel: asNullableString(r.defaultModel),
    defaultEffort: r.defaultEffort === undefined ? "medium" : parseEffortLevel(r.defaultEffort),
    defaultMode: r.defaultMode === undefined ? "plan" : parseSessionMode(r.defaultMode),
    apiKeySecretReference: asNullableString(r.apiKeySecretReference),
    gitAuthMode: parseGitAuthMode(r.gitAuthMode),
    gitSshKeyName: asNullableString(r.gitSshKeyName),
    gitSecretReference: asNullableString(r.gitSecretReference),
    ownerAccountId: asNullableIdString(r.ownerAccountId),
    ...(r.workspacesCount === undefined ? {} : { workspacesCount: asNumber(r.workspacesCount) }),
    version: r.version === undefined ? 1 : asNumber(r.version),
    createdAt: r.createdAt === undefined ? "" : asString(r.createdAt),
    updatedAt: r.updatedAt === undefined ? "" : asString(r.updatedAt),
  };
}

export function parseDevProjects(value: unknown): DesktopDevProject[] {
  return extractList(value, "研发项目").map(parseDevProject);
}

export function parseDevDeleteResult(value: unknown): { deleted: boolean; id?: string } {
  if (value === undefined || value === null) return { deleted: true };
  const r = asRecord(value);
  return {
    deleted: r.deleted === undefined ? true : asBool(r.deleted),
    ...(r.id === undefined || r.id === null ? {} : { id: asIdString(r.id) }),
  };
}

export function parseDevWorkspace(value: unknown): DesktopDevWorkspace {
  const r = asRecord(value);
  return {
    id: asIdString(r.id),
    projectId: asIdString(r.projectId),
    name: asString(r.name),
    branchName: asString(r.branchName),
    worktreePath: asString(r.worktreePath),
    isPrimary: r.isPrimary === undefined ? false : asBool(r.isPrimary),
    ...(typeof r.existsOnDisk === "boolean" ? { existsOnDisk: r.existsOnDisk } : {}),
    createdAt: r.createdAt === undefined ? "" : asString(r.createdAt),
  };
}

export function parseDevWorkspaces(value: unknown): DesktopDevWorkspace[] {
  return extractList(value, "工作区").map(parseDevWorkspace);
}

function parseGitFileStatus(value: unknown): DesktopDevGitFileStatus {
  const r = asRecord(value);
  return {
    path: asString(r.path),
    originalPath: asNullableString(r.originalPath),
    indexStatus: r.indexStatus === undefined ? " " : asString(r.indexStatus),
    worktreeStatus: r.worktreeStatus === undefined ? " " : asString(r.worktreeStatus),
    staged: r.staged === undefined ? false : asBool(r.staged),
    unstaged: r.unstaged === undefined ? false : asBool(r.unstaged),
    untracked: r.untracked === undefined ? false : asBool(r.untracked),
    conflicted: r.conflicted === undefined ? false : asBool(r.conflicted),
  };
}

export function parseDevGitStatus(value: unknown): DesktopDevGitStatus {
  const r = asRecord(value);
  if (!Array.isArray(r.files)) throw new Error("Git 状态文件列表无效");
  const files = r.files.map(parseGitFileStatus);
  const branchName = asNullableString(r.branchName);
  return {
    ...(r.workspaceId === undefined || r.workspaceId === null
      ? {}
      : { workspaceId: asIdString(r.workspaceId) }),
    ...(typeof r.worktreePath === "string" ? { worktreePath: r.worktreePath } : {}),
    isGitRepository: r.isGitRepository === undefined ? true : asBool(r.isGitRepository),
    branchName,
    branch: branchName,
    upstream: asNullableString(r.upstream),
    headOid: asNullableString(r.headOid),
    ahead: r.ahead === undefined ? 0 : asNumber(r.ahead),
    behind: r.behind === undefined ? 0 : asNumber(r.behind),
    stashCount: r.stashCount === undefined ? 0 : asNumber(r.stashCount),
    isClean: r.isClean === undefined ? files.length === 0 : asBool(r.isClean),
    files,
  };
}

export function parseDevGitDiff(value: unknown): DesktopDevGitDiff {
  const r = asRecord(value);
  return {
    ...(r.workspaceId === undefined || r.workspaceId === null
      ? {}
      : { workspaceId: asIdString(r.workspaceId) }),
    path: asNullableString(r.path),
    staged: r.staged === undefined ? false : asBool(r.staged),
    diff: r.diff === undefined ? "" : asString(r.diff),
    truncated: r.truncated === undefined ? false : asBool(r.truncated),
  };
}

export function parseDevGitCommitResult(value: unknown): DesktopDevGitCommitResult {
  const r = asRecord(value);
  const branchName = asNullableString(r.branchName);
  return {
    ...(r.workspaceId === undefined || r.workspaceId === null
      ? {}
      : { workspaceId: asIdString(r.workspaceId) }),
    commitSha: asString(r.commitSha),
    branchName,
    branch: branchName,
    summary: asNullableString(r.summary),
  };
}

export function parseDevGitCommitMessageResult(value: unknown): DesktopDevGitCommitMessageResult {
  const r = asRecord(value);
  const message = asString(r.message).trim();
  const completedAt = asString(r.completedAt);
  if (!message || !Number.isFinite(Date.parse(completedAt))) {
    throw new Error("Git 提交说明响应无效");
  }
  return {
    workspaceId: asIdString(r.workspaceId),
    engine: parseEngineKind(r.engine),
    model: asString(r.model),
    message,
    completedAt,
  };
}

export function parseDevSshKeyItem(value: unknown): DesktopDevSshKeyItem {
  const r = asRecord(value);
  return {
    name: asString(r.name),
    algorithm: asString(r.algorithm),
    fingerprint: asString(r.fingerprint),
    comment: asNullableString(r.comment),
    publicKey: asString(r.publicKey),
    hasPrivateKey: r.hasPrivateKey === undefined ? false : asBool(r.hasPrivateKey),
    updatedAt: r.updatedAt === undefined || r.updatedAt === null ? "" : asString(r.updatedAt),
  };
}

export function parseDevSshKeyList(value: unknown): DesktopDevSshKeyList {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("SSH 密钥列表响应无效");
  const items = r.items.map(parseDevSshKeyItem);
  return {
    sshDirectory: r.sshDirectory === undefined ? "~/.ssh" : asString(r.sshDirectory),
    items,
    total: r.total === undefined ? items.length : asNumber(r.total),
  };
}

function parseGitCommitItem(value: unknown): DesktopDevGitCommitItem {
  const r = asRecord(value);
  return {
    hash: asString(r.hash),
    shortHash: r.shortHash === undefined ? asString(r.hash).slice(0, 7) : asString(r.shortHash),
    parents: Array.isArray(r.parents) ? r.parents.map(asString) : [],
    authorName: asString(r.authorName),
    authorEmail: r.authorEmail === undefined ? "" : asString(r.authorEmail),
    committedAt: asString(r.committedAt),
    subject: asString(r.subject),
    refs: Array.isArray(r.refs) ? r.refs.map(asString) : [],
  };
}

export function parseDevGitLogResult(value: unknown): DesktopDevGitLogResult {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("Git 提交历史列表无效");
  return {
    branch: asNullableString(r.branch),
    upstream: asNullableString(r.upstream),
    ahead: r.ahead === undefined ? 0 : asNumber(r.ahead),
    behind: r.behind === undefined ? 0 : asNumber(r.behind),
    items: r.items.map(parseGitCommitItem),
  };
}

export function parseDevGitCommitDetail(value: unknown): DesktopDevGitCommitDetail {
  const r = asRecord(value);
  const rawFilesChanged = Array.isArray(r.filesChanged) ? r.filesChanged : [];
  return {
    hash: asString(r.hash),
    shortHash: r.shortHash === undefined ? asString(r.hash).slice(0, 7) : asString(r.shortHash),
    parents: Array.isArray(r.parents) ? r.parents.map(asString) : [],
    authorName: asString(r.authorName),
    authorEmail: r.authorEmail === undefined ? "" : asString(r.authorEmail),
    committedAt: asString(r.committedAt),
    subject: asString(r.subject),
    body: r.body === undefined || r.body === null ? "" : asString(r.body),
    filesChanged: rawFilesChanged.map((item) =>
      typeof item === "string" ? item : asString(asRecord(item).path),
    ),
    diff: r.diff === undefined || r.diff === null ? "" : asString(r.diff),
    truncated: r.truncated === undefined ? false : asBool(r.truncated),
  };
}

function parseGitCompareFile(value: unknown): DesktopDevGitCompareFile {
  const r = asRecord(value);
  return {
    path: asString(r.path),
    status: r.status === undefined || r.status === null ? "M" : asString(r.status),
  };
}

export function parseDevGitCompareResult(value: unknown): DesktopDevGitCompareResult {
  const r = asRecord(value);
  const commitsOnlyInTarget = Array.isArray(r.commitsOnlyInTarget)
    ? r.commitsOnlyInTarget.map(parseGitCommitItem)
    : [];
  const commitsOnlyInBase = Array.isArray(r.commitsOnlyInBase)
    ? r.commitsOnlyInBase.map(parseGitCommitItem)
    : [];
  const filesChanged = Array.isArray(r.filesChanged) ? r.filesChanged.map(parseGitCompareFile) : [];
  return {
    baseRef: asString(r.baseRef),
    targetRef: asString(r.targetRef),
    aheadCount: r.aheadCount === undefined ? commitsOnlyInTarget.length : asNumber(r.aheadCount),
    behindCount: r.behindCount === undefined ? commitsOnlyInBase.length : asNumber(r.behindCount),
    commitsOnlyInTarget,
    commitsOnlyInBase,
    filesChanged,
    diff: r.diff === undefined || r.diff === null ? "" : asString(r.diff),
    truncated: r.truncated === undefined ? false : asBool(r.truncated),
  };
}

function parseGitBranchItem(value: unknown): DesktopDevGitBranchItem {
  const r = asRecord(value);
  return {
    name: asString(r.name),
    isCurrent: r.isCurrent === undefined ? false : asBool(r.isCurrent),
    isRemote: r.isRemote === undefined ? false : asBool(r.isRemote),
    upstream: asNullableString(r.upstream),
    commitShortHash:
      r.commitShortHash === undefined || r.commitShortHash === null
        ? ""
        : asString(r.commitShortHash),
    checkedOutWorkspacePath: asNullableString(r.checkedOutWorkspacePath),
  };
}

export function parseDevGitBranchList(value: unknown): DesktopDevGitBranchList {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("Git 分支列表无效");
  return {
    current: asNullableString(r.current),
    items: r.items.map(parseGitBranchItem),
  };
}

export function parseDevGitBranchOperationResult(
  value: unknown,
): DesktopDevGitBranchOperationResult {
  const r = asRecord(value);
  return {
    operation: asString(r.operation),
    summary: r.summary === undefined || r.summary === null ? "" : asString(r.summary),
    status: parseDevGitStatus(r.status),
  };
}

function parseGitRemoteItem(value: unknown): DesktopDevGitRemoteItem {
  const r = asRecord(value);
  return {
    name: asString(r.name),
    fetchUrl: asString(r.fetchUrl),
    pushUrl: r.pushUrl === undefined ? asString(r.fetchUrl) : asString(r.pushUrl),
  };
}

export function parseDevGitRemoteList(value: unknown): DesktopDevGitRemoteList {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("Git 远程仓库列表无效");
  return {
    items: r.items.map(parseGitRemoteItem),
  };
}

export function parseDevGitConnectionTestResult(value: unknown): DesktopDevGitConnectionTestResult {
  const r = asRecord(value);
  return {
    reachable: asBool(r.reachable),
    remoteName:
      r.remoteName === undefined || r.remoteName === null ? "origin" : asString(r.remoteName),
    remoteUrl: r.remoteUrl === undefined || r.remoteUrl === null ? "" : asString(r.remoteUrl),
    authMode: parseGitAuthMode(r.authMode),
    defaultBranch: asNullableString(r.defaultBranch),
    headCount: r.headCount === undefined ? 0 : asNumber(r.headCount),
    latencyMs: r.latencyMs === undefined ? 0 : asNumber(r.latencyMs),
    message: r.message === undefined || r.message === null ? "" : asString(r.message),
  };
}

function parseSyncOperation(value: unknown): DesktopDevGitSyncOperation {
  const raw = typeof value === "string" ? value.toLowerCase() : "";
  if (raw === "fetch" || raw === "pull" || raw === "push") return raw;
  throw new Error(`未知 Git 同步操作: ${raw}`);
}

export function parseDevGitSyncResult(value: unknown): DesktopDevGitSyncResult {
  const r = asRecord(value);
  return {
    operation: parseSyncOperation(r.operation),
    remoteName:
      r.remoteName === undefined || r.remoteName === null ? "origin" : asString(r.remoteName),
    branch: asNullableString(r.branch),
    summary: r.summary === undefined || r.summary === null ? "" : asString(r.summary),
    status: parseDevGitStatus(r.status),
  };
}

function parseGitStashItem(value: unknown): DesktopDevGitStashItem {
  const r = asRecord(value);
  return {
    index: asNumber(r.index),
    stashRef: r.stashRef === undefined ? `stash@{${asNumber(r.index)}}` : asString(r.stashRef),
    branch: asNullableString(r.branch),
    message: r.message === undefined || r.message === null ? "" : asString(r.message),
    createdAt: r.createdAt === undefined || r.createdAt === null ? "" : asString(r.createdAt),
  };
}

export function parseDevCheckpoints(value: unknown): DesktopDevCheckpoint[] {
  return extractList(value, "检查点").map((item) => {
    const r = asRecord(item);
    return {
      id: asIdString(r.id),
      groupId: asIdString(r.groupId),
      label: asString(r.label),
      path: asString(r.path),
      head: asString(r.head),
      size: asNumber(r.size),
      indexMode: asNumber(r.indexMode),
      diskMode: asNumber(r.diskMode),
      createdAt: asString(r.createdAt),
    };
  });
}
function checkpointPart(value: unknown): DesktopDevCheckpointPart {
  const r = asRecord(value);
  const size = asNumber(r.size),
    mode = asNumber(r.mode),
    digest = asNullableString(r.digest),
    text = asNullableString(r.text);
  if (
    !Number.isSafeInteger(size) ||
    size < 0 ||
    !Number.isSafeInteger(mode) ||
    mode < 0 ||
    (mode === 0
      ? size !== 0 || digest !== null || text !== null
      : !digest || !/^[0-9A-F]{64}$/u.test(digest))
  )
    throw new Error("检查点文件信息无效");
  return { mode, size, digest, text };
}
export function parseDevCheckpointPreview(value: unknown): DesktopDevCheckpointPreview {
  const r = asRecord(value);
  const revision = asString(r.revision);
  if (!/^[0-9A-F]{64}$/u.test(revision)) throw new Error("检查点版本无效");
  return {
    id: asIdString(r.id),
    path: asString(r.path),
    revision,
    currentIndex: checkpointPart(r.currentIndex),
    savedIndex: checkpointPart(r.savedIndex),
    currentDisk: checkpointPart(r.currentDisk),
    savedDisk: checkpointPart(r.savedDisk),
  };
}

export function parseDevGitStashList(value: unknown): DesktopDevGitStashList {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("Git Stash 列表无效");
  return {
    items: r.items.map(parseGitStashItem),
  };
}

function parsePendingApproval(value: unknown): DesktopDevPendingApproval | null {
  if (value === null || value === undefined) return null;
  let target: unknown = value;
  if (typeof target === "string") {
    if (!target.trim()) return null;
    try {
      target = JSON.parse(target) as unknown;
    } catch {
      return null;
    }
  }
  const r = asRecord(target);
  return {
    approvalId: asString(r.approvalId),
    kind: asNullableString(r.kind),
    title: asNullableString(r.title),
    command: asNullableString(r.command),
    cwd: asNullableString(r.cwd),
    description: asNullableString(r.description ?? r.reason),
    payload:
      r.payload && typeof r.payload === "object" && !Array.isArray(r.payload)
        ? (r.payload as Record<string, unknown>)
        : null,
    requestedAt: asNullableString(r.requestedAt),
  };
}

function parseSessionEdits(value: unknown): DesktopDevSessionEdit[] {
  if (!Array.isArray(value)) throw new Error("会话编辑权限无效");
  return value.map((field: unknown) => {
    if (field === "title" || field === "favorite" || field === "archived") return field;
    throw new Error("会话可编辑字段无效");
  });
}

function attachmentNumber(value: unknown, min: number, max: number) {
  const number = asNumber(value);
  if (!Number.isInteger(number) || number < min || number > max) throw new Error("附件数值无效");
  return number;
}
function attachmentIdOf(value: unknown) {
  const id = asIdString(value);
  if (!/^[1-9][0-9]*$/u.test(id)) throw new Error("附件标识无效");
  return id;
}
function attachmentDigest(value: unknown) {
  const digest = asString(value);
  if (!/^[0-9A-F]{64}$/u.test(digest)) throw new Error("附件摘要无效");
  return digest;
}
function attachmentPath(value: unknown) {
  const path = asString(value);
  if (
    !path ||
    path.length > 512 ||
    path.includes("\\") ||
    path.split("/").some((part) => !part || part === "." || part === "..")
  )
    throw new Error("附件名称无效");
  return path;
}
export function parseAttachment(value: unknown): DesktopDevAttachment {
  const row = asRecord(value),
    size = attachmentNumber(row.size, 1, 33554432),
    partSize = attachmentNumber(row.partSize, 262144, 262144);
  const count = Math.ceil(size / partSize),
    expiresAt = asString(row.expiresAt);
  const uploaded = extractList(row.uploaded, "已传分片").map((item) =>
    attachmentNumber(item, 0, count - 1),
  );
  if (
    typeof row.ready !== "boolean" ||
    !Number.isFinite(Date.parse(expiresAt)) ||
    new Set(uploaded).size !== uploaded.length ||
    (row.ready && uploaded.length !== count)
  )
    throw new Error("附件状态无效");
  return {
    attachmentId: attachmentIdOf(row.attachmentId),
    relativePath: attachmentPath(row.relativePath),
    size,
    partSize,
    uploaded,
    expiresAt,
    ready: row.ready,
    sha256: attachmentDigest(row.sha256),
  };
}
export function parseAttachments(value: unknown) {
  return extractList(asRecord(value).items, "附件").map(parseAttachment);
}
export function parseAttachmentPart(value: unknown): DesktopDevAttachmentPart {
  const row = asRecord(value),
    content = asString(row.content);
  if (
    !content ||
    content.length > 349528 ||
    content.length % 4 ||
    !/^[A-Za-z0-9+/]+={0,2}$/u.test(content)
  )
    throw new Error("附件分片格式无效");
  return {
    index: attachmentNumber(row.index, 0, 127),
    content,
    sha256: attachmentDigest(row.sha256),
  };
}
function sectionName(value: unknown) {
  const name = asString(value);
  if (!name.trim() || name.length > 512 || name.includes("\0")) throw new Error("文档分区名称无效");
  return name;
}
export function parseAttachmentIndex(value: unknown): DesktopDevAttachmentIndex {
  const row = asRecord(value),
    { kind } = row;
  if (kind !== "sheet" && kind !== "archive" && kind !== "word" && kind !== "pdf")
    throw new Error("文档类型无效");
  const sections = extractList(row.sections, "文档分区").map(sectionName);
  const count = attachmentNumber(row.count, 1, 4194305);
  if (
    sections.length > 256 ||
    new Set(sections).size !== sections.length ||
    sections.length !== (kind === "sheet" || kind === "archive" ? count : 0)
  )
    throw new Error("文档目录无效");
  return { kind, sections, count };
}
function parseAttachmentReference(value: unknown): DesktopDevAttachmentReference {
  const row = asRecord(value),
    { kind } = row;
  if (
    kind !== "image" &&
    kind !== "text" &&
    kind !== "sheet" &&
    kind !== "word" &&
    kind !== "pdf" &&
    kind !== "archive"
  )
    throw new Error("附件类型无效");
  const reference: DesktopDevAttachmentReference = {
    attachmentId: attachmentIdOf(row.attachmentId),
    kind,
    revision: attachmentDigest(row.revision),
  };
  if (kind === "sheet" || kind === "archive") reference.section = sectionName(row.section);
  else if (row.section != null) throw new Error("附件分区无效");
  if (kind === "sheet") {
    const cells = asString(row.cells);
    if (!/^[A-Z]{1,3}[1-9]\d{0,6}(?::[A-Z]{1,3}[1-9]\d{0,6})?$/u.test(cells))
      throw new Error("工作表范围无效");
    reference.cells = cells;
  } else if (row.cells != null) throw new Error("附件范围无效");
  if (row.startLine == null && row.endLine == null && kind !== "pdf") return reference;
  if (kind === "image" || kind === "sheet") throw new Error("附件行号无效");
  const startLine = attachmentNumber(row.startLine, 1, 4194305);
  return { ...reference, startLine, endLine: attachmentNumber(row.endLine, startLine, 4194305) };
}
export function parseAttachmentPreview(value: unknown): DesktopDevAttachmentPreview {
  const row = asRecord(value),
    reference = parseAttachmentReference(row.reference),
    mimeType = asString(row.mimeType),
    content = asString(row.content);
  const lineCount = attachmentNumber(row.lineCount, 0, 4194305);
  if (
    reference.kind === "image"
      ? !["image/png", "image/jpeg", "image/webp"].includes(mimeType) ||
        !!content ||
        lineCount !== 0
      : mimeType !== "text/plain" || content.length > 16000 || lineCount < (reference.endLine ?? 1)
  )
    throw new Error("附件预览无效");
  return {
    reference,
    relativePath: attachmentPath(row.relativePath),
    size: attachmentNumber(row.size, 1, 4194304),
    content,
    mimeType,
    lineCount,
  };
}
function shareId(value: unknown): string {
  const id = asIdString(value);
  if (!/^[1-9][0-9]{0,18}$/u.test(id) || BigInt(id) > 9223372036854775807n)
    throw new Error("分享编号无效");
  return id;
}
function reviewMetadata(row: Record<string, unknown>): DesktopDevReview {
  const ownerAccountId = shareId(row.ownerAccountId),
    recipientAccountId = row.recipientAccountId == null ? null : shareId(row.recipientAccountId);
  const expiresAt = row.expiresAt == null ? null : asString(row.expiresAt);
  const { kind, resolved, revoked } = row;
  const first = asNumber(row.first),
    last = asNumber(row.last),
    revision = asNumber(row.revision);
  if (
    ownerAccountId === recipientAccountId ||
    (recipientAccountId === null) !== (expiresAt === null) ||
    (expiresAt !== null &&
      (!Number.isFinite(Date.parse(expiresAt)) || !/(Z|\+00:00)$/u.test(expiresAt))) ||
    (kind !== "计划" && kind !== "差异" && kind !== "代码") ||
    typeof resolved !== "boolean" ||
    typeof revoked !== "boolean" ||
    ![first, last, revision].every(Number.isSafeInteger) ||
    first < 1 ||
    last < first ||
    last > 1048576 ||
    revision < 1
  )
    throw new Error("审阅信息无效");
  return {
    reviewId: shareId(row.reviewId),
    ownerAccountId,
    recipientAccountId,
    expiresAt,
    kind,
    resolved,
    revoked,
    first,
    last,
    revision,
  };
}
export function parseReview(value: unknown) {
  const row = asRecord(value);
  if (row.excerpt != null || row.comments != null) throw new Error("审阅列表含有正文");
  return reviewMetadata(row);
}
export function parseReviewPage(value: unknown) {
  const r = asRecord(value);
  if (!Array.isArray(r.items) || r.items.length > 20) throw new Error("审阅列表无效");
  const beforeReviewId = r.beforeReviewId == null ? null : shareId(r.beforeReviewId),
    items = r.items.map(parseReview);
  if (
    (beforeReviewId !== null &&
      (items.length !== 20 || items.at(-1)?.reviewId !== beforeReviewId)) ||
    items.some((item, i) => i > 0 && BigInt(item.reviewId) >= BigInt(items[i - 1]!.reviewId))
  )
    throw new Error("审阅分页无效");
  return { items, beforeReviewId };
}
export function parseReviewThread(value: unknown): DesktopDevReviewThread {
  const r = asRecord(value),
    row = reviewMetadata(r);
  const excerpt = r.excerpt == null ? null : asString(r.excerpt);
  if (
    !Array.isArray(r.comments) ||
    r.comments.length > 100 ||
    (excerpt === null
      ? !row.revoked || r.comments.length > 0
      : !excerpt.trim() ||
        excerpt.length > 16000 ||
        excerpt.split("\n").length !== row.last - row.first + 1 ||
        r.comments.length === 0)
  )
    throw new Error("审阅正文无效");
  const comments = r.comments.map((value: unknown) => {
    const c = asRecord(value),
      authorId = shareId(c.authorId),
      text = asString(c.text),
      createdAt = asString(c.createdAt);
    if (
      !text.trim() ||
      text.length > 2000 ||
      !Number.isFinite(Date.parse(createdAt)) ||
      (authorId !== row.ownerAccountId && authorId !== row.recipientAccountId)
    )
      throw new Error("审阅意见无效");
    return { authorId, text, createdAt };
  });
  return { ...row, excerpt, comments };
}
function shareMetadata(row: Record<string, unknown>): DesktopDevShare {
  const ownerAccountId = shareId(row.ownerAccountId);
  const recipientAccountId = shareId(row.recipientAccountId);
  const expiresAt = asString(row.expiresAt);
  if (
    ownerAccountId === recipientAccountId ||
    !Number.isFinite(Date.parse(expiresAt)) ||
    !/(Z|\+00:00)$/u.test(expiresAt)
  )
    throw new Error("分享授权信息无效");
  return { shareId: shareId(row.shareId), ownerAccountId, recipientAccountId, expiresAt };
}
export function parseShare(value: unknown): DesktopDevShare {
  const row = asRecord(value);
  if (row.content != null) throw new Error("分享元数据不能包含原文");
  return shareMetadata(row);
}
export function parseShareExcerpt(value: unknown): DesktopDevShareExcerpt {
  const row = asRecord(value),
    content = asString(row.content);
  if (!content.trim() || content.includes("\0") || content.length > 16000)
    throw new Error("分享选区无效");
  return { ...shareMetadata(row), content };
}
export function parseSharePage(value: unknown): DesktopDevSharePage {
  const row = asRecord(value);
  if (!Array.isArray(row.items) || row.items.length > 20) throw new Error("分享列表无效");
  const items: DesktopDevShare[] = row.items.map(parseShare);
  const beforeShareId = row.beforeShareId == null ? null : shareId(row.beforeShareId);
  if (
    (beforeShareId !== null && (items.length !== 20 || items.at(-1)?.shareId !== beforeShareId)) ||
    items.some(
      (item, index) => index > 0 && BigInt(item.shareId) >= BigInt(items[index - 1]!.shareId),
    )
  )
    throw new Error("分享分页无效");
  return { items, beforeShareId };
}

function parseQuoteReference(value: unknown): DesktopDevQuoteReference {
  const row = asRecord(value);
  const sessionId = asIdString(row.sessionId),
    startSequence = asNumber(row.startSequence),
    endSequence = asNumber(row.endSequence);
  const offset = asNumber(row.offset),
    length = asNumber(row.length),
    revision = asString(row.revision);
  if (
    !/^[1-9][0-9]*$/u.test(sessionId) ||
    ![startSequence, endSequence, offset, length].every(Number.isSafeInteger) ||
    startSequence < 1 ||
    endSequence < startSequence ||
    endSequence - startSequence >= 8192 ||
    offset < 0 ||
    offset >= 1048576 ||
    length < 1 ||
    length > 16000 ||
    !/^[0-9A-F]{64}$/u.test(revision)
  )
    throw new Error("会话引用无效");
  return { sessionId, startSequence, endSequence, offset, length, revision };
}
export function parseQuotePreview(value: unknown): DesktopDevQuotePreview {
  const row = asRecord(value);
  const reference = parseQuoteReference(row.reference),
    content = asString(row.content);
  if ((row.role !== "assistant" && row.role !== "user") || content.length !== reference.length)
    throw new Error("会话预览无效");
  return { reference, role: row.role, engine: parseEngineKind(row.engine), content };
}
function parseSourcePath(value: unknown) {
  const row = asRecord(value);
  const kind = row.kind;
  const path = asString(row.path);
  if (
    (kind !== "file" && kind !== "directory") ||
    !path ||
    path.length > 1024 ||
    path.startsWith("/") ||
    path.split("/").includes("..")
  )
    throw new Error("工作区引用无效");
  return { kind, path } as const;
}
function parseSourceReference(value: unknown): DesktopDevSourceReference {
  const row = asRecord(value);
  const target = parseSourcePath(row);
  const revision = asString(row.revision);
  if (!/^[A-F0-9]{64}$/.test(revision)) throw new Error("引用版本无效");
  if (row.startLine == null && row.endLine == null) return { ...target, revision };
  const startLine = asNumber(row.startLine),
    endLine = asNumber(row.endLine);
  if (
    !Number.isInteger(startLine) ||
    !Number.isInteger(endLine) ||
    startLine < 1 ||
    endLine < startLine ||
    target.kind !== "file"
  )
    throw new Error("行号范围无效");
  return { ...target, revision, startLine, endLine };
}
export function parseWorkspaceFile(value: unknown): DesktopDevWorkspaceFile {
  const row = asRecord(value);
  const relativePath = parseSourcePath({ path: row.relativePath, kind: "file" }).path;
  const size = attachmentNumber(row.size, 1, 33554432),
    partSize = attachmentNumber(row.partSize, 262144, 262144);
  const hashes = extractList(row.hashes, "工作区分片").map(attachmentDigest);
  if (hashes.length !== Math.ceil(size / partSize)) throw new Error("文件分片数量错误");
  return { relativePath, size, partSize, sha256: attachmentDigest(row.sha256), hashes };
}
export function parseSourcePage(value: unknown): DesktopDevSourcePage {
  const row = asRecord(value);
  return {
    truncated: asBool(row.truncated),
    items: extractList(row, "工作区引用").map((item) => ({
      ...parseSourcePath(item),
      changed: asBool(asRecord(item).changed),
    })),
  };
}
export function parseSourcePreview(value: unknown): DesktopDevSourcePreview {
  const row = asRecord(value);
  const content = asString(row.content),
    lineCount = asNumber(row.lineCount);
  if (!Number.isInteger(lineCount) || lineCount < 0 || content.length > 16000)
    throw new Error("引用预览无效");
  return { reference: parseSourceReference(row.reference), content, lineCount };
}

export function parseDevSessionMatches(value: unknown): DesktopDevSessionMatches {
  const page = asRecord(value);
  return {
    beforeSessionId: asNullableIdString(page.beforeSessionId),
    items: extractList(page, "会话搜索").map((item) => {
      const match = asRecord(item);
      const sequence = asNumber(match.sequence);
      if (!Number.isSafeInteger(sequence) || sequence < 1) throw new Error("会话搜索位置无效");
      return { sessionId: asIdString(match.sessionId), sequence, excerpt: asString(match.excerpt) };
    }),
  };
}

export function parseBrowserApproval(
  value: unknown,
  sessionId: string,
  plan: DesktopDevBrowserPlan,
) {
  const session = parseDevSession(value);
  if (session.id !== sessionId) throw new Error("浏览器报告会话不匹配");
  return { session, report: parseBrowserReport(asRecord(value).browserResult, plan) };
}
export function parseBrowserRun(
  value: unknown,
  workspaceId: string,
  clientRequestId: string,
  plan: DesktopDevBrowserPlan,
) {
  const result = asRecord(value);
  if (result.workspaceId !== workspaceId || result.clientRequestId !== clientRequestId)
    throw new Error("浏览器报告工作区或请求不匹配");
  return parseBrowserReport(result.report, plan);
}
export function parseSessionBrowserLive(
  value: unknown,
  sessionId: string,
  workspaceId: string,
  approvalId: string,
  command: DesktopDevLiveCommand,
) {
  const result = asRecord(value);
  if (result.sessionId !== sessionId) throw new Error("接管的会话不匹配");
  return {
    engine: parseEngineKind(result.engine),
    browser: parseBrowserLive(result.browser, workspaceId, approvalId, command),
  };
}
export function parseBrowserLive(
  value: unknown,
  workspaceId: string,
  clientRequestId: string,
  command: DesktopDevLiveCommand,
): DesktopDevLiveResult {
  const result = asRecord(value);
  const { controlId, sequence } = result;
  if (
    result.workspaceId !== workspaceId ||
    result.clientRequestId !== clientRequestId ||
    typeof controlId !== "string" ||
    !/^[a-f0-9]{32}$/.test(controlId) ||
    typeof sequence !== "number" ||
    sequence !== (command.kind === "start" ? 1 : command.sequence + 1) ||
    (command.kind !== "start" && controlId !== command.controlId)
  )
    throw new Error("实时浏览器通道或画面序号不匹配");
  if (command.kind === "finish" || command.kind === "stop") {
    if (result.frame != null || (command.kind === "stop" && result.report != null))
      throw new Error("浏览器未关闭");
    return {
      controlId,
      sequence,
      frame: null,
      report:
        command.kind === "finish"
          ? readBrowserReport(result.report, command.total, true, command.download, undefined)
          : null,
    };
  }
  const { completed, total, paused, image, rejected } = asRecord(result.frame);
  if (
    result.report != null ||
    typeof completed !== "number" ||
    typeof total !== "number" ||
    !Number.isSafeInteger(completed) ||
    !Number.isSafeInteger(total) ||
    completed < 0 ||
    total < completed ||
    total > 24 ||
    typeof paused !== "boolean" ||
    typeof rejected !== "boolean" ||
    (command.kind === "start" && (completed !== 0 || total !== command.plan.steps.length)) ||
    (command.kind !== "frame" && paused !== (command.kind === "pause")) ||
    (rejected && command.kind !== "fill")
  )
    throw new Error("实时浏览器状态无效");
  if (paused) {
    if (image != null) throw new Error("隐私暂停时禁止传输画面");
    return {
      controlId,
      sequence,
      frame: { paused, completed, total, image: null, rejected },
      report: null,
    };
  }
  if (
    typeof image !== "string" ||
    !image.startsWith("/9j/") ||
    image.length > 2796204 ||
    image.length % 4 !== 0 ||
    !/^[A-Za-z0-9+/]*={0,2}$/.test(image) ||
    !atob(image).endsWith("\xff\xd9")
  )
    throw new Error("浏览器画面无效");
  return {
    controlId,
    sequence,
    frame: { paused, completed, total, image, rejected },
    report: null,
  };
}
function parseBrowserReport(value: unknown, plan: DesktopDevBrowserPlan) {
  return readBrowserReport(
    value,
    plan.steps.length,
    plan.screenshot,
    plan.steps.some((step) => step.kind === "download"),
    plan,
  );
}

function parseBrowserTrace(value: unknown, total: number, plan?: DesktopDevBrowserPlan) {
  const expected: string[] = ["authorize", "driver", "launch", "context", "navigate"];
  for (let index = 0; index < total; index++) {
    if (!plan) expected.push("interactive");
    expected.push(plan?.steps[index]?.kind ?? "step");
  }
  if (!plan) expected.push("interactive");
  expected.push("capture", "cleanup");
  if (!Array.isArray(value) || value.length !== expected.length || value.length > 56)
    throw new Error("浏览器计时阶段不完整");
  let elapsed = 0;
  const trace: NonNullable<DesktopDevBrowserReport["trace"]> = [];
  for (const [index, item] of value.entries()) {
    const r = asRecord(item);
    const { name, micros } = r;
    if (
      typeof name !== "string" ||
      Object.keys(r).length !== 2 ||
      (expected[index] === "step"
        ? !["visible", "expect", "fill", "upload", "click", "download"].includes(name)
        : name !== expected[index]) ||
      typeof micros !== "number" ||
      !Number.isSafeInteger(micros) ||
      micros < 0
    )
      throw new Error("浏览器计时字段无效");
    elapsed += micros;
    if (elapsed > 210_000_000) throw new Error("浏览器计时超出范围");
    trace.push({ name: name as (typeof trace)[number]["name"], micros });
  }
  return trace;
}

function readBrowserReport(
  value: unknown,
  total: number,
  screenshot: boolean,
  download: boolean,
  plan: DesktopDevBrowserPlan | undefined,
) {
  const r = asRecord(value);
  const network = asRecord(r.network);
  const logs = asRecord(r.console);
  const count = (value: unknown) => {
    const result = asNumber(value);
    if (!Number.isSafeInteger(result) || result < 0) throw new Error("浏览器报告计数无效");
    return result;
  };
  const binary = (value: unknown, expected: boolean, limit: number) => {
    if (!expected && value == null) return null;
    if (
      !expected ||
      typeof value !== "string" ||
      value.length > 4 * Math.ceil(limit / 3) ||
      value.length % 4 !== 0 ||
      !/^[A-Za-z0-9+/]*={0,2}$/.test(value) ||
      atob(value).length > limit
    )
      throw new Error("浏览器报告附件无效");
    return value;
  };
  const report: DesktopDevBrowserReport = {
    ...(r.trace == null ? {} : { trace: parseBrowserTrace(r.trace, total, plan) }),
    version: asString(r.version),
    steps: count(r.steps),
    network: {
      requests: count(network.requests),
      blocked: count(network.blocked),
      errors: count(network.errors),
      bytes: count(network.bytes),
    },
    console: { warnings: count(logs.warnings), errors: count(logs.errors) },
    screenshot: binary(r.screenshot, screenshot, 6 * 1024 * 1024),
    download: binary(r.download, download, 1024 * 1024),
  };
  if (
    report.steps !== total ||
    !report.version ||
    report.version.length > 128 ||
    (report.screenshot !== null && !report.screenshot.startsWith("iVBORw0KGgo"))
  )
    throw new Error("浏览器报告与本次审批不匹配");
  return report;
}

export function parseDevSession(value: unknown): DesktopDevSession {
  const r = asRecord(value);
  const latestSeq =
    r.latestSequence !== undefined
      ? asNumber(r.latestSequence)
      : r.lastSequence !== undefined
        ? asNumber(r.lastSequence)
        : 0;
  return {
    id: asIdString(r.id),
    workspaceId: asIdString(r.workspaceId),
    projectId: asNullableIdString(r.projectId),
    title: typeof r.title === "string" ? r.title : "",
    engine: parseEngineKind(r.engine),
    externalSessionId: asNullableString(r.externalSessionId),
    status: parseDevSessionStatus(r.status),
    model: asNullableString(r.model),
    effort: r.effort === null || r.effort === undefined ? null : parseEffortLevel(r.effort),
    mode: r.mode === undefined ? "plan" : parseSessionMode(r.mode),
    pendingApproval: parsePendingApproval(r.pendingApproval),
    lastError: asNullableString(r.lastError),
    ...(r.favorite == null ? {} : { favorite: asBool(r.favorite) }),
    ...(r.archived == null ? {} : { archived: asBool(r.archived) }),
    ...(r.organizationRevision == null
      ? {}
      : { organizationRevision: asNumber(r.organizationRevision) }),
    ...(r.organizationEdits == null
      ? {}
      : { organizationEdits: parseSessionEdits(r.organizationEdits) }),
    latestSequence: latestSeq,
    lastSequence: latestSeq,
    ownerAccountId: asNullableIdString(r.ownerAccountId),
    createdAt: r.createdAt === undefined ? "" : asString(r.createdAt),
    updatedAt: r.updatedAt === undefined ? "" : asString(r.updatedAt),
  };
}

export function parseDevSessions(value: unknown): DesktopDevSession[] {
  return extractList(value, "研发会话").map(parseDevSession);
}

function parseOptionalMetadata(value: unknown): Record<string, unknown> | null {
  if (value === null || value === undefined) return null;
  if (typeof value === "string") {
    if (!value.trim()) return null;
    try {
      const parsed = JSON.parse(value) as unknown;
      return parsed && typeof parsed === "object" && !Array.isArray(parsed)
        ? (parsed as Record<string, unknown>)
        : { value: parsed };
    } catch {
      return { raw: value };
    }
  }
  if (typeof value === "object" && !Array.isArray(value)) {
    return value as Record<string, unknown>;
  }
  return null;
}

export function parseDevSessionEvent(value: unknown): DesktopDevSessionEvent {
  const r = asRecord(value);
  const payload = parseOptionalMetadata(r.payload);
  return {
    ...(r.id === undefined || r.id === null ? {} : { id: asIdString(r.id) }),
    ...(r.sessionId === undefined || r.sessionId === null
      ? {}
      : { sessionId: asIdString(r.sessionId) }),
    sequence: asNumber(r.sequence),
    kind: parseEventKind(r.kind),
    role: asNullableString(r.role),
    content: typeof r.content === "string" ? r.content : "",
    toolName: asNullableString(r.toolName ?? payload?.toolName),
    approvalId: asNullableString(r.approvalId ?? payload?.approvalId),
    payload,
    metadata: payload,
    createdAt: r.createdAt === undefined ? "" : asString(r.createdAt),
  };
}

function historyEntry(value: unknown): DesktopDevHistoryEntry {
  const item = asRecord(value);
  const externalId = asString(item.externalId);
  if (!/^[a-zA-Z0-9_-]{1,256}$/.test(externalId)) throw new Error("原生会话标识无效");
  return { externalId, title: asString(item.title), updatedAt: asNullableString(item.updatedAt) };
}

export function parseDevHistoryPage(value: unknown): DesktopDevHistoryPage {
  const row = asRecord(value);
  return {
    items: extractList(row.items, "原生历史").map(historyEntry),
    nextCursor: asNullableString(row.nextCursor),
    canFork: asBool(row.canFork),
    canLoad: asBool(row.canLoad),
  };
}

export function parseDevHistoryPreview(value: unknown): DesktopDevHistoryPreview {
  const row = asRecord(value);
  const revision = asString(row.revision);
  if (!/^[0-9A-F]{64}$/.test(revision)) throw new Error("预览版本无效");
  return {
    entry: historyEntry(row.entry),
    revision,
    canFork: asBool(row.canFork),
    canLoad: asBool(row.canLoad),
    truncated: asBool(row.truncated),
    messages: extractList(row.messages, "历史消息").map((item) => {
      const msg = asRecord(item);
      if (msg.role !== "user" && msg.role !== "assistant") throw new Error("不支持的历史消息");
      return { role: msg.role, text: asString(msg.text), turnId: asNullableString(msg.turnId) };
    }),
  };
}

function forgeNumber(value: unknown) {
  if (typeof value !== "string" || !/^[1-9]\d{0,18}$/u.test(value))
    throw new Error("无效的托管记录编号");
  return value;
}
export function parseMcpTools(value: unknown, workspaceId: string) {
  const r = asRecord(value);
  if (r.workspaceId !== workspaceId || !Array.isArray(r.items) || r.items.length > 64)
    throw new Error("MCP 工具目录无效");
  const names = new Set<string>();
  return r.items.map((raw) => {
    const row = asRecord(raw);
    const name = asString(row.name),
      description = asString(row.description),
      revision = asString(row.revision);
    if (
      !/^[A-Za-z][A-Za-z0-9_-]{0,62}$/.test(name) ||
      names.has(name) ||
      !/^[A-F0-9]{64}$/.test(revision) ||
      !description.trim() ||
      description.length > 400
    )
      throw new Error("MCP 工具条目无效");
    names.add(name);
    return { name, description, revision };
  });
}
export function workflowName(value: unknown) {
  if (typeof value !== "string" || !/^[A-Za-z0-9_一-鿿][A-Za-z0-9_一-鿿-]{0,63}$/u.test(value))
    throw new Error("工作流名称无效");
  return value;
}
export function parseWorkflowList(value: unknown, sessionId: string) {
  const r = asRecord(value);
  if (
    r.sessionId !== sessionId ||
    !Array.isArray(r.names) ||
    r.names.length > 128 ||
    new Set(r.names).size !== r.names.length
  )
    throw new Error("工作流目录无效");
  return r.names.map(workflowName);
}
export function parseWorkflow(value: unknown, sessionId: string, name: string): DesktopDevWorkflow {
  const r = asRecord(value);
  const engine = r.engine,
    model = asNullableString(r.model),
    revision = asString(r.revision);
  const sequence = asNumber(r.sequence),
    completed = asNumber(r.completed);
  if (
    r.sessionId !== sessionId ||
    r.name !== name ||
    (engine !== "custom" && !isDesktopCliEngine(engine)) ||
    !/^[A-F0-9]{64}$/u.test(revision) ||
    !Number.isSafeInteger(sequence) ||
    sequence < 0 ||
    !Array.isArray(r.steps) ||
    !r.steps.length ||
    r.steps.length > 12 ||
    !Number.isInteger(completed) ||
    completed < 0 ||
    completed > r.steps.length
  )
    throw new Error("工作流预览与会话不匹配");
  const steps = r.steps.map(asString);
  if (steps.some((s) => !s.trim() || s.includes("\0")) || steps.join("").length > 16000)
    throw new Error("工作流步骤无效");
  return {
    sessionId,
    engine: engine as DesktopDevWorkflow["engine"],
    model,
    name,
    revision,
    sequence,
    steps,
    completed,
  };
}
export function parseExtensionChange(
  value: unknown,
  workspaceId: string,
  engine: string,
  kind: string,
  name: string,
  action: boolean | "install" | "remove",
  preview: boolean,
): string | null {
  const r = asRecord(value);
  if (
    r.workspaceId !== workspaceId ||
    r.engine !== engine ||
    r.kind !== kind ||
    r.name !== name ||
    (typeof action === "boolean" ? r.enabled !== action : r.operation !== action)
  )
    throw new Error("扩展变更范围不匹配");
  if (preview && typeof r.reviewId === "string" && /^[a-f0-9]{32}$/u.test(r.reviewId))
    return r.reviewId;
  if (!preview && r.reviewId === null) return null;
  throw new Error("扩展变更结果不匹配");
}
export function parseContainerBinding(
  value: unknown,
  projectId: string,
  workspaceId: string,
  root: string,
): DesktopDevContainer | "ssh" {
  const r = asRecord(value);
  if (r.transport !== "ssh")
    return parseWorkspaceContainer(r, projectId, workspaceId, root, "local");
  if (r.projectId !== projectId || r.workspaceId !== workspaceId || r.root !== root)
    throw Object.assign(new Error("容器工作区不匹配，请重新预览"), { status: 409 });
  return "ssh";
}

export function parseWorkspaceContainer(
  value: unknown,
  projectId: string,
  workspaceId: string,
  root: string,
  expectedTransport: "local" | "ssh",
): DesktopDevContainer {
  const r = asRecord(value);
  if (
    r.transport !== expectedTransport &&
    !(expectedTransport === "local" && r.transport === undefined)
  )
    throw Object.assign(new Error("容器传输方式不匹配，请重新预览"), { status: 409 });
  const host = asString(r.host),
    user = asString(r.user),
    directory = asString(r.directory),
    containerId = asString(r.containerId),
    revision = asString(r.revision);
  if (
    r.projectId !== projectId ||
    r.workspaceId !== workspaceId ||
    r.root !== root ||
    !/^[A-Za-z0-9][A-Za-z0-9.-]{0,127}$/u.test(host) ||
    !/^[a-f0-9]{64}$/u.test(containerId) ||
    !/^[A-F0-9]{64}$/u.test(revision) ||
    !/^[1-9]\d{0,9}:[1-9]\d{0,9}$/u.test(user) ||
    !directory.startsWith("/") ||
    directory.length > 512 ||
    directory.trim() !== directory ||
    /[\p{Cc}\\]/u.test(directory) ||
    directory
      .slice(1)
      .split("/")
      .some((x) => !x || x === "." || x === "..")
  )
    throw Object.assign(new Error("容器工作区不匹配，请重新预览"), { status: 409 });
  return {
    projectId,
    workspaceId,
    root,
    host,
    user,
    directory,
    containerId,
    revision,
    ...(r.transport === undefined ? {} : { transport: expectedTransport }),
  };
}

export function parseExtensions(
  value: unknown,
  workspaceId: string,
  engine: "agy" | "codex",
  kind: DesktopDevExtensionCatalog["kind"],
  includeLifecycle: boolean,
): DesktopDevExtensionCatalog {
  const r = asRecord(value);
  if (
    r.workspaceId !== workspaceId ||
    r.engine !== engine ||
    r.kind !== kind ||
    !Array.isArray(r.items) ||
    r.items.length > 512
  )
    throw new Error("扩展目录范围不匹配");
  const names = new Set<string>();
  const items = r.items.map((row): DesktopDevExtensionCatalog["items"][number] => {
    const item = asRecord(row);
    const name = asString(item.name);
    const transport = asString(item.transport);
    const lifecycle = item.lifecycle ?? undefined;
    if (
      lifecycle !== undefined &&
      (!includeLifecycle ||
        kind === "hook" ||
        (lifecycle !== "install" && lifecycle !== "remove") ||
        !isDevExtensionBindingName(engine, kind, name) ||
        (kind === "mcp" ? transport !== "stdio" : transport !== "plugin") ||
        (lifecycle === "remove"
          ? item.manageable !== true
          : item.enabled !== false || (item.manageable != null && item.manageable !== false)))
    )
      throw new Error("扩展安装或移除条目无效");
    if (
      !/^[A-Za-z0-9_][A-Za-z0-9_.@-]{0,159}$/u.test(name) ||
      names.has(name) ||
      (transport !== "stdio" &&
        transport !== "http" &&
        transport !== "sse" &&
        transport !== "plugin" &&
        transport !== "hook") ||
      (kind === "hook") !== (transport === "hook") ||
      (kind === "plugin") !== (transport === "plugin")
    )
      throw new Error("扩展目录条目无效");
    names.add(name);
    if (transport === "hook") {
      const hook = asRecord(item.hook);
      const eventName = asString(hook.eventName);
      const handlerType = asString(hook.handlerType);
      const source = asString(hook.source);
      const trustStatus = asString(hook.trustStatus);
      const managed = asBool(hook.managed);
      const displayOrder = asNumber(hook.displayOrder);
      if (
        !name.startsWith(eventName + "-") ||
        !/^[a-zA-Z]+-[A-F0-9]{24}$/u.test(name) ||
        !Number.isSafeInteger(displayOrder) ||
        displayOrder < 0
      )
        throw new Error("钩子目录条目无效");
      if (engine === "agy") {
        if (
          (eventName !== "sessionStart" &&
            eventName !== "preToolUse" &&
            eventName !== "postToolUse" &&
            eventName !== "preInvocation" &&
            eventName !== "postInvocation" &&
            eventName !== "stop") ||
          handlerType !== "command" ||
          (source !== "user" && source !== "project" && source !== "plugin") ||
          trustStatus !== "unknown" ||
          managed ||
          typeof hook.displayOrder !== "number" ||
          (item.manageable != null && item.manageable !== false)
        )
          throw new Error("agy 钩子目录条目无效");
        return {
          name,
          transport,
          enabled: asBool(item.enabled),
          hook: { eventName, handlerType, source, trustStatus, managed, displayOrder },
        };
      }
      if (
        engine !== "codex" ||
        ![
          "preModelRequest",
          "postModelRequest",
          "preToolUse",
          "permissionRequest",
          "postToolUse",
          "preCompact",
          "postCompact",
          "sessionStart",
          "sessionEnd",
          "userPromptSubmit",
          "subagentStart",
          "subagentStop",
          "stop",
          "interrupt",
        ].includes(eventName) ||
        !["command", "mcpTool", "prompt", "agent"].includes(handlerType) ||
        ![
          "system",
          "user",
          "project",
          "mdm",
          "sessionFlags",
          "plugin",
          "cloudRequirements",
          "cloudManagedConfig",
          "legacyManagedConfigFile",
          "legacyManagedConfigMdm",
          "unknown",
        ].includes(source) ||
        (trustStatus !== "trusted" &&
          trustStatus !== "untrusted" &&
          trustStatus !== "managed" &&
          trustStatus !== "modified") ||
        (item.manageable === true && (managed || source !== "user" || trustStatus !== "trusted"))
      )
        throw new Error("钩子目录条目无效");
      return {
        name,
        transport,
        enabled: asBool(item.enabled),
        ...(item.manageable === true ? { manageable: true } : {}),
        hook: { eventName, handlerType, source, trustStatus, managed, displayOrder },
      };
    }
    return {
      name,
      transport,
      enabled: asBool(item.enabled),
      ...(item.manageable === true ? { manageable: true } : {}),
      ...(lifecycle ? { lifecycle } : {}),
    };
  });
  return { workspaceId, engine, kind, items };
}

function forgeRepo(value: unknown): DesktopDevForgeRepository {
  const { id, provider, repository, writable } = asRecord(value);
  if (
    (provider !== "github" && provider !== "gitlab" && provider !== "gitea") ||
    typeof repository !== "string" ||
    !/^https:\/\/[A-Za-z0-9.-]+(?::\d+)?(?:\/[A-Za-z0-9_][A-Za-z0-9_.-]*){2,}$/u.test(repository) ||
    typeof id !== "string" ||
    id.length > 640 ||
    id !== provider + ":" + repository ||
    typeof writable !== "boolean"
  )
    throw Error("无效的托管仓库");
  return { id, provider, repository, writable };
}
export function parseForgePage(
  value: unknown,
  workspaceId: string,
  query: DesktopDevForgeQuery,
): DesktopDevForgePage {
  const r = asRecord(value);
  if (
    r.workspaceId !== workspaceId ||
    !Array.isArray(r.targets) ||
    !Array.isArray(r.items) ||
    r.items.length > 20 ||
    typeof r.mayHaveMore !== "boolean"
  )
    throw Error("无效的托管仓库响应");
  const targets = r.targets.map(forgeRepo);
  if (
    new Set(targets.map((t) => t.id)).size !== targets.length ||
    (query.kind === "targets"
      ? r.items.length !== 0 || r.mayHaveMore
      : targets.length !== 1 || targets[0]?.id !== query.target)
  )
    throw Error("托管仓库已变化");
  const items = r.items.map((row: unknown) => {
    const entry = asRecord(row);
    const number = forgeNumber(entry.number);
    const { title, state } = entry;
    const branch = entry.branch ?? null;
    const runId = entry.runId ?? null;
    if (
      typeof title !== "string" ||
      title.length > 360 ||
      typeof state !== "string" ||
      state.length > 360 ||
      (branch !== null && (typeof branch !== "string" || branch.length > 360)) ||
      (query.kind === "run" ? runId !== number : runId !== null)
    )
      throw Error("托管条目类型不匹配");
    return { number, title, state, branch, runId: query.kind === "run" ? number : null };
  });
  return { workspaceId, targets, items, mayHaveMore: r.mayHaveMore };
}

export function parseForgeResult(
  value: unknown,
  command: DesktopDevForgeWrite,
): DesktopDevForgeResult {
  const { ticket, target, number, expiresAt } = asRecord(value);
  if (target !== command.target) throw Error("托管目标不匹配");
  if (command.action === "preview") {
    if (
      typeof ticket !== "string" ||
      !/^[a-f0-9]{32}$/u.test(ticket) ||
      typeof expiresAt !== "string" ||
      !Number.isFinite(Date.parse(expiresAt)) ||
      number != null
    )
      throw Error("无效的托管预览");
    return { target, ticket, expiresAt, number: null };
  }
  if (ticket != null || expiresAt != null || (command.kind === "run" && number !== command.runId))
    throw Error("托管结果不匹配");
  return { target, ticket: null, expiresAt: null, number: forgeNumber(number) };
}

export function parseProjectKnowledge(
  value: unknown,
  workspaceId: string,
  projectId: string,
): DesktopDevKnowledgeSnapshot {
  const r = asRecord(value);
  if (
    r.workspaceId !== workspaceId ||
    r.projectId !== projectId ||
    !Array.isArray(r.items) ||
    r.items.length > 64 ||
    typeof r.revision !== "number" ||
    !Number.isSafeInteger(r.revision) ||
    r.revision < 0 ||
    r.revision > 2147483647
  )
    throw new Error("知识集合与当前项目不符");
  const ids = new Set<string>();
  const items: DesktopDevKnowledgeSnapshot["items"] = [];
  let total = 0;
  for (const item of r.items) {
    const { id, kind, pinned, title, text } = asRecord(item);
    if (
      typeof id !== "string" ||
      !/^[a-f0-9]{32}$/.test(id) ||
      ids.has(id) ||
      (kind !== "rule" && kind !== "memory") ||
      typeof pinned !== "boolean" ||
      typeof title !== "string" ||
      !title.trim() ||
      title.length > 80 ||
      /[\r\n\0]/.test(title) ||
      typeof text !== "string" ||
      !text.trim() ||
      text.length > 8000 ||
      text.includes("\0")
    )
      throw new Error("知识条目无效");
    total += title.length + text.length;
    if (total > 128000) throw new Error("知识集合过大");
    ids.add(id);
    items.push({ id, title, text, pinned, kind });
  }
  return { workspaceId, projectId, revision: r.revision, items };
}

function parseQueuedKnowledge(value: unknown): DesktopDevKnowledgeSelection {
  const r = asRecord(value);
  const revision = asNumber(r.revision);
  if (
    !Number.isSafeInteger(revision) ||
    revision < 1 ||
    !Array.isArray(r.ids) ||
    r.ids.length < 1 ||
    r.ids.length > 16 ||
    !r.ids.every((id: unknown) => typeof id === "string" && /^[a-f0-9]{32}$/.test(id))
  )
    throw new Error("待发知识引用无效");
  return {
    projectId: asString(r.projectId),
    engine: parseEngineKind(r.engine),
    model: asString(r.model),
    revision,
    ids: r.ids,
  };
}

const goalStates: DesktopDevGoal["status"][] = [
  "scheduled",
  "due",
  "missed",
  "empty",
  "ready",
  "running",
  "approval",
  "paused",
  "review",
  "blocked",
  "changed",
  "limit",
  "expired",
  "complete",
  "next",
  "failed",
];

export function parseDevTaskPage(value: unknown, query: DesktopDevTaskQuery): DesktopDevTaskPage {
  const page = asRecord(value);
  const total = asNumber(page.total);
  if (
    !Number.isSafeInteger(total) ||
    total < 0 ||
    !Array.isArray(page.items) ||
    page.items.length !==
      Math.min(query.pageSize, Math.max(0, total - (query.page - 1) * query.pageSize))
  )
    throw new Error("任务分页无效");
  if (query.scope === "notice" && total > 1) throw new Error("通知对应多个任务");
  const seen = new Set<string>();
  function taskId(raw: unknown) {
    const id = asString(raw);
    if (!/^[1-9][0-9]{0,18}$/.test(id)) throw new Error("任务定位无效");
    return id;
  }
  return {
    total,
    items: page.items.map((item): DesktopDevTaskPage["items"][number] => {
      const row = asRecord(item);
      const sessionId = taskId(row.sessionId);
      const noticeSequence = query.scope === "notice" ? asNumber(row.noticeSequence) : undefined;
      if (
        noticeSequence !== undefined
          ? !Number.isSafeInteger(noticeSequence) || noticeSequence < 0
          : row.noticeSequence != null
      )
        throw new Error("通知位置无效");
      const engine = parseEngineKind(row.engine);
      const queued = asNumber(row.queued);
      if (
        seen.has(sessionId) ||
        !Number.isSafeInteger(queued) ||
        queued < 0 ||
        (!query.custom && engine === "custom")
      )
        throw new Error("任务范围无效");
      seen.add(sessionId);
      let goal: DesktopDevTaskPage["items"][number]["goal"] = null;
      if (row.goal != null) {
        const g = asRecord(row.goal);
        const status = goalStates.find((item) => item === g.status);
        const usedTurns = asNumber(g.usedTurns),
          maxTurns = asNumber(g.maxTurns),
          deadline = asNullableString(g.deadline);
        if (
          !query.goals ||
          !status ||
          status === "empty" ||
          !Number.isSafeInteger(usedTurns) ||
          !Number.isSafeInteger(maxTurns) ||
          maxTurns < 1 ||
          maxTurns > 8 ||
          usedTurns < 0 ||
          usedTurns > maxTurns ||
          (usedTurns ? !deadline || !Number.isFinite(Date.parse(deadline)) : deadline !== null)
        )
          throw new Error("任务目标进度无效");
        goal = { status, usedTurns, maxTurns, deadline };
      }
      return {
        sessionId,
        projectId: taskId(row.projectId),
        noticeSequence,
        workspaceId: taskId(row.workspaceId),
        projectName: asString(row.projectName),
        workspaceName: asString(row.workspaceName),
        title: asString(row.title),
        engine,
        status: parseDevSessionStatus(row.status),
        queued,
        paused: asBool(row.paused),
        goal,
      };
    }),
  };
}

export function parseDevMerge(
  value: unknown,
  projectId: string,
  command: DesktopDevMergeCommand,
): DesktopDevMerge {
  const r = asRecord(value);
  const { sourceWorkspaceId, targetWorkspaceId } = command;
  const {
    sourceBranch,
    targetBranch,
    sourceHead,
    targetHead,
    revision,
    outcome,
    paths,
    ticket,
    expiresAt,
    commit,
  } = r;
  const branch = (v: unknown): v is string =>
    typeof v === "string" && !!v && v.length <= 256 && !/\p{Cc}/u.test(v);
  const sha = (v: unknown): v is string =>
    typeof v === "string" && /^(?:[0-9a-f]{40}|[0-9a-f]{64})$/.test(v);
  if (
    projectId !== r.projectId ||
    r.sourceWorkspaceId !== sourceWorkspaceId ||
    r.targetWorkspaceId !== targetWorkspaceId ||
    sourceWorkspaceId === targetWorkspaceId ||
    !branch(sourceBranch) ||
    !branch(targetBranch) ||
    sourceBranch === targetBranch ||
    !sha(sourceHead) ||
    !sha(targetHead) ||
    sourceHead.length !== targetHead.length ||
    revision !== command.revision + (command.action === "merge" ? 1 : 0) ||
    (outcome !== "merge" &&
      outcome !== "fast-forward" &&
      outcome !== "conflict" &&
      outcome !== "current" &&
      outcome !== "merged") ||
    (command.action === "merge") !== (outcome === "merged") ||
    !Array.isArray(paths) ||
    paths.length > 512 ||
    paths.some(
      (p: unknown) =>
        typeof p !== "string" ||
        !p ||
        p.length > 1024 ||
        /\p{Cc}/u.test(p) ||
        p.split("/").some((x) => !x || x === "." || x === ".."),
    ) ||
    (outcome === "conflict" && !paths.length) ||
    (outcome === "current" && paths.length)
  )
    throw new Error("团队合并与请求或版本不符");
  const result: DesktopDevMerge = {
    projectId,
    sourceWorkspaceId,
    targetWorkspaceId,
    sourceBranch,
    targetBranch,
    sourceHead,
    targetHead,
    revision,
    outcome,
    paths: paths.map(asString),
  };
  if (outcome === "merge" || outcome === "fast-forward") {
    if (
      typeof ticket !== "string" ||
      !/^[1-9][0-9]{0,18}$/.test(ticket) ||
      typeof expiresAt !== "string" ||
      !Number.isFinite(Date.parse(expiresAt)) ||
      commit != null ||
      sourceHead === targetHead
    )
      throw new Error("合并预览缺少有效确认信息");
    return { ...result, ticket, expiresAt };
  }
  if (
    ticket != null ||
    expiresAt != null ||
    (outcome === "merged"
      ? !sha(commit) || commit.length !== sourceHead.length || commit === targetHead
      : commit != null)
  )
    throw new Error("合并结果无效");
  return { ...result, ...(typeof commit === "string" ? { commit } : {}) };
}

export function parseDevTeam(
  value: unknown,
  projectId: string,
  command: DesktopDevTeamCommand,
): DesktopDevTeam {
  const r = asRecord(value);
  const paused = asBool(r.paused);
  const unavailable = asBool(r.unavailable);
  const number = (v: unknown, max: number) => {
    if (typeof v !== "number" || !Number.isInteger(v) || v < 0 || v > max)
      throw new Error("团队预算或版本无效");
    return v;
  };
  const id = (v: unknown) => {
    const raw = asString(v);
    if (!/^[1-9][0-9]{0,18}$/.test(raw)) throw new Error("团队成员标识无效");
    return raw;
  };
  const revision = number(r.revision, 2147483647);
  const maxTurns = number(r.maxTurns, 32);
  const usedTurns = number(r.usedTurns, maxTurns);
  if (
    projectId !== id(r.projectId) ||
    !Array.isArray(r.members) ||
    r.members.length > 4 ||
    (unavailable && r.members.length) ||
    !!maxTurns !== (unavailable || !!r.members.length) ||
    (!maxTurns && paused) ||
    (!revision && maxTurns) ||
    (command.action !== "snapshot" && revision !== command.revision + 1)
  )
    throw new Error("团队与项目或版本不匹配");
  const seen = new Set<string>();
  const spaces = new Set<string>();
  const members = r.members.map((item) => {
    const slot = asRecord(item);
    const sessionId = id(slot.sessionId);
    const workspaceId = id(slot.workspaceId);
    const engine = parseEngineKind(slot.engine);
    const after = slot.after == null ? undefined : id(slot.after);
    if (
      seen.has(sessionId) ||
      spaces.has(workspaceId) ||
      (after && !seen.has(after)) ||
      (engine === "custom" && !command.custom)
    )
      throw new Error("团队依赖或工作树无效");
    seen.add(sessionId);
    spaces.add(workspaceId);
    return { sessionId, workspaceId, engine, ...(after ? { after } : {}) };
  });
  return { projectId, revision, maxTurns, usedTurns, paused, unavailable, members };
}
export function parseDevGoal(value: unknown, sessionId: string): DesktopDevGoal {
  const r = asRecord(value);
  const { status, revision, latestSequence, maxTurns, minutes, usedTurns } = r;
  const scheduledFor = r.scheduledFor == null ? null : asString(r.scheduledFor);
  const objective = asNullableString(r.objective);
  const criterion = asNullableString(r.criterion);
  const deadline = asNullableString(r.deadline);
  function valid(n: unknown, min: number, max: number): n is number {
    return typeof n === "number" && Number.isSafeInteger(n) && n >= min && n <= max;
  }
  const state = goalStates.find((item) => item === status);
  if (
    !state ||
    (r.offline !== undefined && typeof r.offline !== "boolean") ||
    (r.offline === true && !scheduledFor) ||
    (scheduledFor !== null && (!Number.isFinite(Date.parse(scheduledFor)) || state === "empty")) ||
    (["scheduled", "due", "missed"].includes(state) && !scheduledFor) ||
    sessionId !== r.sessionId ||
    !valid(revision, state === "empty" ? 0 : 1, 2147483647) ||
    !valid(latestSequence, 0, Number.MAX_SAFE_INTEGER) ||
    !valid(maxTurns, state === "empty" ? 0 : 1, 8) ||
    !valid(usedTurns, 0, maxTurns) ||
    !valid(minutes, state === "empty" ? 0 : 1, 120) ||
    (state === "empty"
      ? objective !== null || criterion !== null || !!maxTurns || !!minutes
      : !objective?.trim() ||
        objective.length > 2000 ||
        !criterion?.trim() ||
        criterion.length > 1000) ||
    (usedTurns ? !deadline || !Number.isFinite(Date.parse(deadline)) : deadline !== null) ||
    (state === "next" && (!usedTurns || usedTurns >= maxTurns))
  )
    throw new Error("目标或预算与当前会话不符");
  return {
    sessionId,
    revision,
    latestSequence,
    objective,
    criterion,
    maxTurns,
    minutes,
    usedTurns,
    deadline,
    scheduledFor,
    status: state,
    ...(r.offline === true ? { offline: true } : {}),
  };
}

export function parseDevTurnQueue(value: unknown): DesktopDevTurnQueue {
  const row = asRecord(value);
  const revision = asNumber(row.revision);
  const latestSequence = asNumber(row.latestSequence);
  if (
    !Number.isSafeInteger(revision) ||
    revision < 0 ||
    !Number.isSafeInteger(latestSequence) ||
    latestSequence < 0 ||
    !Array.isArray(row.items)
  )
    throw new Error("无效的待发队列版本或列表");
  const ids = new Set<string>();
  const items = row.items.map((value: unknown) => {
    const item = asRecord(value);
    const clientRequestId = asString(item.clientRequestId);
    const prompt = asString(item.prompt);
    const effort = parseEffortLevel(item.effort);
    const mode = parseSessionMode(item.mode);
    const native = asBool(item.native);
    const serviceTier = asNullableString(item.serviceTier);
    if (
      !/^[a-f0-9]{32}$/.test(clientRequestId) ||
      ids.has(clientRequestId) ||
      !prompt.trim() ||
      prompt.length > 64000 ||
      mode !== item.mode ||
      effort !== item.effort ||
      (serviceTier && !native)
    )
      throw new Error("无效的待发指令");
    ids.add(clientRequestId);
    return {
      clientRequestId,
      ...(item.attachments == null
        ? {}
        : { attachments: extractList(item.attachments, "附件").map(parseAttachmentReference) }),
      ...(item.knowledge == null ? {} : { knowledge: parseQueuedKnowledge(item.knowledge) }),
      ...(item.quotes == null
        ? {}
        : { quotes: extractList(item.quotes, "会话引用").map(parseQuoteReference) }),
      ...(item.references == null
        ? {}
        : { references: extractList(item.references, "待发引用").map(parseSourceReference) }),
      prompt,
      effort,
      mode,
      native,
      serviceTier,
      ...(item.workspaceTools == null ? {} : { workspaceTools: asBool(item.workspaceTools) }),
      model: asNullableString(item.model),
    };
  });
  return {
    revision,
    latestSequence,
    paused: asBool(row.paused),
    status: parseDevSessionStatus(row.status),
    items,
  };
}

export function parseTaskPreview(value: unknown) {
  const { revision, command, files, bytes, exitCode, output } = asRecord(value);
  if (
    typeof revision !== "string" ||
    !/^[A-F0-9]{64}$/.test(revision) ||
    typeof command !== "string" ||
    !command ||
    command.length > 1024 ||
    !Array.isArray(files) ||
    files.length < 1 ||
    files.length > 32 ||
    !files.every(
      (file: unknown): file is string => typeof file === "string" && !!file && file.length <= 256,
    ) ||
    typeof bytes !== "number" ||
    !Number.isSafeInteger(bytes) ||
    bytes < 0 ||
    bytes > 2097152 ||
    (exitCode != null && (typeof exitCode !== "number" || !Number.isSafeInteger(exitCode))) ||
    (output != null && (typeof output !== "string" || output.length > 6000)) ||
    (exitCode == null) !== (output == null)
  )
    throw new Error("隔离任务预览无效");
  return { revision, command, files, bytes, exitCode: exitCode ?? null, output: output ?? null };
}
export function parseEditPreview(value: unknown) {
  const row = asRecord(value);
  const path = asString(row.path),
    startLine = asNumber(row.startLine),
    endLine = asNumber(row.endLine),
    revision = asString(row.revision);
  if (
    !path ||
    !Number.isSafeInteger(startLine) ||
    startLine < 1 ||
    !Number.isSafeInteger(endLine) ||
    endLine < startLine ||
    endLine - startLine >= 120 ||
    !/^[A-F0-9]{64}$/.test(revision) ||
    typeof row.before !== "string" ||
    typeof row.after !== "string" ||
    row.before.length > 8192 ||
    row.after.length > 8192
  )
    throw new Error("文件差异预览无效");
  return { path, startLine, endLine, revision, before: row.before, after: row.after };
}
export function parseDevSessionDetail(value: unknown): DesktopDevSessionDetail {
  const r = asRecord(value);
  const session = r.session !== undefined ? parseDevSession(r.session) : parseDevSession(r);
  const workspace =
    r.workspace && typeof r.workspace === "object" ? parseDevWorkspace(r.workspace) : undefined;
  const rawEvents = Array.isArray(r.events) ? r.events : Array.isArray(r.items) ? r.items : [];
  const events = rawEvents.map(parseDevSessionEvent);
  const maxSeq = events.reduce((acc, ev) => Math.max(acc, ev.sequence), session.latestSequence);
  return {
    session,
    ...(workspace ? { workspace } : {}),
    turns:
      r.turns === undefined
        ? []
        : extractList(r.turns, "会话轮次").map((item) => {
            const turn = asRecord(item);
            return {
              id: asIdString(turn.id),
              userSequence: asNumber(turn.userSequence),
              finalSequence: turn.finalSequence == null ? null : asNumber(turn.finalSequence),
              status: asString(turn.status),
              acceptedAt: asString(turn.acceptedAt),
              dispatchedAt: asNullableString(turn.dispatchedAt),
              finishedAt: asNullableString(turn.finishedAt),
            };
          }),
    events,
    latestSequence: maxSeq,
    nextSeq: maxSeq,
  };
}

export function parseDevSessionEventsResult(value: unknown): DesktopDevSessionEventsResult {
  const r = asRecord(value);
  const rawEvents = Array.isArray(r.items) ? r.items : Array.isArray(r.events) ? r.events : null;
  if (!rawEvents) throw new Error("研发会话事件增量列表无效");
  const events = rawEvents.map(parseDevSessionEvent);
  const maxEventSeq = events.reduce((acc, ev) => Math.max(acc, ev.sequence), 0);
  const latestSequence =
    r.latestSequence !== undefined
      ? asNumber(r.latestSequence)
      : r.nextSeq !== undefined
        ? asNumber(r.nextSeq)
        : maxEventSeq;
  return {
    sessionId: asIdString(r.sessionId),
    ...(r.status === undefined || r.status === null
      ? {}
      : { status: parseDevSessionStatus(r.status) }),
    ...(r.pendingApproval === undefined
      ? {}
      : { pendingApproval: parsePendingApproval(r.pendingApproval) }),
    items: events,
    events,
    latestSequence,
    nextSeq: latestSequence,
  };
}

export function parseDevMaintenanceSettings(value: unknown): DesktopDevMaintenanceSettings {
  const r = asRecord(value);
  const kind = asString(r.partitionScheduleKind);
  if (kind !== "interval" && kind !== "cron") throw new Error("分区维护触发类型无效");
  if (
    typeof r.goalScheduleEnabled !== "boolean" ||
    typeof r.attachmentCleanupEnabled !== "boolean" ||
    typeof r.partitionsEnabled !== "boolean"
  ) {
    throw new Error("维护配置开关无效");
  }
  return {
    goalScheduleEnabled: r.goalScheduleEnabled,
    goalScheduleIntervalSeconds: asNumber(r.goalScheduleIntervalSeconds),
    attachmentCleanupEnabled: r.attachmentCleanupEnabled,
    attachmentCleanupIntervalSeconds: asNumber(r.attachmentCleanupIntervalSeconds),
    partitionsEnabled: r.partitionsEnabled,
    deliveryHistoryRetentionDays: asNumber(r.deliveryHistoryRetentionDays),
    partitionScheduleKind: kind,
    partitionIntervalSeconds: asNumber(r.partitionIntervalSeconds),
    partitionCronExpression:
      r.partitionCronExpression == null ? null : asString(r.partitionCronExpression),
    timeZoneId: asString(r.timeZoneId),
    revision: asString(r.revision),
    updatedAtUtc: asString(r.updatedAtUtc),
    goalNextRunAt: r.goalNextRunAt == null ? null : asString(r.goalNextRunAt),
    goalLastStatus: r.goalLastStatus == null ? null : asString(r.goalLastStatus),
    attachmentNextRunAt: r.attachmentNextRunAt == null ? null : asString(r.attachmentNextRunAt),
    attachmentLastStatus: r.attachmentLastStatus == null ? null : asString(r.attachmentLastStatus),
    partitionNextRunAt: r.partitionNextRunAt == null ? null : asString(r.partitionNextRunAt),
    partitionLastStatus: r.partitionLastStatus == null ? null : asString(r.partitionLastStatus),
    synced: typeof r.synced === "boolean" ? r.synced : undefined,
  };
}
