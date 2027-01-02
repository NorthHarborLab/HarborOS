import type { DesktopAiCliEngineCode } from "./aiAdmin";

export type DesktopDevEngineKind = DesktopAiCliEngineCode | "custom";

export type DesktopDevEffortLevel =
  | "low"
  | "medium"
  | "high"
  | "xhigh"
  | "max"
  | "ultra"
  | "persistent"
  | "off"
  | "none";

export type DesktopDevSessionMode = "plan" | "accept-edits" | "auto" | "default" | "sandbox";

export type DesktopDevGitAuthMode =
  | "default"
  | "local-ssh-key"
  | "secret-ssh-key"
  | "secret-https-token";

export type DesktopDevSessionStatus =
  | "idle"
  | "running"
  | "waiting-approval"
  | "completed"
  | "failed"
  | "interrupted";

export type DesktopDevSessionEventKind =
  | "user"
  | "thinking"
  | "assistant"
  | "tool"
  | "approval"
  | "segment"
  | "status"
  | "error";

export interface DesktopDevEngineInfo {
  engine: DesktopDevEngineKind;
  displayName: string;
  available: boolean;
  executablePath: string | null;
  version: string | null;
  supportedModes: DesktopDevSessionMode[];
  supportedEfforts: DesktopDevEffortLevel[];
  models: string[];
}

export interface DesktopDevMcpTool {
  name: string;
  description: string;
  revision: string;
}
export interface DesktopDevWorkflow {
  sessionId: string;
  engine: DesktopDevEngineKind;
  model: string | null;
  name: string;
  revision: string;
  sequence: number;
  steps: string[];
  completed: number;
}
export interface DesktopDevWorkflowStep {
  name: string;
  revision: string;
  step: number;
  expectedSequence: number;
  clientRequestId: string;
}

export interface DesktopDevIsolatedInput {
  runId: string;
  engine: "agy" | "codex";
  prompt: string;
  paths: string[];
}

export function isDevIsolatedInput(value: unknown): value is DesktopDevIsolatedInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) return false;
  const { runId, engine, prompt, paths } = value as Record<string, unknown>;
  if (
    Object.keys(value).some((key) => !["runId", "engine", "prompt", "paths"].includes(key)) ||
    typeof runId !== "string" ||
    !/^[a-f0-9]{32}$/u.test(runId) ||
    (engine !== "agy" && engine !== "codex") ||
    typeof prompt !== "string" ||
    !prompt.trim() ||
    prompt.length > 8000 ||
    /[\p{Cc}\p{Cf}\p{Cs}]/u.test(prompt.replace(/[\t\r\n]/gu, "")) ||
    !Array.isArray(paths) ||
    paths.length < 1 ||
    paths.length > 16 ||
    new Set(paths).size !== paths.length
  )
    return false;
  for (const path of paths) {
    if (
      typeof path !== "string" ||
      path.length > 256 ||
      path.startsWith("-") ||
      /[:\\\p{Cc}\p{Cf}\p{Cs}]/u.test(path)
    )
      return false;
    for (const part of path.split("/")) {
      if (
        !part ||
        part.startsWith(".") ||
        part.trim() !== part ||
        /^(?:id_rsa|id_ed25519|credentials\.json|auth\.json)$/iu.test(part) ||
        /\.(?:pem|key|p12|pfx)$/iu.test(part)
      )
        return false;
    }
  }
  return true;
}

export interface DesktopDevIsolatedPreview {
  runId: string;
  workspaceId: string;
  engine: "agy" | "codex";
  profile: string;
  network: "offline" | "proxy";
  files: { path: string; sizeBytes: number }[];
  revision: string;
}

export interface DesktopDevIsolatedResult {
  runId: string;
  workspaceId: string;
  engine: "agy" | "codex";
  revision: string;
  output: string;
  changes: { path: string; before: string; after: string }[];
}

export interface DesktopDevContainer {
  transport?: "local" | "ssh";
  projectId: string;
  workspaceId: string;
  root: string;
  host: string;
  containerId: string;
  directory: string;
  user: string;
  revision: string;
}

// 与 DevExtensionBinding.Resolve 保持一致。只读目录可展示更多名称，写操作必须匹配绑定格式。
export function isDevExtensionBindingName(
  engine: "agy" | "codex",
  kind: "mcp" | "plugin" | "hook",
  name: unknown,
): name is string {
  if (typeof name !== "string" || !name || name.length > 160) return false;
  const parts = name.split("@");
  return (
    parts.length === (engine === "codex" && kind === "plugin" ? 2 : 1) &&
    parts.every((part) => /^[A-Za-z0-9_][A-Za-z0-9_-]*$/u.test(part))
  );
}

export interface DesktopDevExtensionCatalog {
  workspaceId: string;
  engine: "agy" | "codex";
  kind: "mcp" | "plugin" | "hook";
  items: {
    name: string;
    transport: "stdio" | "http" | "sse" | "plugin" | "hook";
    hook?:
      | {
          eventName:
            | "sessionStart"
            | "preToolUse"
            | "postToolUse"
            | "preInvocation"
            | "postInvocation"
            | "stop";
          handlerType: "command";
          source: "user" | "project" | "plugin";
          trustStatus: "unknown";
          managed: false;
          displayOrder: number;
        }
      | {
          eventName: string;
          handlerType: string;
          source: string;
          trustStatus: "trusted" | "untrusted" | "managed" | "modified";
          managed: boolean;
          displayOrder: number;
        };
    enabled: boolean;
    manageable?: boolean;
    lifecycle?: "install" | "remove";
  }[];
}
export interface DesktopDevEngineCatalog {
  loginRequired?: boolean;
  engine: DesktopDevEngineKind;
  protocol: "acp" | "app-server" | "mistyberry-ai";
  accountType: string | null;
  models: {
    id: string;
    name: string;
    isDefault: boolean;
    efforts: DesktopDevEffortLevel[];
    defaultEffort: DesktopDevEffortLevel | null;
    inputs: string[];
    serviceTiers: string[];
    workspaceTools?: boolean;
  }[];
  modes: DesktopDevSessionMode[];
  commands: { name: string; description: string; scope: string }[];
  quotas: { name: string; remainingPercent: number; resetsAt: string | null }[];
  capturedAt: string;
  warnings: string[];
}

export interface DesktopDevEngineQueryOptions {
  refresh?: boolean;
}

export interface DesktopDevEnginesResult {
  hostAgentConnected: boolean;
  engines: DesktopDevEngineInfo[];
  secretReferences: string[];
}

export interface DesktopDevProject {
  id: string;
  name: string;
  rootPath: string;
  defaultEngine: DesktopDevEngineKind;
  defaultModel: string | null;
  defaultEffort: DesktopDevEffortLevel;
  defaultMode: DesktopDevSessionMode;
  apiKeySecretReference: string | null;
  gitAuthMode?: DesktopDevGitAuthMode;
  gitSshKeyName?: string | null;
  gitSecretReference?: string | null;
  ownerAccountId: string | null;
  workspacesCount?: number;
  version: number;
  createdAt: string;
  updatedAt: string;
}

export interface DesktopCreateDevProjectInput {
  name: string;
  rootPath: string;
  defaultEngine?: DesktopDevEngineKind;
  defaultModel?: string | null;
  defaultEffort?: DesktopDevEffortLevel;
  defaultMode?: DesktopDevSessionMode;
  apiKeySecretReference?: string | null;
  gitAuthMode?: DesktopDevGitAuthMode;
  gitSshKeyName?: string | null;
  gitSecretReference?: string | null;
}

export interface DesktopUpdateDevProjectInput {
  name: string;
  rootPath?: string;
  defaultEngine?: DesktopDevEngineKind;
  defaultModel?: string | null;
  defaultEffort?: DesktopDevEffortLevel;
  defaultMode?: DesktopDevSessionMode;
  apiKeySecretReference?: string | null;
  gitAuthMode?: DesktopDevGitAuthMode;
  gitSshKeyName?: string | null;
  gitSecretReference?: string | null;
  version?: number;
}

export interface DesktopDevWorkspace {
  id: string;
  projectId: string;
  name: string;
  branchName: string;
  worktreePath: string;
  isPrimary: boolean;
  existsOnDisk?: boolean;
  createdAt: string;
}

export interface DesktopCreateDevWorkspaceInput {
  branchName: string;
  name?: string;
  baseRef?: string;
}

export interface DesktopDevGitFileStatus {
  path: string;
  originalPath: string | null;
  indexStatus: string;
  worktreeStatus: string;
  staged: boolean;
  unstaged: boolean;
  untracked: boolean;
  conflicted: boolean;
}

export interface DesktopDevGitStatus {
  workspaceId?: string;
  worktreePath?: string;
  isGitRepository: boolean;
  branchName: string | null;
  branch: string | null;
  upstream: string | null;
  headOid: string | null;
  ahead: number;
  behind: number;
  stashCount: number;
  isClean: boolean;
  files: DesktopDevGitFileStatus[];
}

export interface DesktopDevGitDiffQuery {
  path?: string;
  staged?: boolean;
}

export interface DesktopDevGitDiff {
  workspaceId?: string;
  path: string | null;
  staged: boolean;
  diff: string;
  truncated: boolean;
}

export interface DesktopDevGitStageInput {
  paths?: string[];
  all?: boolean;
  unstage?: boolean;
}

export interface DesktopDevGitDiscardInput {
  paths?: string[];
  all?: boolean;
  includeUntracked?: boolean;
}

export interface DesktopDevGitCommitInput {
  message: string;
  stageAll?: boolean;
}

export interface DesktopDevGitCommitResult {
  workspaceId?: string;
  commitSha: string;
  branchName: string | null;
  branch: string | null;
  summary: string | null;
}

export interface DesktopDevGitCommitMessageInput {
  engine: DesktopDevEngineKind;
  model: string;
  prompt: string;
}

export interface DesktopDevGitCommitMessageResult {
  workspaceId: string;
  engine: DesktopDevEngineKind;
  model: string;
  message: string;
  completedAt: string;
}

export interface DesktopDevSshKeyItem {
  name: string;
  algorithm: string;
  fingerprint: string;
  comment: string | null;
  publicKey: string;
  hasPrivateKey: boolean;
  updatedAt: string;
}

export interface DesktopDevSshKeyList {
  sshDirectory: string;
  items: DesktopDevSshKeyItem[];
  total: number;
}

export interface DesktopGenerateDevSshKeyInput {
  name: string;
  comment?: string | null;
}

export interface DesktopDevGitCommitItem {
  hash: string;
  shortHash: string;
  parents: string[];
  authorName: string;
  authorEmail: string;
  committedAt: string;
  subject: string;
  refs: string[];
}

export interface DesktopDevGitLogResult {
  branch: string | null;
  upstream: string | null;
  ahead: number;
  behind: number;
  items: DesktopDevGitCommitItem[];
}

export interface DesktopDevGitCommitDetail {
  hash: string;
  shortHash: string;
  parents: string[];
  authorName: string;
  authorEmail: string;
  committedAt: string;
  subject: string;
  body: string;
  filesChanged: string[];
  diff: string;
  truncated: boolean;
}

export interface DesktopDevGitCompareFile {
  path: string;
  status: string;
}

export interface DesktopDevGitCompareResult {
  baseRef: string;
  targetRef: string;
  aheadCount: number;
  behindCount: number;
  commitsOnlyInTarget: DesktopDevGitCommitItem[];
  commitsOnlyInBase: DesktopDevGitCommitItem[];
  filesChanged: DesktopDevGitCompareFile[];
  diff: string;
  truncated: boolean;
}

export interface DesktopDevGitBranchItem {
  name: string;
  isCurrent: boolean;
  isRemote: boolean;
  upstream: string | null;
  commitShortHash: string;
  checkedOutWorkspacePath: string | null;
}

export interface DesktopDevGitBranchList {
  current: string | null;
  items: DesktopDevGitBranchItem[];
}

export interface DesktopDevGitCheckoutInput {
  branch: string;
  createNew?: boolean;
  startPoint?: string | null;
}

export interface DesktopDevGitDeleteBranchInput {
  branch: string;
  isRemote?: boolean;
  force?: boolean;
  deleteRemote?: boolean;
  remoteName?: string | null;
  remoteBranch?: string | null;
}

export interface DesktopDevGitRenameBranchInput {
  oldBranch: string;
  newBranch: string;
}

export type DesktopDevGitMergeMode = "default" | "no-ff" | "squash" | "abort";

export interface DesktopDevGitMergeInput {
  sourceBranch?: string | null;
  mode?: DesktopDevGitMergeMode;
}

export type DesktopDevGitRebaseAction = "start" | "continue" | "abort";

export interface DesktopDevGitRebaseInput {
  ontoBranch?: string | null;
  action?: DesktopDevGitRebaseAction;
}

export type DesktopDevGitCherryPickAction = "apply" | "continue" | "abort";

export interface DesktopDevGitCherryPickInput {
  commitHash?: string | null;
  action?: DesktopDevGitCherryPickAction;
}

export interface DesktopDevGitBranchOperationResult {
  operation: string;
  summary: string;
  status: DesktopDevGitStatus;
}

export interface DesktopDevGitRemoteItem {
  name: string;
  fetchUrl: string;
  pushUrl: string;
}

export interface DesktopDevGitRemoteList {
  items: DesktopDevGitRemoteItem[];
}

export interface DesktopSaveDevGitRemoteInput {
  name: string;
  url: string;
}

export interface DesktopTestDevGitConnectionInput {
  remoteName?: string | null;
}

export interface DesktopDevGitConnectionTestResult {
  reachable: boolean;
  remoteName: string;
  remoteUrl: string;
  authMode: DesktopDevGitAuthMode;
  defaultBranch: string | null;
  headCount: number;
  latencyMs: number;
  message: string;
}

export type DesktopDevGitSyncOperation = "fetch" | "pull" | "push";

export interface DesktopDevGitFetchInput {
  remoteName?: string | null;
  prune?: boolean;
}

export interface DesktopDevGitPullInput {
  remoteName?: string | null;
  rebase?: boolean;
}

export interface DesktopDevGitPushInput {
  remoteName?: string | null;
  setUpstream?: boolean;
}

export interface DesktopDevGitSyncResult {
  operation: DesktopDevGitSyncOperation;
  remoteName: string;
  branch: string | null;
  summary: string;
  status: DesktopDevGitStatus;
}

export interface DesktopDevCheckpoint {
  id: string;
  groupId: string;
  label: string;
  path: string;
  head: string;
  createdAt: string;
  size: number;
  indexMode: number;
  diskMode: number;
}
export interface DesktopDevCheckpointPart {
  mode: number;
  size: number;
  digest: string | null;
  text: string | null;
}
export interface DesktopDevCheckpointPreview {
  id: string;
  path: string;
  revision: string;
  currentIndex: DesktopDevCheckpointPart;
  savedIndex: DesktopDevCheckpointPart;
  currentDisk: DesktopDevCheckpointPart;
  savedDisk: DesktopDevCheckpointPart;
}
export type DesktopDevRestoreScope = "disk" | "index" | "both";

export interface DesktopDevGitStashItem {
  index: number;
  stashRef: string;
  branch: string | null;
  message: string;
  createdAt: string;
}

export interface DesktopDevGitStashList {
  items: DesktopDevGitStashItem[];
}

export interface DesktopDevGitStashPushInput {
  message?: string | null;
  includeUntracked?: boolean;
}

export interface DesktopDevGitStashApplyInput {
  index: number;
  pop?: boolean;
}

export interface DesktopDevGitStashDropInput {
  index: number;
}

export interface DesktopDevPendingApproval {
  approvalId: string;
  kind: string | null;
  title: string | null;
  command: string | null;
  cwd: string | null;
  description: string | null;
  payload: Record<string, unknown> | null;
  requestedAt: string | null;
}

export type DesktopDevSessionEdit = "title" | "favorite" | "archived";

export type DesktopDevSessionChange = { revision: number } & (
  | { field: "title"; value: string }
  | { field: "favorite" | "archived"; value: boolean }
);

export interface DesktopDevSessionMatch {
  sessionId: string;
  sequence: number;
  excerpt: string;
}

export interface DesktopDevSessionMatches {
  items: DesktopDevSessionMatch[];
  beforeSessionId: string | null;
}

export interface DesktopDevSession {
  favorite?: boolean;
  archived?: boolean;
  organizationRevision?: number;
  organizationEdits?: DesktopDevSessionEdit[];
  id: string;
  workspaceId: string;
  projectId: string | null;
  title: string;
  engine: DesktopDevEngineKind;
  externalSessionId: string | null;
  status: DesktopDevSessionStatus;
  model: string | null;
  effort: DesktopDevEffortLevel | null;
  mode: DesktopDevSessionMode;
  pendingApproval: DesktopDevPendingApproval | null;
  lastError: string | null;
  latestSequence: number;
  lastSequence: number;
  ownerAccountId: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface DesktopDevSessionEvent {
  id?: string;
  sessionId?: string;
  sequence: number;
  kind: DesktopDevSessionEventKind;
  role: string | null;
  content: string;
  toolName: string | null;
  approvalId: string | null;
  payload: Record<string, unknown> | null;
  metadata: Record<string, unknown> | null;
  createdAt: string;
}

export interface DesktopDevSessionTurn {
  id: string;
  userSequence: number;
  finalSequence: number | null;
  status: string;
  acceptedAt: string;
  dispatchedAt: string | null;
  finishedAt: string | null;
}

export interface DesktopDevSessionDetail {
  turns?: DesktopDevSessionTurn[];
  session: DesktopDevSession;
  workspace?: DesktopDevWorkspace;
  events: DesktopDevSessionEvent[];
  latestSequence: number;
  nextSeq: number;
}

export interface DesktopDevAttachmentBegin {
  relativePath: string;
  size: number;
  sha256: string;
}
export interface DesktopDevWorkspaceFile extends DesktopDevAttachmentBegin {
  partSize: number;
  hashes: string[];
}
export interface DesktopDevAttachment extends DesktopDevAttachmentBegin {
  attachmentId: string;
  partSize: number;
  uploaded: number[];
  ready: boolean;
  expiresAt: string;
}
export interface DesktopDevAttachmentPart {
  index: number;
  content: string;
  sha256: string;
}
export interface DesktopDevAttachmentIndex {
  kind: "sheet" | "word" | "pdf" | "archive";
  sections: string[];
  count: number;
}
export interface DesktopDevAttachmentTarget {
  attachmentId: string;
  kind: "text" | "image" | DesktopDevAttachmentIndex["kind"];
  section?: string;
  cells?: string;
  startLine?: number;
  endLine?: number;
}
export interface DesktopDevAttachmentReference extends DesktopDevAttachmentTarget {
  revision: string;
}
export interface DesktopDevAttachmentPreview {
  reference: DesktopDevAttachmentReference;
  relativePath: string;
  size: number;
  mimeType: string;
  content: string;
  lineCount: number;
}

export interface DesktopDevReviewSource {
  sessionId: string;
  startSequence: number;
  endSequence: number;
  ordinal: number;
}
export interface DesktopDevReview {
  reviewId: string;
  ownerAccountId: string;
  recipientAccountId: string | null;
  expiresAt: string | null;
  first: number;
  last: number;
  kind: "代码" | "计划" | "差异";
  revision: number;
  resolved: boolean;
  revoked: boolean;
}
export interface DesktopDevReviewThread extends DesktopDevReview {
  excerpt: string | null;
  comments: { authorId: string; text: string; createdAt: string }[];
}
export interface DesktopDevShareRequest {
  requestId: string;
  recipientAccountId: string;
  minutes: 15 | 60 | 1440;
  reference: DesktopDevQuoteReference;
}
export interface DesktopDevShare {
  shareId: string;
  ownerAccountId: string;
  recipientAccountId: string;
  expiresAt: string;
}
export interface DesktopDevSharePage {
  items: DesktopDevShare[];
  beforeShareId: string | null;
}
export interface DesktopDevShareExcerpt extends DesktopDevShare {
  content: string;
}
export type DesktopDevShareDirection = "sent" | "received";
export interface DesktopDevQuoteTarget {
  sessionId: string;
  startSequence: number;
  endSequence: number;
  offset: number;
  length: number;
}
export interface DesktopDevQuoteReference extends DesktopDevQuoteTarget {
  revision: string;
}
export interface DesktopDevQuotePreview {
  reference: DesktopDevQuoteReference;
  role: "user" | "assistant";
  engine: DesktopDevEngineKind;
  content: string;
}
export interface DesktopDevSourceTarget {
  path: string;
  kind: "file" | "directory";
  startLine?: number;
  endLine?: number;
}
export interface DesktopDevSourceReference extends DesktopDevSourceTarget {
  revision: string;
}
export interface DesktopDevSourcePage {
  items: { path: string; kind: "file" | "directory"; changed: boolean }[];
  truncated: boolean;
}
export interface DesktopDevSourcePreview {
  reference: DesktopDevSourceReference;
  content: string;
  lineCount: number;
}

export type DesktopDevBrowserStep =
  | { kind: "visible" | "click" | "download"; target: string }
  | { kind: "expect" | "fill"; target: string; value: string }
  | { kind: "upload"; target: string; value: string; fileName: string };

export interface DesktopDevBrowserPlan {
  port: number;
  path: string;
  steps: DesktopDevBrowserStep[];
  postPaths: string[];
  screenshot: boolean;
}

export type DesktopDevLiveAction =
  | { kind: "frame" | "pause" | "resume" | "stop" | "next" | "up" | "down" }
  | { kind: "click"; x: number; y: number }
  | { kind: "fill"; text: string }
  | { kind: "finish"; total: number; download: boolean };
export type DesktopDevLiveCommand =
  | { kind: "start"; plan: DesktopDevBrowserPlan }
  | (DesktopDevLiveAction & { controlId: string; sequence: number });
export interface DesktopDevLiveResult {
  controlId: string;
  sequence: number;
  frame: {
    completed: number;
    total: number;
    image: string | null;
    paused: boolean;
    rejected: boolean;
  } | null;
  report: DesktopDevBrowserReport | null;
}
export interface DesktopDevBrowserReport {
  trace?: {
    name:
      | "authorize"
      | "driver"
      | "launch"
      | "context"
      | "navigate"
      | "interactive"
      | "capture"
      | "cleanup"
      | DesktopDevBrowserStep["kind"];
    micros: number;
  }[];
  version: string;
  steps: number;
  network: { requests: number; blocked: number; errors: number; bytes: number };
  console: { warnings: number; errors: number };
  screenshot: string | null;
  download: string | null;
}

export type DesktopDevForgeKind = "issue" | "pull" | "run";
export interface DesktopDevForgeRepository {
  id: string;
  provider: "github" | "gitlab" | "gitea";
  repository: string;
  writable: boolean;
}
export type DesktopDevForgeQuery =
  | { kind: "targets" }
  | { kind: DesktopDevForgeKind; target: string; page: number };
export interface DesktopDevForgeItem {
  number: string;
  title: string;
  state: string;
  branch: string | null;
  runId: string | null;
}
export interface DesktopDevForgePage {
  workspaceId: string;
  targets: DesktopDevForgeRepository[];
  items: DesktopDevForgeItem[];
  mayHaveMore: boolean;
}
export type DesktopDevForgeIntent = { target: string } & (
  | { kind: "issue"; title: string; body: string }
  | { kind: "pull"; title: string; body: string; source: string; destination: string }
  | { kind: "run"; runId: string }
);
export type DesktopDevForgeWrite = DesktopDevForgeIntent &
  ({ action: "preview" } | { action: "confirm"; ticket: string });
export type DesktopDevForgeResult = { target: string } & (
  | { ticket: string; expiresAt: string; number: null }
  | { ticket: null; expiresAt: null; number: string }
);

export interface DesktopDevKnowledgeItem {
  id: string;
  kind: "rule" | "memory";
  title: string;
  text: string;
  pinned: boolean;
}
export interface DesktopDevKnowledgeSnapshot {
  projectId: string;
  workspaceId: string;
  revision: number;
  items: DesktopDevKnowledgeItem[];
}
export type DesktopDevKnowledgeCommand =
  | { action: "read" }
  | {
      action: "save";
      revision: number;
      item: Omit<DesktopDevKnowledgeItem, "id"> & { id?: string };
    }
  | { action: "delete"; revision: number; id: string };
export interface DesktopDevKnowledgeSelection {
  projectId: string;
  engine: DesktopDevEngineKind;
  model: string;
  revision: number;
  ids: string[];
}

export interface DesktopCreateDevSessionInput {
  references?: DesktopDevSourceReference[];
  attachments?: DesktopDevAttachmentReference[];
  quotes?: DesktopDevQuoteReference[];
  knowledge?: DesktopDevKnowledgeSelection;
  clientRequestId?: string;
  native?: boolean;
  serviceTier?: string;
  workspaceTools?: true;
  browserPreview?: true;
  mcpTool?: Pick<DesktopDevMcpTool, "name" | "revision">;
  title?: string;
  engine?: DesktopDevEngineKind;
  model?: string | null;
  effort?: DesktopDevEffortLevel | null;
  mode?: DesktopDevSessionMode;
  initialPrompt?: string;
  prompt?: string;
}

export interface DesktopSendDevTurnInput {
  segment?: number;
  references?: DesktopDevSourceReference[];
  attachments?: DesktopDevAttachmentReference[];
  quotes?: DesktopDevQuoteReference[];
  knowledge?: DesktopDevKnowledgeSelection;
  clientRequestId?: string;
  expectedSequence?: number;
  native?: boolean;
  serviceTier?: string;
  workspaceTools?: true;
  browserPreview?: true;
  mcpTool?: Pick<DesktopDevMcpTool, "name" | "revision">;
  prompt: string;
  model?: string | null;
  effort?: DesktopDevEffortLevel | null;
  mode?: DesktopDevSessionMode;
}

export interface DesktopDevHistoryEntry {
  externalId: string;
  title: string;
  updatedAt: string | null;
}
export interface DesktopDevHistoryPage {
  items: DesktopDevHistoryEntry[];
  nextCursor: string | null;
  canFork: boolean;
  canLoad: boolean;
}
export interface DesktopDevHistorySource {
  externalId: string;
  cursor?: string;
}
export interface DesktopDevHistoryMessage {
  role: "user" | "assistant";
  text: string;
  turnId: string | null;
}
export interface DesktopDevHistoryPreview {
  entry: DesktopDevHistoryEntry;
  messages: DesktopDevHistoryMessage[];
  revision: string;
  truncated: boolean;
  canFork: boolean;
  canLoad: boolean;
}
export interface DesktopDevHistoryConnect extends DesktopDevHistorySource {
  action: "import" | "fork";
  revision: string;
  clientRequestId: string;
  throughTurnId?: string;
}
export type DesktopDevGoalCommand =
  | {
      action: "schedule";
      revision: number;
      expectedSequence: number;
      delaySeconds: number;
      offline?: boolean;
    }
  | { action: "snapshot" }
  | { action: "clear" | "finish" | "pause"; revision: number }
  | {
      action: "save";
      revision: number;
      objective: string;
      criterion: string;
      maxTurns: number;
      minutes: number;
    };
export type DesktopDevMergeCommand = {
  sourceWorkspaceId: string;
  targetWorkspaceId: string;
  revision: number;
  custom: boolean;
} & ({ action: "preview" } | { action: "merge"; ticket: string });

export interface DesktopDevMerge {
  projectId: string;
  revision: number;
  sourceWorkspaceId: string;
  targetWorkspaceId: string;
  sourceBranch: string;
  targetBranch: string;
  sourceHead: string;
  targetHead: string;
  paths: string[];
  outcome: "current" | "conflict" | "fast-forward" | "merge" | "merged";
  ticket?: string;
  expiresAt?: string;
  commit?: string;
}
export interface DesktopDevTeamMember {
  sessionId: string;
  workspaceId: string;
  engine: DesktopDevEngineKind;
  after?: string;
}
export interface DesktopDevTeam {
  projectId: string;
  revision: number;
  members: DesktopDevTeamMember[];
  maxTurns: number;
  usedTurns: number;
  paused: boolean;
  unavailable: boolean;
}
export type DesktopDevTeamCommand = { custom: boolean } & (
  | { action: "snapshot" }
  | { action: "clear" | "pause" | "resume"; revision: number }
  | { action: "save"; revision: number; maxTurns: number; members: DesktopDevTeamMember[] }
);
export interface DesktopDevTaskQuery {
  page: number;
  pageSize: number;
  scope: "active" | "approval" | "running" | "queue" | "goals" | "complete" | "notice";
  noticeEventId?: string;
  goals: boolean;
  custom: boolean;
}

export interface DesktopDevTask {
  noticeSequence?: number;
  projectId: string;
  workspaceId: string;
  sessionId: string;
  projectName: string;
  workspaceName: string;
  title: string;
  engine: DesktopDevEngineKind;
  status: DesktopDevSessionStatus;
  queued: number;
  paused: boolean;
  goal: {
    status: Exclude<DesktopDevGoal["status"], "empty">;
    usedTurns: number;
    maxTurns: number;
    deadline: string | null;
  } | null;
}

export interface DesktopDevTaskPage {
  total: number;
  items: DesktopDevTask[];
}

export interface DesktopDevGoal {
  offline?: boolean;
  scheduledFor?: string | null;
  sessionId: string;
  revision: number;
  latestSequence: number;
  objective: string | null;
  criterion: string | null;
  maxTurns: number;
  usedTurns: number;
  minutes: number;
  deadline: string | null;
  status:
    | "empty"
    | "scheduled"
    | "due"
    | "missed"
    | "ready"
    | "running"
    | "approval"
    | "paused"
    | "review"
    | "blocked"
    | "changed"
    | "limit"
    | "expired"
    | "complete"
    | "next"
    | "failed";
}

export interface DesktopDevQueuedTurn {
  references?: DesktopDevSourceReference[];
  attachments?: DesktopDevAttachmentReference[];
  quotes?: DesktopDevQuoteReference[];
  knowledge?: DesktopDevKnowledgeSelection;
  clientRequestId: string;
  prompt: string;
  native: boolean;
  model: string | null;
  effort: DesktopDevEffortLevel;
  mode: DesktopDevSessionMode;
  serviceTier: string | null;
  workspaceTools?: boolean;
}

export interface DesktopDevTurnQueue {
  revision: number;
  paused: boolean;
  status: DesktopDevSessionStatus;
  latestSequence: number;
  items: DesktopDevQueuedTurn[];
}

export type DesktopDevQueueCommand =
  | { action: "snapshot" }
  | {
      action: "enqueue";
      revision: number;
      turn: DesktopSendDevTurnInput & { clientRequestId: string; native: boolean };
    }
  | { action: "pause"; revision: number }
  | { action: "resume"; revision: number; expectedSequence: number }
  | { action: "up" | "down" | "cancel"; revision: number; clientRequestId: string };

export interface DesktopDevSessionEventsResult {
  sessionId: string;
  status?: DesktopDevSessionStatus;
  pendingApproval?: DesktopDevPendingApproval | null;
  items: DesktopDevSessionEvent[];
  events: DesktopDevSessionEvent[];
  latestSequence: number;
  nextSeq: number;
}

export interface DesktopDevSessionStreamEvent {
  streamId: string;
  sessionId: string;
  type: "event" | "done" | "error";
  event?: DesktopDevSessionEvent;
  status?: DesktopDevSessionStatus;
  error?: string;
}

export interface DesktopDevMaintenanceSettings {
  goalScheduleEnabled: boolean;
  goalScheduleIntervalSeconds: number;
  attachmentCleanupEnabled: boolean;
  attachmentCleanupIntervalSeconds: number;
  partitionsEnabled: boolean;
  deliveryHistoryRetentionDays: number;
  partitionScheduleKind: "interval" | "cron";
  partitionIntervalSeconds: number;
  partitionCronExpression: string | null;
  timeZoneId: string;
  revision: string;
  updatedAtUtc: string;
  goalNextRunAt?: string | null;
  goalLastStatus?: string | null;
  attachmentNextRunAt?: string | null;
  attachmentLastStatus?: string | null;
  partitionNextRunAt?: string | null;
  partitionLastStatus?: string | null;
  synced?: boolean;
}

export interface DesktopDevMaintenanceSettingsUpdate {
  goalScheduleEnabled: boolean;
  goalScheduleIntervalSeconds: number;
  attachmentCleanupEnabled: boolean;
  attachmentCleanupIntervalSeconds: number;
  partitionsEnabled: boolean;
  deliveryHistoryRetentionDays: number;
  partitionScheduleKind: "interval" | "cron";
  partitionIntervalSeconds: number;
  partitionCronExpression: string | null;
  timeZoneId: string;
  revision?: string | null;
}

export interface DesktopDevWorkbench {
  maintenanceSettings(): Promise<DesktopDevMaintenanceSettings>;
  updateMaintenanceSettings(
    input: DesktopDevMaintenanceSettingsUpdate,
  ): Promise<DesktopDevMaintenanceSettings>;
  engines(options?: DesktopDevEngineQueryOptions): Promise<DesktopDevEnginesResult>;
  listWorkflows(sessionId: string): Promise<string[]>;
  previewWorkflow(sessionId: string, name: string): Promise<DesktopDevWorkflow>;
  runWorkflowStep(sessionId: string, input: DesktopDevWorkflowStep): Promise<DesktopDevSession>;
  changeExtension(
    workspaceId: string,
    engine: "agy" | "codex",
    kind: "mcp" | "plugin" | "hook",
    name: string,
    enabled: boolean,
    reviewId: string | null,
  ): Promise<string | null>;
  extensionLifecycle(
    workspaceId: string,
    engine: "agy" | "codex",
    kind: "mcp" | "plugin",
    name: string,
    operation: "install" | "remove",
    reviewId: string | null,
  ): Promise<string | null>;
  extensions(
    workspaceId: string,
    engine: "agy" | "codex",
    kind: "mcp" | "plugin" | "hook",
  ): Promise<DesktopDevExtensionCatalog>;
  mcpTools(workspaceId: string): Promise<DesktopDevMcpTool[]>;
  approveDocument(
    sessionId: string,
    approvalId: string,
    document: { workspaceId: string; model: string } & (
      | { withhold: true; reference?: never }
      | { withhold: false; reference: DesktopDevAttachmentReference }
    ),
  ): Promise<DesktopDevSession>;
  approveKnowledge(
    sessionId: string,
    approvalId: string,
    knowledge: Omit<DesktopDevKnowledgeSelection, "engine">,
  ): Promise<DesktopDevSession>;
  approveMcp(sessionId: string, approvalId: string): Promise<DesktopDevSession>;
  discoverEngine(
    workspaceId: string,
    engine: DesktopDevEngineKind,
    options?: DesktopDevEngineQueryOptions,
  ): Promise<DesktopDevEngineCatalog>;
  projects(): Promise<DesktopDevProject[]>;
  createProject(input: DesktopCreateDevProjectInput): Promise<DesktopDevProject>;
  updateProject(id: string, input: DesktopUpdateDevProjectInput): Promise<DesktopDevProject>;
  deleteProject(id: string): Promise<{ deleted: boolean; id?: string }>;
  workspaces(projectId: string): Promise<DesktopDevWorkspace[]>;
  previewIsolatedAgent(
    workspaceId: string,
    input: DesktopDevIsolatedInput,
  ): Promise<DesktopDevIsolatedPreview>;
  runIsolatedAgent(
    workspaceId: string,
    input: DesktopDevIsolatedInput,
    revision: string,
  ): Promise<DesktopDevIsolatedResult>;
  cancelIsolatedAgent(workspaceId: string, runId: string): Promise<void>;
  workspaceContainer(
    projectId: string,
    workspaceId: string,
    expectedRoot: string,
  ): Promise<DesktopDevContainer>;
  containerTerminal(
    projectId: string,
    workspaceId: string,
    expectedRoot: string,
    revision: string,
    cols: number,
    rows: number,
  ): Promise<{ wsUrl: string }>;
  workspaceTerminal(
    projectId: string,
    workspaceId: string,
    expectedRoot: string,
    cols: number,
    rows: number,
  ): Promise<{ wsUrl: string }>;
  createWorkspace(
    projectId: string,
    input: DesktopCreateDevWorkspaceInput,
  ): Promise<DesktopDevWorkspace>;
  deleteWorkspace(workspaceId: string): Promise<{ deleted: boolean; id?: string }>;
  gitStatus(workspaceId: string): Promise<DesktopDevGitStatus>;
  gitDiff(workspaceId: string, query?: DesktopDevGitDiffQuery): Promise<DesktopDevGitDiff>;
  gitStage(workspaceId: string, input: DesktopDevGitStageInput): Promise<DesktopDevGitStatus>;
  gitDiscard(workspaceId: string, input: DesktopDevGitDiscardInput): Promise<DesktopDevGitStatus>;
  gitCommit(
    workspaceId: string,
    input: DesktopDevGitCommitInput,
  ): Promise<DesktopDevGitCommitResult>;
  draftGitCommitMessage(
    workspaceId: string,
    input: DesktopDevGitCommitMessageInput,
  ): Promise<DesktopDevGitCommitMessageResult>;
  listSshKeys(): Promise<DesktopDevSshKeyList>;
  generateSshKey(input: DesktopGenerateDevSshKeyInput): Promise<DesktopDevSshKeyItem>;
  gitLog(workspaceId: string, limit?: number): Promise<DesktopDevGitLogResult>;
  gitCommitDetail(workspaceId: string, commitHash: string): Promise<DesktopDevGitCommitDetail>;
  gitCompare(
    workspaceId: string,
    baseRef: string,
    targetRef: string,
    limit?: number,
  ): Promise<DesktopDevGitCompareResult>;
  gitBranches(workspaceId: string): Promise<DesktopDevGitBranchList>;
  gitCheckout(workspaceId: string, input: DesktopDevGitCheckoutInput): Promise<DesktopDevGitStatus>;
  gitDeleteBranch(
    workspaceId: string,
    input: DesktopDevGitDeleteBranchInput,
  ): Promise<DesktopDevGitBranchOperationResult>;
  gitRenameBranch(
    workspaceId: string,
    input: DesktopDevGitRenameBranchInput,
  ): Promise<DesktopDevGitBranchOperationResult>;
  gitMergeBranch(
    workspaceId: string,
    input: DesktopDevGitMergeInput,
  ): Promise<DesktopDevGitBranchOperationResult>;
  gitRebaseBranch(
    workspaceId: string,
    input: DesktopDevGitRebaseInput,
  ): Promise<DesktopDevGitBranchOperationResult>;
  gitCherryPick(
    workspaceId: string,
    input: DesktopDevGitCherryPickInput,
  ): Promise<DesktopDevGitBranchOperationResult>;
  gitRemotes(projectId: string): Promise<DesktopDevGitRemoteList>;
  gitSaveRemote(
    projectId: string,
    input: DesktopSaveDevGitRemoteInput,
  ): Promise<DesktopDevGitRemoteList>;
  gitRemoveRemote(projectId: string, remoteName: string): Promise<DesktopDevGitRemoteList>;
  testGitConnection(
    projectId: string,
    input?: DesktopTestDevGitConnectionInput,
  ): Promise<DesktopDevGitConnectionTestResult>;
  gitFetch(workspaceId: string, input?: DesktopDevGitFetchInput): Promise<DesktopDevGitSyncResult>;
  gitPull(workspaceId: string, input?: DesktopDevGitPullInput): Promise<DesktopDevGitSyncResult>;
  gitPush(workspaceId: string, input?: DesktopDevGitPushInput): Promise<DesktopDevGitSyncResult>;
  gitCheckpoints(workspaceId: string): Promise<DesktopDevCheckpoint[]>;
  createCheckpoint(
    workspaceId: string,
    label: string,
    paths: string[],
  ): Promise<DesktopDevCheckpoint[]>;
  previewCheckpoint(workspaceId: string, id: string): Promise<DesktopDevCheckpointPreview>;
  restoreCheckpoint(
    workspaceId: string,
    id: string,
    revision: string,
    scope: DesktopDevRestoreScope,
  ): Promise<DesktopDevCheckpoint[]>;
  deleteCheckpoint(workspaceId: string, groupId: string): Promise<DesktopDevCheckpoint[]>;
  gitStashes(workspaceId: string): Promise<DesktopDevGitStashList>;
  gitStashPush(
    workspaceId: string,
    input?: DesktopDevGitStashPushInput,
  ): Promise<DesktopDevGitStashList>;
  gitStashApply(
    workspaceId: string,
    input: DesktopDevGitStashApplyInput,
  ): Promise<DesktopDevGitStashList>;
  gitStashDrop(
    workspaceId: string,
    input: DesktopDevGitStashDropInput,
  ): Promise<DesktopDevGitStashList>;
  sessions(workspaceId: string): Promise<DesktopDevSession[]>;
  createSession(
    workspaceId: string,
    input?: DesktopCreateDevSessionInput,
  ): Promise<DesktopDevSession>;
  organizeSession(sessionId: string, change: DesktopDevSessionChange): Promise<DesktopDevSession>;
  searchMessages(
    workspaceId: string,
    query: string,
    beforeSessionId?: string,
  ): Promise<DesktopDevSessionMatches>;
  listAttachments(workspaceId: string): Promise<DesktopDevAttachment[]>;
  beginAttachment(
    workspaceId: string,
    input: DesktopDevAttachmentBegin,
  ): Promise<DesktopDevAttachment>;
  uploadAttachmentPart(
    workspaceId: string,
    attachmentId: string,
    index: number,
    content: string,
  ): Promise<DesktopDevAttachment>;
  completeAttachment(workspaceId: string, attachmentId: string): Promise<DesktopDevAttachment>;
  downloadAttachmentPart(
    workspaceId: string,
    attachmentId: string,
    index: number,
  ): Promise<DesktopDevAttachmentPart>;
  cancelAttachment(workspaceId: string, attachmentId: string): Promise<void>;
  inspectAttachment(workspaceId: string, attachmentId: string): Promise<DesktopDevAttachmentIndex>;
  previewAttachment(
    workspaceId: string,
    target: DesktopDevAttachmentTarget,
  ): Promise<DesktopDevAttachmentPreview>;
  createReview(input: {
    source: DesktopDevReviewSource;
    requestId: string;
    first: number;
    last: number;
    excerpt: string;
    comment: string;
    recipientAccountId?: string;
    minutes?: 15 | 60 | 1440;
  }): Promise<DesktopDevReview>;
  listReviews(
    direction: DesktopDevShareDirection,
    query: { source?: DesktopDevReviewSource; beforeReviewId?: string },
  ): Promise<{ items: DesktopDevReview[]; beforeReviewId: string | null }>;
  reviewThread(
    direction: DesktopDevShareDirection,
    reviewId: string,
    input: {
      action: "open" | "reply" | "resolve" | "reopen" | "revoke";
      revision: number;
      comment?: string;
    },
  ): Promise<DesktopDevReviewThread>;
  createShare(input: DesktopDevShareRequest): Promise<DesktopDevShare>;
  listShares(
    direction: DesktopDevShareDirection,
    beforeShareId?: string,
  ): Promise<DesktopDevSharePage>;
  viewShare(direction: DesktopDevShareDirection, shareId: string): Promise<DesktopDevShareExcerpt>;
  revokeShare(shareId: string): Promise<DesktopDevShare>;
  previewQuote(workspaceId: string, target: DesktopDevQuoteTarget): Promise<DesktopDevQuotePreview>;
  sourceCandidates(
    workspaceId: string,
    query: string,
    changedOnly: boolean,
  ): Promise<DesktopDevSourcePage>;
  inspectWorkspaceFile(
    workspaceId: string,
    path: string,
    openRevision?: string,
  ): Promise<DesktopDevWorkspaceFile>;
  downloadWorkspacePart(
    workspaceId: string,
    path: string,
    index: number,
    sha256: string,
  ): Promise<DesktopDevAttachmentPart>;
  previewSource(
    workspaceId: string,
    target: DesktopDevSourceTarget,
  ): Promise<DesktopDevSourcePreview>;
  nativeHistory(
    workspaceId: string,
    engine: DesktopDevEngineKind,
    cursor?: string,
  ): Promise<DesktopDevHistoryPage>;
  previewHistory(
    workspaceId: string,
    engine: DesktopDevEngineKind,
    source: DesktopDevHistorySource,
  ): Promise<DesktopDevHistoryPreview>;
  connectHistory(
    workspaceId: string,
    engine: DesktopDevEngineKind,
    input: DesktopDevHistoryConnect,
  ): Promise<DesktopDevSession>;
  compactSession(
    sessionId: string,
    clientRequestId: string,
    expectedSequence: number,
  ): Promise<DesktopDevSession>;
  sessionDetail(sessionId: string): Promise<DesktopDevSessionDetail>;
  handoffSession(
    sessionId: string,
    input: {
      sourceEngine: DesktopDevEngineKind;
      engine: DesktopDevEngineKind;
      model: string;
      effort?: DesktopDevEffortLevel;
      prompt: string;
      reference: DesktopDevQuoteReference;
      clientRequestId: string;
      expectedSequence: number;
    },
  ): Promise<DesktopDevSession>;
  sendTurn(sessionId: string, input: DesktopSendDevTurnInput): Promise<DesktopDevSession>;
  mergeTeam(projectId: string, command: DesktopDevMergeCommand): Promise<DesktopDevMerge>;
  projectTeam(projectId: string, command: DesktopDevTeamCommand): Promise<DesktopDevTeam>;
  taskCenter(query: DesktopDevTaskQuery): Promise<DesktopDevTaskPage>;
  sessionGoal(sessionId: string, command: DesktopDevGoalCommand): Promise<DesktopDevGoal>;
  advanceGoal(
    sessionId: string,
    clientRequestId: string,
    goalRevision: number,
    expectedSequence: number,
    automatic: boolean,
    teamRevision?: number,
  ): Promise<DesktopDevSession>;
  turnQueue(sessionId: string, command: DesktopDevQueueCommand): Promise<DesktopDevTurnQueue>;
  dispatchQueuedTurn(
    sessionId: string,
    clientRequestId: string,
    queueRevision: number,
    expectedSequence: number,
  ): Promise<DesktopDevSession>;
  answerInput(sessionId: string, inputId: string, answers: string[][]): Promise<DesktopDevSession>;
  steerTurn(
    sessionId: string,
    turnId: string,
    clientRequestId: string,
    prompt: string,
  ): Promise<DesktopDevSession>;
  interruptSession(sessionId: string): Promise<DesktopDevSession>;
  previewTask(
    sessionId: string,
    approvalId: string,
  ): Promise<{
    revision: string;
    command: string;
    files: string[];
    bytes: number;
    exitCode: number | null;
    output: string | null;
  }>;
  previewEdit(
    sessionId: string,
    approvalId: string,
  ): Promise<{
    path: string;
    startLine: number;
    endLine: number;
    before: string;
    after: string;
    revision: string;
  }>;
  forge(workspaceId: string, query: DesktopDevForgeQuery): Promise<DesktopDevForgePage>;
  writeForge(workspaceId: string, command: DesktopDevForgeWrite): Promise<DesktopDevForgeResult>;
  projectKnowledge(
    workspaceId: string,
    projectId: string,
    command: DesktopDevKnowledgeCommand,
  ): Promise<DesktopDevKnowledgeSnapshot>;
  liveSessionBrowser(
    sessionId: string,
    workspaceId: string,
    approvalId: string,
    command: DesktopDevLiveCommand,
  ): Promise<DesktopDevLiveResult>;
  liveBrowser(
    workspaceId: string,
    clientRequestId: string,
    command: DesktopDevLiveCommand,
  ): Promise<DesktopDevLiveResult>;
  runBrowser(
    workspaceId: string,
    clientRequestId: string,
    plan: DesktopDevBrowserPlan,
  ): Promise<DesktopDevBrowserReport>;
  approveBrowser(
    sessionId: string,
    approvalId: string,
    plan: DesktopDevBrowserPlan,
  ): Promise<{ session: DesktopDevSession; report: DesktopDevBrowserReport }>;
  approveAction(
    sessionId: string,
    approvalId: string,
    approved: boolean,
    reason?: string,
    editRevision?: string,
    task?: { revision: string; shareOutput: boolean },
  ): Promise<DesktopDevSession>;
  sessionEvents(sessionId: string, afterSeq?: number): Promise<DesktopDevSessionEventsResult>;
  streamSession(
    sessionId: string,
    afterSeq?: number,
    streamId?: string,
  ): Promise<{ streamId: string }>;
  stopSessionStream(streamId: string): Promise<void>;
}

export type DesktopDevWorkbenchMethod = `devWorkbench.${keyof DesktopDevWorkbench}`;
