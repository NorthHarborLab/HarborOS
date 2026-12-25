import {
  isDevExtensionBindingName,
  isDevIsolatedInput,
  isEntityId,
  type DesktopCreateDevProjectInput,
  type DesktopCreateDevSessionInput,
  type DesktopCreateDevWorkspaceInput,
  type DesktopDevForgeQuery,
  type DesktopDevForgeWrite,
  type DesktopDevForgeIntent,
  type DesktopDevKnowledgeCommand,
  type DesktopDevKnowledgeSelection,
  type DesktopDevLiveCommand,
  type DesktopDevBrowserPlan,
  type DesktopDevBrowserStep,
  type DesktopDevEffortLevel,
  type DesktopDevEngineKind,
  type DesktopDevGitAuthMode,
  type DesktopDevGitCheckoutInput,
  type DesktopDevGitCherryPickAction,
  type DesktopDevGitCherryPickInput,
  type DesktopDevGitCommitInput,
  type DesktopDevGitCommitMessageInput,
  type DesktopDevGitDeleteBranchInput,
  type DesktopDevGitDiffQuery,
  type DesktopDevGitDiscardInput,
  type DesktopDevGitFetchInput,
  type DesktopDevGitMergeInput,
  type DesktopDevGitMergeMode,
  type DesktopDevGitPullInput,
  type DesktopDevGitPushInput,
  type DesktopDevGitRebaseAction,
  type DesktopDevGitRebaseInput,
  type DesktopDevGitRenameBranchInput,
  type DesktopDevGitStageInput,
  type DesktopDevGitStashApplyInput,
  type DesktopDevGitStashDropInput,
  type DesktopDevGitStashPushInput,
  type DesktopDevSessionMode,
  type DesktopDevWorkbench,
  type DesktopDevWorkbenchMethod,
  type DesktopGenerateDevSshKeyInput,
  type DesktopSaveDevGitRemoteInput,
  type DesktopDevMergeCommand,
  type DesktopDevTeamCommand,
  type DesktopDevGoalCommand,
  type DesktopDevQueueCommand,
  type DesktopDevAttachmentTarget,
  type DesktopDevAttachmentReference,
  type DesktopDevQuoteTarget,
  type DesktopDevQuoteReference,
  type DesktopDevSourceTarget,
  type DesktopDevSourceReference,
  type DesktopSendDevTurnInput,
  type DesktopTestDevGitConnectionInput,
  type DesktopUpdateDevProjectInput,
} from "@desktop/contracts";

const validEngines = new Set<DesktopDevEngineKind>(["agy", "codex"]);
const validEfforts = new Set<DesktopDevEffortLevel>([
  "low",
  "medium",
  "high",
  "xhigh",
  "max",
  "ultra",
  "persistent",
  "none",
]);
const validModes = new Set<DesktopDevSessionMode>(["plan", "accept-edits", "auto", "default"]);
const validGitAuthModes = new Set<DesktopDevGitAuthMode>([
  "default",
  "local-ssh-key",
  "secret-ssh-key",
  "secret-https-token",
]);
const tokenIdPattern = /^[A-Za-z0-9][A-Za-z0-9_.:-]{0,127}$/;
const sshKeyNamePattern = /^[A-Za-z0-9_-]{1,40}$/;
const sshKeyFilePattern = /^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$/;
const remoteNamePattern = /^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$/;
const commitHashPattern = /^[0-9a-fA-F]{4,64}$/;

function invalid(): Error {
  return Object.assign(new Error("研发工作台请求参数无效"), {
    code: "INVALID_ARGUMENT",
    status: 400,
  });
}

function record(value: unknown): Record<string, unknown> {
  if (value === undefined) return {};
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}

function exact(source: Record<string, unknown>, allowed: readonly string[]): void {
  if (Object.keys(source).some((key) => !allowed.includes(key))) throw invalid();
}

function integer(value: unknown, minimum: number, maximum: number): number {
  if (!Number.isSafeInteger(value) || (value as number) < minimum || (value as number) > maximum)
    throw invalid();
  return value as number;
}

function entityId(value: unknown): string {
  if (!isEntityId(value)) throw invalid();
  return value;
}

function requiredText(value: unknown, maxLength: number): string {
  if (
    typeof value !== "string" ||
    !value.trim() ||
    value.length > maxLength ||
    value.includes("\0")
  )
    throw invalid();
  return value.trim();
}

function optionalNullableText(value: unknown, maxLength: number): string | null | undefined {
  if (value === undefined) return undefined;
  if (value === null) return null;
  if (typeof value !== "string" || value.length > maxLength || value.includes("\0"))
    throw invalid();
  return value;
}

function parseProjectDefaults(source: Record<string, unknown>): {
  defaultEngine?: DesktopDevEngineKind;
  defaultModel?: string | null;
  defaultEffort?: DesktopDevEffortLevel;
  defaultMode?: DesktopDevSessionMode;
  apiKeySecretReference?: string | null;
  gitAuthMode?: DesktopDevGitAuthMode;
  gitSshKeyName?: string | null;
  gitSecretReference?: string | null;
} {
  const result: {
    defaultEngine?: DesktopDevEngineKind;
    defaultModel?: string | null;
    defaultEffort?: DesktopDevEffortLevel;
    defaultMode?: DesktopDevSessionMode;
    apiKeySecretReference?: string | null;
    gitAuthMode?: DesktopDevGitAuthMode;
    gitSshKeyName?: string | null;
    gitSecretReference?: string | null;
  } = {};
  if (source.defaultEngine !== undefined) {
    if (
      typeof source.defaultEngine !== "string" ||
      !validEngines.has(source.defaultEngine as DesktopDevEngineKind)
    )
      throw invalid();
    result.defaultEngine = source.defaultEngine as DesktopDevEngineKind;
  }
  const defaultModel = optionalNullableText(source.defaultModel, 128);
  if (defaultModel !== undefined) result.defaultModel = defaultModel;
  if (source.defaultEffort !== undefined) {
    if (
      typeof source.defaultEffort !== "string" ||
      !validEfforts.has(source.defaultEffort as DesktopDevEffortLevel)
    )
      throw invalid();
    result.defaultEffort = source.defaultEffort as DesktopDevEffortLevel;
  }
  if (source.defaultMode !== undefined) {
    if (
      typeof source.defaultMode !== "string" ||
      !validModes.has(source.defaultMode as DesktopDevSessionMode)
    )
      throw invalid();
    result.defaultMode = source.defaultMode as DesktopDevSessionMode;
  }
  const secretRef = optionalNullableText(source.apiKeySecretReference, 4096);
  if (secretRef !== undefined) result.apiKeySecretReference = secretRef;
  if (source.gitAuthMode !== undefined) {
    if (
      typeof source.gitAuthMode !== "string" ||
      !validGitAuthModes.has(source.gitAuthMode as DesktopDevGitAuthMode)
    )
      throw invalid();
    result.gitAuthMode = source.gitAuthMode as DesktopDevGitAuthMode;
  }
  if (source.gitSshKeyName !== undefined) {
    if (source.gitSshKeyName === null || source.gitSshKeyName === "") {
      result.gitSshKeyName = null;
    } else if (
      typeof source.gitSshKeyName === "string" &&
      sshKeyFilePattern.test(source.gitSshKeyName) &&
      !source.gitSshKeyName.includes("..")
    ) {
      result.gitSshKeyName = source.gitSshKeyName;
    } else {
      throw invalid();
    }
  }
  const gitSecretRef = optionalNullableText(source.gitSecretReference, 512);
  if (gitSecretRef !== undefined) result.gitSecretReference = gitSecretRef;
  return result;
}

function parseCreateProjectInput(value: unknown): DesktopCreateDevProjectInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, [
    "name",
    "rootPath",
    "defaultEngine",
    "defaultModel",
    "defaultEffort",
    "defaultMode",
    "apiKeySecretReference",
    "gitAuthMode",
    "gitSshKeyName",
    "gitSecretReference",
  ]);
  const rootPath = requiredText(source.rootPath, 1024);
  if (!rootPath.startsWith("/") || /[\r\n]/.test(rootPath)) throw invalid();
  return {
    name: requiredText(source.name, 120),
    rootPath,
    ...parseProjectDefaults(source),
  };
}

function parseUpdateProjectInput(value: unknown): DesktopUpdateDevProjectInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, [
    "name",
    "rootPath",
    "defaultEngine",
    "defaultModel",
    "defaultEffort",
    "defaultMode",
    "apiKeySecretReference",
    "gitAuthMode",
    "gitSshKeyName",
    "gitSecretReference",
    "version",
  ]);
  const result: DesktopUpdateDevProjectInput = {
    name: requiredText(source.name, 120),
    ...parseProjectDefaults(source),
  };
  if (source.rootPath !== undefined) {
    const rootPath = requiredText(source.rootPath, 1024);
    if (!rootPath.startsWith("/") || /[\r\n]/.test(rootPath)) throw invalid();
    result.rootPath = rootPath;
  }
  if (source.version !== undefined) result.version = integer(source.version, 0, 1_000_000_000);
  return result;
}

function parseCreateWorkspaceInput(value: unknown): DesktopCreateDevWorkspaceInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["name", "branchName", "baseRef"]);
  const branchName = requiredText(source.branchName, 128);
  if (/[\s~^:?*[\\]|(?:\.\.)/.test(branchName) || branchName.startsWith("-")) throw invalid();
  const result: DesktopCreateDevWorkspaceInput = {
    branchName,
  };
  if (source.name !== undefined) {
    result.name = requiredText(source.name, 120);
  }
  if (source.baseRef !== undefined) {
    const baseRef = requiredText(source.baseRef, 128);
    if (/[\s~^:?*[\\]|(?:\.\.)/.test(baseRef) || baseRef.startsWith("-")) throw invalid();
    result.baseRef = baseRef;
  }
  return result;
}

function parseRelativeGitPaths(value: unknown): string[] {
  if (!Array.isArray(value) || value.length === 0 || value.length > 500) throw invalid();
  return value.map((item) => {
    if (
      typeof item !== "string" ||
      !item.trim() ||
      item.length > 1024 ||
      item.startsWith("/") ||
      /[\0\r\n]/.test(item) ||
      item.split("/").includes("..")
    )
      throw invalid();
    return item;
  });
}

function parseGitDiffQuery(value: unknown): DesktopDevGitDiffQuery | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["path", "staged"]);
  const result: DesktopDevGitDiffQuery = {};
  if (source.path !== undefined) {
    const [validPath] = parseRelativeGitPaths([source.path]);
    result.path = validPath;
  }
  if (source.staged !== undefined) {
    if (typeof source.staged !== "boolean") throw invalid();
    result.staged = source.staged;
  }
  return Object.keys(result).length ? result : undefined;
}

function parseGitStageInput(value: unknown): DesktopDevGitStageInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["paths", "all", "unstage"]);
  const result: DesktopDevGitStageInput = {};
  if (source.paths !== undefined) result.paths = parseRelativeGitPaths(source.paths);
  if (source.all !== undefined) {
    if (typeof source.all !== "boolean") throw invalid();
    result.all = source.all;
  }
  if (source.unstage !== undefined) {
    if (typeof source.unstage !== "boolean") throw invalid();
    result.unstage = source.unstage;
  }
  if (!result.all && (!result.paths || result.paths.length === 0)) throw invalid();
  return result;
}

function parseGitDiscardInput(value: unknown): DesktopDevGitDiscardInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["paths", "all", "includeUntracked"]);
  const result: DesktopDevGitDiscardInput = {};
  if (source.paths !== undefined) result.paths = parseRelativeGitPaths(source.paths);
  if (source.all !== undefined) {
    if (typeof source.all !== "boolean") throw invalid();
    result.all = source.all;
  }
  if (source.includeUntracked !== undefined) {
    if (typeof source.includeUntracked !== "boolean") throw invalid();
    result.includeUntracked = source.includeUntracked;
  }
  if (!result.all && (!result.paths || result.paths.length === 0)) throw invalid();
  return result;
}

function parseGitCommitInput(value: unknown): DesktopDevGitCommitInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["message", "stageAll"]);
  const result: DesktopDevGitCommitInput = {
    message: requiredText(source.message, 8_192),
  };
  if (source.stageAll !== undefined) {
    if (typeof source.stageAll !== "boolean") throw invalid();
    result.stageAll = source.stageAll;
  }
  return result;
}

function parseGitCommitMessageInput(value: unknown): DesktopDevGitCommitMessageInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["engine", "model", "prompt"]);
  if (source.engine !== "agy" && source.engine !== "codex" && source.engine !== "custom")
    throw invalid();
  const model = requiredText(source.model, 128);
  if (/[\r\n]/.test(model)) throw invalid();
  return {
    engine: source.engine,
    model,
    prompt: requiredText(source.prompt, 64_000),
  };
}

function parseSafeGitRef(value: unknown): string {
  const ref = requiredText(value, 128);
  if (/[\s~^:?*[\\]|(?:\.\.)/.test(ref) || ref.startsWith("-")) throw invalid();
  return ref;
}

function parseRemoteName(value: unknown): string {
  if (typeof value !== "string" || !remoteNamePattern.test(value) || value.includes("..")) {
    throw invalid();
  }
  return value;
}

function parseOptionalRemoteName(value: unknown): string | null | undefined {
  if (value === undefined) return undefined;
  if (value === null || value === "") return null;
  return parseRemoteName(value);
}

function parseGenerateSshKeyInput(value: unknown): DesktopGenerateDevSshKeyInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["name", "comment"]);
  if (typeof source.name !== "string" || !sshKeyNamePattern.test(source.name)) throw invalid();
  const result: DesktopGenerateDevSshKeyInput = { name: source.name };
  if (source.comment !== undefined) {
    if (source.comment === null) {
      result.comment = null;
    } else if (
      typeof source.comment === "string" &&
      source.comment.length <= 256 &&
      !/[\0\r\n]/.test(source.comment)
    ) {
      result.comment = source.comment;
    } else {
      throw invalid();
    }
  }
  return result;
}

function parseGitCheckoutInput(value: unknown): DesktopDevGitCheckoutInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["branch", "createNew", "startPoint"]);
  const result: DesktopDevGitCheckoutInput = {
    branch: parseSafeGitRef(source.branch),
  };
  if (source.createNew !== undefined) {
    if (typeof source.createNew !== "boolean") throw invalid();
    result.createNew = source.createNew;
  }
  if (source.startPoint !== undefined) {
    result.startPoint =
      source.startPoint === null || source.startPoint === ""
        ? null
        : parseSafeGitRef(source.startPoint);
  }
  return result;
}

function parseSaveRemoteInput(value: unknown): DesktopSaveDevGitRemoteInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["name", "url"]);
  const name = parseRemoteName(source.name);
  const url = requiredText(source.url, 2048);
  if (url.startsWith("-") || /[\s\0\r\n]/.test(url)) throw invalid();
  return { name, url };
}

function parseTestGitConnectionInput(value: unknown): DesktopTestDevGitConnectionInput | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["remoteName"]);
  const remoteName = parseOptionalRemoteName(source.remoteName);
  return remoteName === undefined ? undefined : { remoteName };
}

function parseGitFetchInput(value: unknown): DesktopDevGitFetchInput | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["remoteName", "prune"]);
  const result: DesktopDevGitFetchInput = {};
  const remoteName = parseOptionalRemoteName(source.remoteName);
  if (remoteName !== undefined) result.remoteName = remoteName;
  if (source.prune !== undefined) {
    if (typeof source.prune !== "boolean") throw invalid();
    result.prune = source.prune;
  }
  return Object.keys(result).length ? result : undefined;
}

function parseGitPullInput(value: unknown): DesktopDevGitPullInput | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["remoteName", "rebase"]);
  const result: DesktopDevGitPullInput = {};
  const remoteName = parseOptionalRemoteName(source.remoteName);
  if (remoteName !== undefined) result.remoteName = remoteName;
  if (source.rebase !== undefined) {
    if (typeof source.rebase !== "boolean") throw invalid();
    result.rebase = source.rebase;
  }
  return Object.keys(result).length ? result : undefined;
}

function parseGitPushInput(value: unknown): DesktopDevGitPushInput | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["remoteName", "setUpstream"]);
  const result: DesktopDevGitPushInput = {};
  const remoteName = parseOptionalRemoteName(source.remoteName);
  if (remoteName !== undefined) result.remoteName = remoteName;
  if (source.setUpstream !== undefined) {
    if (typeof source.setUpstream !== "boolean") throw invalid();
    result.setUpstream = source.setUpstream;
  }
  return Object.keys(result).length ? result : undefined;
}

function parseGitStashPushInput(value: unknown): DesktopDevGitStashPushInput | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["message", "includeUntracked"]);
  const result: DesktopDevGitStashPushInput = {};
  if (source.message !== undefined) {
    if (source.message === null) {
      result.message = null;
    } else if (
      typeof source.message === "string" &&
      source.message.length <= 500 &&
      !/[\0\r\n]/.test(source.message)
    ) {
      result.message = source.message;
    } else {
      throw invalid();
    }
  }
  if (source.includeUntracked !== undefined) {
    if (typeof source.includeUntracked !== "boolean") throw invalid();
    result.includeUntracked = source.includeUntracked;
  }
  return Object.keys(result).length ? result : undefined;
}

function parseGitStashApplyInput(value: unknown): DesktopDevGitStashApplyInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["index", "pop"]);
  const result: DesktopDevGitStashApplyInput = {
    index: integer(source.index, 0, 10_000),
  };
  if (source.pop !== undefined) {
    if (typeof source.pop !== "boolean") throw invalid();
    result.pop = source.pop;
  }
  return result;
}

function parseGitStashDropInput(value: unknown): DesktopDevGitStashDropInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["index"]);
  return {
    index: integer(source.index, 0, 10_000),
  };
}

function parseAnswers(value: unknown): string[][] {
  if (!Array.isArray(value) || value.length > 16) throw invalid();
  let size = 0;
  return Array.from(value, (row: unknown) => {
    if (!Array.isArray(row) || !row.length || row.length > 32) throw invalid();
    const entries = Array.from(row, (entry: unknown) => {
      if (typeof entry !== "string" || !entry.trim() || entry.includes("\0") || entry.length > 4096)
        throw invalid();
      size += entry.length;
      if (size > 16384) throw invalid();
      return entry;
    });
    if (new Set(entries).size !== entries.length) throw invalid();
    return entries;
  });
}

function workflowName(value: unknown) {
  if (typeof value !== "string" || !/^[A-Za-z0-9_一-鿿][A-Za-z0-9_一-鿿-]{0,63}$/u.test(value))
    throw invalid();
  return value;
}
function parseRequestId(value: unknown): string {
  if (typeof value !== "string" || !/^[a-f0-9]{32}$/u.test(value)) throw invalid();
  return value;
}

function attachmentDigest(value: unknown) {
  if (typeof value !== "string" || !/^[0-9A-F]{64}$/u.test(value)) throw invalid();
  return value;
}
function requiredSection(value: unknown) {
  if (typeof value !== "string" || !value.trim() || value.length > 512 || value.includes("\0"))
    throw invalid();
  return value;
}
function attachmentTarget(value: unknown, reviewed = false): DesktopDevAttachmentTarget {
  const row = record(value);
  const { kind, section, cells } = row;
  if (
    kind !== "image" &&
    kind !== "text" &&
    kind !== "sheet" &&
    kind !== "word" &&
    kind !== "pdf" &&
    kind !== "archive"
  )
    throw invalid();
  const keys = ["attachmentId", "kind", ...(reviewed ? ["revision"] : [])];
  if (kind === "sheet" || kind === "archive") {
    keys.push("section");
  }
  const attachmentId = entityId(row.attachmentId);
  if (kind === "sheet") {
    exact(row, [...keys, "cells"]);
    if (
      typeof cells !== "string" ||
      !/^[A-Z]{1,3}[1-9]\d{0,6}(?::[A-Z]{1,3}[1-9]\d{0,6})?$/u.test(cells)
    )
      throw invalid();
    return { attachmentId, kind, section: requiredSection(section), cells };
  }
  const target: DesktopDevAttachmentTarget = {
    attachmentId,
    kind,
    ...(kind === "archive" ? { section: requiredSection(section) } : {}),
  };
  exact(row, kind === "image" ? keys : [...keys, "startLine", "endLine"]);
  if (row.startLine === undefined && row.endLine === undefined && kind !== "pdf") return target;
  const startLine = integer(row.startLine, 1, 4194305);
  return { ...target, startLine, endLine: integer(row.endLine, startLine, 4194305) };
}

function attachmentReferences(value: unknown, native?: boolean): DesktopDevAttachmentReference[] {
  if (!native || !Array.isArray(value) || !value.length || value.length > 4) throw invalid();
  return value.map((item: unknown) => ({
    ...attachmentTarget(item, true),
    revision: attachmentDigest(record(item).revision),
  }));
}
function quoteTarget(value: unknown, reviewed = false): DesktopDevQuoteTarget {
  const item = record(value);
  exact(item, [
    "sessionId",
    "startSequence",
    "endSequence",
    "offset",
    "length",
    ...(reviewed ? ["revision"] : []),
  ]);
  const startSequence = integer(item.startSequence, 1, Number.MAX_SAFE_INTEGER);
  return {
    sessionId: entityId(item.sessionId),
    startSequence,
    endSequence: integer(
      item.endSequence,
      startSequence,
      Math.min(Number.MAX_SAFE_INTEGER, startSequence + 8191),
    ),
    offset: integer(item.offset, 0, 1048575),
    length: integer(item.length, 1, 16000),
  };
}
function reviewSource(value: unknown) {
  const r = record(value);
  exact(r, ["sessionId", "startSequence", "endSequence", "ordinal"]);
  const startSequence = integer(r.startSequence, 1, Number.MAX_SAFE_INTEGER);
  return {
    sessionId: entityId(r.sessionId),
    startSequence,
    endSequence: integer(
      r.endSequence,
      startSequence,
      Math.min(Number.MAX_SAFE_INTEGER, startSequence + 8191),
    ),
    ordinal: integer(r.ordinal, 1, 4096),
  };
}
function quoteReferences(value: unknown, native?: boolean): DesktopDevQuoteReference[] {
  if (!native || !Array.isArray(value) || !value.length || value.length > 4) throw invalid();
  return value.map((item: unknown) => {
    const target = quoteTarget(item, true);
    const revision = record(item).revision;
    if (typeof revision !== "string" || !/^[A-F0-9]{64}$/u.test(revision)) throw invalid();
    return { ...target, revision };
  });
}
function sourceTarget(value: unknown, withRevision = false): DesktopDevSourceTarget {
  const row = record(value);
  exact(row, ["path", "kind", "startLine", "endLine", ...(withRevision ? ["revision"] : [])]);
  const path = requiredText(row.path, 1024);
  const { kind } = row;
  if (
    path !== row.path ||
    path.includes("\\") ||
    path.startsWith("-") ||
    path.includes(":") ||
    path
      .split("/")
      .some((part) => !part || part === "." || part === ".." || part.toLowerCase() === ".git") ||
    (kind !== "file" && kind !== "directory")
  )
    throw invalid();
  if (row.startLine === undefined && row.endLine === undefined) return { path, kind };
  if (kind !== "file") throw invalid();
  const startLine = integer(row.startLine, 1, 2000000);
  const endLine = integer(row.endLine, startLine, 2000000);
  return { path, kind, startLine, endLine };
}

function sourceReferences(value: unknown, native?: boolean): DesktopDevSourceReference[] {
  if (!native || !Array.isArray(value) || !value.length || value.length > 8) throw invalid();
  return value.map((item: unknown) => {
    const target = sourceTarget(item, true);
    const { revision } = record(item);
    if (typeof revision !== "string" || !/^[A-F0-9]{64}$/.test(revision)) throw invalid();
    return { ...target, revision };
  });
}

function liveCommand(value: unknown): DesktopDevLiveCommand {
  const source = record(value);
  const { kind } = source;
  if (kind === "start") {
    exact(source, ["kind", "plan"]);
    const plan = browserPlan(source.plan);
    if (!plan.screenshot) throw invalid();
    return { kind, plan };
  }
  const base = {
    controlId: parseRequestId(source.controlId),
    sequence: integer(source.sequence, 1, 600),
  };
  const fields = ["kind", "controlId", "sequence"];
  switch (kind) {
    case "click":
      exact(source, [...fields, "x", "y"]);
      return { ...base, kind, x: integer(source.x, 0, 1279), y: integer(source.y, 0, 799) };
    case "fill":
      exact(source, [...fields, "text"]);
      if (typeof source.text !== "string" || source.text.length > 1024) throw invalid();
      return { ...base, kind, text: source.text };
    case "finish":
      exact(source, [...fields, "total", "download"]);
      if (typeof source.download !== "boolean") throw invalid();
      return { ...base, kind, total: integer(source.total, 0, 24), download: source.download };
    case "frame":
    case "pause":
    case "resume":
    case "next":
    case "up":
    case "down":
    case "stop":
      exact(source, fields);
      return { ...base, kind };
    default:
      throw invalid();
  }
}
function browserPlan(value: unknown): DesktopDevBrowserPlan {
  const source = record(value);
  exact(source, ["port", "path", "steps", "postPaths", "screenshot"]);
  const port = integer(source.port, 1, 65535);
  const { path, steps, postPaths, screenshot } = source;
  if (
    [8080, 8081, 8082].includes(port) ||
    typeof path !== "string" ||
    path.length > 1024 ||
    !path.startsWith("/") ||
    path.startsWith("//") ||
    path.trim() !== path ||
    /[\0\r\n\\#]/.test(path) ||
    /^\/__harbor_preview/i.test(path) ||
    !Array.isArray(steps) ||
    steps.length > 24 ||
    !Array.isArray(postPaths) ||
    postPaths.length > 8 ||
    typeof screenshot !== "boolean"
  )
    throw invalid();
  const writes = postPaths.map((path: unknown) => {
    if (
      typeof path !== "string" ||
      !/^\/[a-zA-Z0-9_./-]{0,511}$/.test(path) ||
      path.includes("//") ||
      /^\/__harbor_preview/i.test(path) ||
      path.split("/").some((part) => part === "." || part === "..")
    )
      throw invalid();
    return path;
  });
  if (new Set(writes).size !== writes.length) throw invalid();
  let download = false;
  let size = 0;
  const parsed = steps.map((value: unknown): DesktopDevBrowserStep => {
    const step = record(value);
    const { kind, target } = step;
    if (
      typeof target !== "string" ||
      target.length > 128 ||
      !/^(?:[.#]?[a-zA-Z_][a-zA-Z0-9_-]*|\[data-testid=[a-zA-Z_][a-zA-Z0-9_-]*\])$/.test(target)
    )
      throw invalid();
    if (kind === "visible" || kind === "click" || kind === "download") {
      exact(step, ["kind", "target"]);
      if (kind === "download") {
        if (download) throw invalid();
        download = true;
      }
      return { kind, target };
    }
    if (typeof step.value !== "string") throw invalid();
    if (kind === "expect" || kind === "fill") {
      exact(step, ["kind", "target", "value"]);
      if (step.value.length > 4096) throw invalid();
      return { kind, target, value: step.value };
    }
    if (kind !== "upload") throw invalid();
    exact(step, ["kind", "target", "value", "fileName"]);
    size += step.value.length;
    if (
      size > 2097152 ||
      typeof step.fileName !== "string" ||
      !/^[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,127}$/.test(step.fileName) ||
      step.value.length > 1398104 ||
      !/^[a-zA-Z0-9+/]*={0,2}$/.test(step.value) ||
      step.value.length % 4 !== 0 ||
      atob(step.value).length > 1048576
    )
      throw invalid();
    return { kind, target, value: step.value, fileName: step.fileName };
  });
  const plan = { port, path, steps: parsed, postPaths: writes, screenshot };
  if (new TextEncoder().encode(JSON.stringify(plan)).length > 2097152) throw invalid();
  return plan;
}

function mergeCommand(value: unknown): DesktopDevMergeCommand {
  const r = record(value);
  const base = ["action", "revision", "sourceWorkspaceId", "targetWorkspaceId", "custom"];
  const { custom, action } = r;
  if (typeof custom !== "boolean" || (action !== "preview" && action !== "merge")) throw invalid();
  exact(r, action === "merge" ? [...base, "ticket"] : base);
  const sourceWorkspaceId = entityId(r.sourceWorkspaceId);
  const targetWorkspaceId = entityId(r.targetWorkspaceId);
  if (sourceWorkspaceId === targetWorkspaceId) throw invalid();
  const pair = {
    revision: integer(r.revision, 1, 2147483646),
    sourceWorkspaceId,
    targetWorkspaceId,
    custom,
  };
  return action === "merge" ? { ...pair, action, ticket: entityId(r.ticket) } : { ...pair, action };
}

function teamCommand(value: unknown): DesktopDevTeamCommand {
  const r = record(value);
  const { action, custom } = r;
  if (typeof custom !== "boolean") throw invalid();
  if (action === "snapshot") {
    exact(r, ["action", "custom"]);
    return { action, custom };
  }
  const revision = integer(r.revision, 0, 2147483647);
  if (action === "pause" || action === "resume" || action === "clear") {
    exact(r, ["action", "custom", "revision"]);
    return { action, custom, revision };
  }
  exact(r, ["action", "custom", "revision", "members", "maxTurns"]);
  if (
    action !== "save" ||
    !Array.isArray(r.members) ||
    r.members.length < 1 ||
    r.members.length > 4
  )
    throw invalid();
  const seen = new Set<string>();
  const spaces = new Set<string>();
  return {
    action,
    custom,
    revision,
    maxTurns: integer(r.maxTurns, 1, 32),
    members: r.members.map((item) => {
      const slot = record(item);
      exact(slot, ["sessionId", "workspaceId", "engine", "after"]);
      const sessionId = entityId(slot.sessionId);
      const workspaceId = entityId(slot.workspaceId);
      const engine = slot.engine;
      const after = slot.after === undefined ? undefined : entityId(slot.after);
      if (
        seen.has(sessionId) ||
        spaces.has(workspaceId) ||
        (after && !seen.has(after)) ||
        (engine !== "agy" && engine !== "codex" && !(engine === "custom" && custom))
      )
        throw invalid();
      seen.add(sessionId);
      spaces.add(workspaceId);
      return { sessionId, workspaceId, engine, ...(after ? { after } : {}) };
    }),
  };
}
function goalCommand(value: unknown): DesktopDevGoalCommand {
  const r = record(value);
  const { action } = r;
  if (action === "snapshot") {
    exact(r, ["action"]);
    return { action };
  }
  const revision = integer(r.revision, 0, 2147483647);
  if (action === "schedule") {
    exact(r, ["action", "revision", "delaySeconds", "expectedSequence", "offline"]);
    if (!revision || (r.offline !== undefined && typeof r.offline !== "boolean")) throw invalid();
    return {
      action,
      revision,
      ...(r.offline === true ? { offline: true } : {}),
      delaySeconds: integer(r.delaySeconds, 10, 604800),
      expectedSequence: integer(r.expectedSequence, 0, Number.MAX_SAFE_INTEGER),
    };
  }
  if (action === "save") {
    exact(r, ["action", "revision", "objective", "criterion", "maxTurns", "minutes"]);
    return {
      action,
      revision,
      objective: requiredText(r.objective, 2000),
      criterion: requiredText(r.criterion, 1000),
      maxTurns: integer(r.maxTurns, 1, 8),
      minutes: integer(r.minutes, 1, 120),
    };
  }
  exact(r, ["action", "revision"]);
  if (action !== "clear" && action !== "finish" && action !== "pause") throw invalid();
  return { action, revision };
}

function forgeTarget(value: unknown) {
  const target = requiredText(value, 640);
  if (
    !/^(github|gitlab|gitea):https:\/\/[A-Za-z0-9.-]+(?::\d+)?(?:\/[A-Za-z0-9_][A-Za-z0-9_.-]*){2,}$/u.test(
      target,
    )
  )
    throw invalid();
  return target;
}
function forgeQuery(value: unknown): DesktopDevForgeQuery {
  const r = record(value);
  const { kind } = r;
  if (kind === "targets") {
    exact(r, ["kind"]);
    return { kind };
  }
  if (kind !== "run" && kind !== "issue" && kind !== "pull") throw invalid();
  exact(r, ["kind", "target", "page"]);
  return { kind, target: forgeTarget(r.target), page: integer(r.page, 1, 10000) };
}
function forgeIntent(r: Record<string, unknown>): DesktopDevForgeIntent {
  const { kind } = r;
  const target = forgeTarget(r.target);
  const allowed = ["action", "target", "kind", ...(r.action === "confirm" ? ["ticket"] : [])];
  if (kind === "run") {
    exact(r, [...allowed, "runId"]);
    const runId = requiredText(r.runId, 19);
    if (!/^[1-9]\d*$/u.test(runId)) throw invalid();
    return { kind, target, runId };
  }
  const title = requiredText(r.title, 180);
  const { body } = r;
  if (
    title !== r.title ||
    /[\p{Cc}\p{Cf}]/u.test(title) ||
    typeof body !== "string" ||
    body.length > 8000 ||
    body.includes("\0")
  )
    throw invalid();
  allowed.push("title", "body");
  if (kind === "issue") {
    exact(r, allowed);
    return { kind, title, target, body };
  }
  if (kind !== "pull") throw invalid();
  exact(r, [...allowed, "source", "destination"]);
  const source = requiredText(r.source, 180);
  const destination = requiredText(r.destination, 180);
  if (source === destination || source !== r.source || destination !== r.destination)
    throw invalid();
  return { kind, title, target, body, source, destination };
}
function forgeCommand(value: unknown): DesktopDevForgeWrite {
  const r = record(value);
  const intent = forgeIntent(r);
  if (r.action === "preview") return { ...intent, action: "preview" };
  if (r.action !== "confirm") throw invalid();
  return { ...intent, action: "confirm", ticket: parseRequestId(r.ticket) };
}

function knowledgeCommand(value: unknown): DesktopDevKnowledgeCommand {
  const r = record(value);
  const { action } = r;
  if (action === "read") {
    exact(r, ["action"]);
    return { action };
  }
  const revision = integer(r.revision, 0, 2147483647);
  if (action === "delete") {
    exact(r, ["action", "revision", "id"]);
    return { action, revision, id: parseRequestId(r.id) };
  }
  if (action !== "save") throw invalid();
  exact(r, ["action", "revision", "item"]);
  const item = record(r.item);
  exact(item, ["id", "title", "text", "kind", "pinned"]);
  const { kind, pinned } = item;
  const title = requiredText(item.title, 80);
  if ((kind !== "rule" && kind !== "memory") || typeof pinned !== "boolean" || /[\n\r]/.test(title))
    throw invalid();
  return {
    action,
    revision,
    item: {
      kind,
      pinned,
      title,
      text: requiredText(item.text, 8000),
      ...(item.id === undefined ? {} : { id: parseRequestId(item.id) }),
    },
  };
}

function knowledgeSelection(value: unknown, model?: string | null): DesktopDevKnowledgeSelection {
  const r = record(value);
  exact(r, ["projectId", "revision", "ids", "engine", "model"]);
  const { engine } = r;
  if (
    (engine !== "custom" && engine !== "agy" && engine !== "codex") ||
    !model ||
    r.model !== model ||
    !Array.isArray(r.ids) ||
    r.ids.length < 1 ||
    r.ids.length > 16
  )
    throw invalid();
  const ids = r.ids.map((id) => parseRequestId(id));
  if (new Set(ids).size !== ids.length) throw invalid();
  return {
    projectId: entityId(r.projectId),
    revision: integer(r.revision, 1, 2147483647),
    ids,
    engine,
    model,
  };
}

function parseCreateSessionInput(value: unknown): DesktopCreateDevSessionInput {
  if (value === undefined) return {};
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, [
    "native",
    "clientRequestId",
    "serviceTier",
    "workspaceTools",
    "browserPreview",
    "mcpTool",
    "references",
    "attachments",
    "quotes",
    "knowledge",
    "title",
    "engine",
    "model",
    "effort",
    "mode",
    "initialPrompt",
    "prompt",
  ]);
  const result: DesktopCreateDevSessionInput = {};
  if (source.title !== undefined) {
    if (
      typeof source.title !== "string" ||
      source.title.length > 200 ||
      source.title.includes("\0")
    )
      throw invalid();
    result.title = source.title.trim();
  }
  if (source.engine !== undefined) {
    if (
      typeof source.engine !== "string" ||
      (source.engine !== "custom" && !validEngines.has(source.engine as DesktopDevEngineKind))
    )
      throw invalid();
    result.engine = source.engine as DesktopDevEngineKind;
  }
  const model = optionalNullableText(source.model, 128);
  if (model !== undefined) result.model = model;
  if (source.native !== undefined) {
    if (typeof source.native !== "boolean") throw invalid();
    result.native = source.native;
  }
  if (source.attachments !== undefined)
    result.attachments = attachmentReferences(source.attachments, result.native);
  if (source.quotes !== undefined) result.quotes = quoteReferences(source.quotes, result.native);
  if (source.references !== undefined)
    result.references = sourceReferences(source.references, result.native);
  if (source.workspaceTools !== undefined) {
    if (
      source.workspaceTools !== true ||
      !result.native ||
      (source.mode !== "plan" && source.mode !== "accept-edits" && source.mode !== "sandbox") ||
      !result.model ||
      !/^[0-9A-F]{64}$/.test(result.model) ||
      source.effort != null ||
      source.serviceTier !== undefined
    )
      throw invalid();
    if (result.engine !== "custom") throw invalid();
    result.workspaceTools = true;
  }
  if (source.serviceTier !== undefined) {
    if (!result.native) throw invalid();
    result.serviceTier = requiredText(source.serviceTier, 64);
  }
  if (source.effort !== undefined) {
    if (
      source.effort !== null &&
      (typeof source.effort !== "string" ||
        !validEfforts.has(source.effort as DesktopDevEffortLevel))
    )
      throw invalid();
    result.effort = source.effort as DesktopDevEffortLevel | null;
  }
  if (source.mode !== undefined) {
    if (
      typeof source.mode !== "string" ||
      !(
        validModes.has(source.mode as DesktopDevSessionMode) ||
        (source.mode === "sandbox" && result.workspaceTools)
      )
    )
      throw invalid();
    result.mode = source.mode as DesktopDevSessionMode;
  }
  if (source.initialPrompt !== undefined) {
    result.initialPrompt = requiredText(source.initialPrompt, 64_000);
  }
  if (source.prompt !== undefined) {
    result.prompt = requiredText(source.prompt, 64_000);
  }
  if (
    (result.attachments || result.references || result.quotes) &&
    !result.initialPrompt &&
    !result.prompt
  )
    throw invalid();
  if (source.clientRequestId !== undefined) {
    if (!result.initialPrompt && !result.prompt) throw invalid();
    result.clientRequestId = parseRequestId(source.clientRequestId);
  }
  if (
    result.engine === "custom" &&
    (!result.native ||
      !result.model ||
      !/^[A-F0-9]{64}$/.test(result.model) ||
      result.effort != null ||
      result.serviceTier ||
      (result.mode !== "plan" &&
        !(
          (result.mode === "accept-edits" || result.mode === "sandbox") &&
          result.workspaceTools
        )) ||
      !(result.initialPrompt || result.prompt))
  )
    throw invalid();
  if (source.knowledge !== undefined) {
    if (!result.native || !result.clientRequestId || !result.engine) throw invalid();
    result.knowledge = knowledgeSelection(source.knowledge, result.model);
    if (result.engine !== result.knowledge.engine) throw invalid();
  }
  if (source.mcpTool !== undefined) {
    if (
      !result.native ||
      !result.clientRequestId ||
      result.workspaceTools ||
      source.browserPreview !== undefined ||
      result.mode === "auto" ||
      !result.engine ||
      result.engine === "custom" ||
      !(result.initialPrompt || result.prompt)
    )
      throw invalid();
    result.mcpTool = mcpTool(source.mcpTool);
  }
  if (source.browserPreview !== undefined) {
    if (
      source.browserPreview !== true ||
      !result.native ||
      !result.clientRequestId ||
      result.workspaceTools ||
      result.mode === "auto" ||
      !result.engine
    )
      throw invalid();
    result.browserPreview = true;
  }
  return result;
}

function mcpTool(value: unknown) {
  const item = record(value);
  exact(item, ["name", "revision"]);
  if (
    typeof item.name !== "string" ||
    !/^[A-Za-z][A-Za-z0-9_-]{0,62}$/.test(item.name) ||
    typeof item.revision !== "string" ||
    !/^[A-F0-9]{64}$/.test(item.revision)
  )
    throw invalid();
  return { name: item.name, revision: item.revision };
}
function parseSendTurnInput(value: unknown, queued = false): DesktopSendDevTurnInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, [
    "clientRequestId",
    "segment",
    "expectedSequence",
    "native",
    "serviceTier",
    "workspaceTools",
    "browserPreview",
    "mcpTool",
    "references",
    "attachments",
    "quotes",
    "knowledge",
    "prompt",
    "model",
    "effort",
    "mode",
  ]);
  const result: DesktopSendDevTurnInput = {
    prompt: requiredText(source.prompt, 64_000),
  };
  if (source.clientRequestId !== undefined)
    result.clientRequestId = parseRequestId(source.clientRequestId);
  if (source.segment !== undefined)
    result.segment = integer(source.segment, 1, Number.MAX_SAFE_INTEGER);
  if (source.expectedSequence !== undefined)
    result.expectedSequence = integer(source.expectedSequence, 0, Number.MAX_SAFE_INTEGER);
  const model = optionalNullableText(source.model, 128);
  if (model !== undefined) result.model = model;
  if (source.native !== undefined) {
    if (typeof source.native !== "boolean") throw invalid();
    result.native = source.native;
  }
  if (source.attachments !== undefined)
    result.attachments = attachmentReferences(source.attachments, result.native);
  if (source.quotes !== undefined) result.quotes = quoteReferences(source.quotes, result.native);
  if (source.references !== undefined)
    result.references = sourceReferences(source.references, result.native);
  if (source.workspaceTools !== undefined) {
    if (
      source.workspaceTools !== true ||
      !result.native ||
      (source.mode !== "plan" && source.mode !== "accept-edits" && source.mode !== "sandbox") ||
      !result.model ||
      !/^[0-9A-F]{64}$/.test(result.model) ||
      source.effort != null ||
      source.serviceTier !== undefined
    )
      throw invalid();
    result.workspaceTools = true;
  }
  if (source.serviceTier !== undefined) {
    if (!result.native) throw invalid();
    result.serviceTier = requiredText(source.serviceTier, 64);
  }
  if (source.effort !== undefined) {
    if (
      source.effort !== null &&
      (typeof source.effort !== "string" ||
        !validEfforts.has(source.effort as DesktopDevEffortLevel))
    )
      throw invalid();
    result.effort = source.effort as DesktopDevEffortLevel | null;
  }
  if (source.mode !== undefined) {
    if (
      typeof source.mode !== "string" ||
      !(
        validModes.has(source.mode as DesktopDevSessionMode) ||
        (source.mode === "sandbox" && result.workspaceTools)
      )
    )
      throw invalid();
    result.mode = source.mode as DesktopDevSessionMode;
  }
  if (source.knowledge !== undefined) {
    if (
      !result.native ||
      !result.clientRequestId ||
      (!queued && result.expectedSequence === undefined)
    )
      throw invalid();
    result.knowledge = knowledgeSelection(source.knowledge, result.model);
  }
  if (source.mcpTool !== undefined) {
    if (
      !result.native ||
      !result.clientRequestId ||
      result.workspaceTools ||
      source.browserPreview !== undefined ||
      result.mode === "auto" ||
      queued ||
      result.expectedSequence === undefined
    )
      throw invalid();
    result.mcpTool = mcpTool(source.mcpTool);
  }
  if (source.browserPreview !== undefined) {
    if (
      source.browserPreview !== true ||
      !result.native ||
      !result.clientRequestId ||
      result.workspaceTools ||
      result.mode === "auto" ||
      result.expectedSequence === undefined
    )
      throw invalid();
    result.browserPreview = true;
  }
  return result;
}

function parseQueueCommand(value: unknown): DesktopDevQueueCommand {
  const source = record(value);
  const action = source.action;
  if (action === "snapshot") {
    exact(source, ["action"]);
    return { action };
  }
  const revision = integer(source.revision, 0, 2147483647);
  if (action === "enqueue") {
    exact(source, ["action", "revision", "turn"]);
    const turn = parseSendTurnInput(source.turn, true);
    if (turn.expectedSequence !== undefined || !turn.clientRequestId || turn.native === undefined)
      throw invalid();
    return {
      action,
      revision,
      turn: { ...turn, clientRequestId: turn.clientRequestId, native: turn.native },
    };
  }
  if (action === "pause") {
    exact(source, ["action", "revision"]);
    return { action, revision };
  }
  if (action === "resume") {
    exact(source, ["action", "revision", "expectedSequence"]);
    return {
      action,
      revision,
      expectedSequence: integer(source.expectedSequence, 0, Number.MAX_SAFE_INTEGER),
    };
  }
  if (action === "up" || action === "down" || action === "cancel") {
    exact(source, ["action", "revision", "clientRequestId"]);
    return { action, revision, clientRequestId: parseRequestId(source.clientRequestId) };
  }
  throw invalid();
}

function historyId(value: unknown): string {
  if (typeof value !== "string" || !/^[a-zA-Z0-9_-]{1,256}$/.test(value)) throw invalid();
  return value;
}

function historyCursor(value: unknown) {
  if (value === undefined) return undefined;
  const cursor = requiredText(value, 4096);
  if (cursor !== value || /[\r\n]/.test(cursor)) throw invalid();
  return cursor;
}

export async function dispatchDevWorkbench(
  method: DesktopDevWorkbenchMethod,
  raw: unknown,
  capability?: DesktopDevWorkbench,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("模块未声明 AI 研发工作台能力"), {
      code: "FORBIDDEN",
      status: 403,
    });
  const params = record(raw);
  switch (method) {
    case "devWorkbench.mcpTools":
      exact(params, ["workspaceId"]);
      return capability.mcpTools(entityId(params.workspaceId));
    case "devWorkbench.approveDocument": {
      exact(params, ["sessionId", "approvalId", "document"]);
      const row = record(params.document);
      exact(row, ["workspaceId", "model", "withhold", "reference"]);
      const { model, withhold } = row;
      if (
        typeof model !== "string" ||
        !/^[A-F0-9]{64}$/u.test(model) ||
        typeof withhold !== "boolean" ||
        withhold !== (row.reference === undefined)
      )
        throw invalid();
      const target = { workspaceId: entityId(row.workspaceId), model };
      const sessionId = entityId(params.sessionId);
      const approvalId = parseRequestId(params.approvalId);
      if (withhold)
        return capability.approveDocument(sessionId, approvalId, { ...target, withhold });
      const [reference] = attachmentReferences([row.reference], true);
      if (!reference || reference.kind === "image") throw invalid();
      return capability.approveDocument(sessionId, approvalId, { ...target, withhold, reference });
    }
    case "devWorkbench.approveKnowledge": {
      exact(params, ["sessionId", "approvalId", "knowledge"]);
      const r = record(params.knowledge);
      exact(r, ["projectId", "model", "revision", "ids"]);
      if (
        typeof r.model !== "string" ||
        !/^[A-F0-9]{64}$/u.test(r.model) ||
        !Array.isArray(r.ids) ||
        r.ids.length > 4
      )
        throw invalid();
      const ids = r.ids.map(parseRequestId);
      if (new Set(ids).size !== ids.length) throw invalid();
      return capability.approveKnowledge(
        entityId(params.sessionId),
        parseRequestId(params.approvalId),
        {
          projectId: entityId(r.projectId),
          model: r.model,
          revision: integer(r.revision, 0, 2147483647),
          ids,
        },
      );
    }
    case "devWorkbench.approveMcp":
      exact(params, ["sessionId", "approvalId"]);
      if (typeof params.approvalId !== "string" || !/^[a-f0-9]{32}$/.test(params.approvalId))
        throw invalid();
      return capability.approveMcp(entityId(params.sessionId), params.approvalId);
    case "devWorkbench.listWorkflows":
      exact(params, ["sessionId"]);
      return capability.listWorkflows(entityId(params.sessionId));
    case "devWorkbench.previewWorkflow":
      exact(params, ["sessionId", "name"]);
      return capability.previewWorkflow(entityId(params.sessionId), workflowName(params.name));
    case "devWorkbench.runWorkflowStep": {
      exact(params, ["sessionId", "input"]);
      const r = record(params.input);
      exact(r, ["name", "revision", "step", "expectedSequence", "clientRequestId"]);
      if (typeof r.revision !== "string" || !/^[A-F0-9]{64}$/u.test(r.revision)) throw invalid();
      return capability.runWorkflowStep(entityId(params.sessionId), {
        name: workflowName(r.name),
        revision: r.revision,
        step: integer(r.step, 1, 12),
        expectedSequence: integer(r.expectedSequence, 0, Number.MAX_SAFE_INTEGER),
        clientRequestId: parseRequestId(r.clientRequestId),
      });
    }
    case "devWorkbench.changeExtension":
      exact(params, ["workspaceId", "engine", "kind", "name", "enabled", "reviewId"]);
      if (
        (params.engine !== "agy" && params.engine !== "codex") ||
        (params.kind !== "mcp" &&
          params.kind !== "plugin" &&
          !(params.kind === "hook" && params.engine === "codex")) ||
        !isDevExtensionBindingName(params.engine, params.kind, params.name) ||
        typeof params.enabled !== "boolean" ||
        (params.reviewId !== null &&
          (typeof params.reviewId !== "string" || !/^[a-f0-9]{32}$/u.test(params.reviewId)))
      )
        throw invalid();
      return capability.changeExtension(
        entityId(params.workspaceId),
        params.engine,
        params.kind,
        params.name,
        params.enabled,
        params.reviewId,
      );
    case "devWorkbench.extensionLifecycle":
      exact(params, ["workspaceId", "engine", "kind", "name", "operation", "reviewId"]);
      if (
        (params.engine !== "agy" && params.engine !== "codex") ||
        (params.kind !== "mcp" && params.kind !== "plugin") ||
        !isDevExtensionBindingName(params.engine, params.kind, params.name) ||
        (params.operation !== "install" && params.operation !== "remove") ||
        (params.reviewId !== null &&
          (typeof params.reviewId !== "string" || !/^[a-f0-9]{32}$/u.test(params.reviewId)))
      )
        throw invalid();
      return capability.extensionLifecycle(
        entityId(params.workspaceId),
        params.engine,
        params.kind,
        params.name,
        params.operation,
        params.reviewId,
      );
    case "devWorkbench.extensions":
      exact(params, ["workspaceId", "engine", "kind"]);
      if (
        (params.engine !== "agy" && params.engine !== "codex") ||
        (params.kind !== "mcp" && params.kind !== "plugin" && params.kind !== "hook")
      )
        throw invalid();
      return capability.extensions(entityId(params.workspaceId), params.engine, params.kind);
    case "devWorkbench.discoverEngine":
      exact(params, ["workspaceId", "engine", "refresh"]);
      if (params.engine !== "custom" && params.engine !== "agy" && params.engine !== "codex")
        throw invalid();
      if (params.refresh !== undefined && typeof params.refresh !== "boolean") throw invalid();
      return params.refresh === undefined
        ? capability.discoverEngine(entityId(params.workspaceId), params.engine)
        : capability.discoverEngine(entityId(params.workspaceId), params.engine, {
            refresh: params.refresh,
          });
    case "devWorkbench.engines":
      exact(params, ["refresh"]);
      if (params.refresh !== undefined && typeof params.refresh !== "boolean") throw invalid();
      return params.refresh === undefined
        ? capability.engines()
        : capability.engines({ refresh: params.refresh });
    case "devWorkbench.projects":
      exact(params, []);
      return capability.projects();
    case "devWorkbench.createProject":
      exact(params, ["input"]);
      return capability.createProject(parseCreateProjectInput(params.input));
    case "devWorkbench.updateProject":
      exact(params, ["id", "input"]);
      return capability.updateProject(entityId(params.id), parseUpdateProjectInput(params.input));
    case "devWorkbench.deleteProject":
      exact(params, ["id"]);
      return capability.deleteProject(entityId(params.id));
    case "devWorkbench.previewIsolatedAgent":
    case "devWorkbench.runIsolatedAgent": {
      const run = method === "devWorkbench.runIsolatedAgent";
      exact(params, run ? ["workspaceId", "input", "revision"] : ["workspaceId", "input"]);
      const workspaceId = entityId(params.workspaceId);
      if (!isDevIsolatedInput(params.input)) throw invalid();
      const { runId, engine, prompt, paths } = params.input;
      const input = { runId, engine, prompt, paths: [...paths] };
      if (!run) return capability.previewIsolatedAgent(workspaceId, input);
      if (typeof params.revision !== "string" || !/^[A-F0-9]{64}$/u.test(params.revision))
        throw invalid();
      return capability.runIsolatedAgent(workspaceId, input, params.revision);
    }
    case "devWorkbench.cancelIsolatedAgent":
      exact(params, ["workspaceId", "runId"]);
      return capability.cancelIsolatedAgent(
        entityId(params.workspaceId),
        parseRequestId(params.runId),
      );
    case "devWorkbench.workspaceContainer":
    case "devWorkbench.containerTerminal":
    case "devWorkbench.workspaceTerminal": {
      const keys = ["projectId", "workspaceId", "expectedRoot"];
      if (method !== "devWorkbench.workspaceContainer") keys.push("cols", "rows");
      if (method === "devWorkbench.containerTerminal") keys.push("revision");
      exact(params, keys);
      const root = params.expectedRoot;
      if (
        typeof root !== "string" ||
        !root.startsWith("/") ||
        root.trim() !== root ||
        root.length > 4096 ||
        /[\r\n]/u.test(root) ||
        root.includes("\0")
      )
        throw invalid();
      if (method === "devWorkbench.workspaceContainer")
        return capability.workspaceContainer(
          entityId(params.projectId),
          entityId(params.workspaceId),
          root,
        );
      if (method === "devWorkbench.containerTerminal") {
        if (typeof params.revision !== "string" || !/^[A-F0-9]{64}$/u.test(params.revision))
          throw invalid();
        return capability.containerTerminal(
          entityId(params.projectId),
          entityId(params.workspaceId),
          root,
          params.revision,
          integer(params.cols, 10, 1000),
          integer(params.rows, 2, 500),
        );
      }
      return capability.workspaceTerminal(
        entityId(params.projectId),
        entityId(params.workspaceId),
        root,
        integer(params.cols, 10, 1000),
        integer(params.rows, 2, 500),
      );
    }
    case "devWorkbench.workspaces":
      exact(params, ["projectId"]);
      return capability.workspaces(entityId(params.projectId));
    case "devWorkbench.createWorkspace":
      exact(params, ["projectId", "input"]);
      return capability.createWorkspace(
        entityId(params.projectId),
        parseCreateWorkspaceInput(params.input),
      );
    case "devWorkbench.deleteWorkspace":
      exact(params, ["workspaceId"]);
      return capability.deleteWorkspace(entityId(params.workspaceId));
    case "devWorkbench.gitStatus":
      exact(params, ["workspaceId"]);
      return capability.gitStatus(entityId(params.workspaceId));
    case "devWorkbench.gitDiff": {
      exact(params, ["workspaceId", "query"]);
      const workspaceId = entityId(params.workspaceId);
      const query = parseGitDiffQuery(params.query);
      return query === undefined
        ? capability.gitDiff(workspaceId)
        : capability.gitDiff(workspaceId, query);
    }
    case "devWorkbench.gitStage":
      exact(params, ["workspaceId", "input"]);
      return capability.gitStage(entityId(params.workspaceId), parseGitStageInput(params.input));
    case "devWorkbench.gitDiscard":
      exact(params, ["workspaceId", "input"]);
      return capability.gitDiscard(
        entityId(params.workspaceId),
        parseGitDiscardInput(params.input),
      );
    case "devWorkbench.gitCommit":
      exact(params, ["workspaceId", "input"]);
      return capability.gitCommit(entityId(params.workspaceId), parseGitCommitInput(params.input));
    case "devWorkbench.draftGitCommitMessage":
      exact(params, ["workspaceId", "input"]);
      return capability.draftGitCommitMessage(
        entityId(params.workspaceId),
        parseGitCommitMessageInput(params.input),
      );
    case "devWorkbench.listSshKeys":
      exact(params, []);
      return capability.listSshKeys();
    case "devWorkbench.generateSshKey":
      exact(params, ["input"]);
      return capability.generateSshKey(parseGenerateSshKeyInput(params.input));
    case "devWorkbench.gitLog": {
      exact(params, ["workspaceId", "limit"]);
      const workspaceId = entityId(params.workspaceId);
      const limit = params.limit === undefined ? undefined : integer(params.limit, 1, 500);
      return limit === undefined
        ? capability.gitLog(workspaceId)
        : capability.gitLog(workspaceId, limit);
    }
    case "devWorkbench.gitCommitDetail": {
      exact(params, ["workspaceId", "commitHash"]);
      if (typeof params.commitHash !== "string" || !commitHashPattern.test(params.commitHash)) {
        throw invalid();
      }
      return capability.gitCommitDetail(entityId(params.workspaceId), params.commitHash);
    }
    case "devWorkbench.gitCompare": {
      exact(params, ["workspaceId", "baseRef", "targetRef", "limit"]);
      const workspaceId = entityId(params.workspaceId);
      const baseRef = typeof params.baseRef === "string" ? params.baseRef.trim() : "";
      const targetRef = typeof params.targetRef === "string" ? params.targetRef.trim() : "";
      if (
        !baseRef ||
        !targetRef ||
        baseRef.length > 200 ||
        targetRef.length > 200 ||
        baseRef.startsWith("-") ||
        targetRef.startsWith("-") ||
        /[\s~^:?*[\]\\]|\.\./.test(baseRef) ||
        /[\s~^:?*[\]\\]|\.\./.test(targetRef)
      ) {
        throw invalid();
      }
      const limit = params.limit === undefined ? undefined : integer(params.limit, 1, 300);
      return limit === undefined
        ? capability.gitCompare(workspaceId, baseRef, targetRef)
        : capability.gitCompare(workspaceId, baseRef, targetRef, limit);
    }
    case "devWorkbench.gitBranches":
      exact(params, ["workspaceId"]);
      return capability.gitBranches(entityId(params.workspaceId));
    case "devWorkbench.gitCheckout":
      exact(params, ["workspaceId", "input"]);
      return capability.gitCheckout(
        entityId(params.workspaceId),
        parseGitCheckoutInput(params.input),
      );
    case "devWorkbench.gitDeleteBranch": {
      exact(params, ["workspaceId", "input"]);
      const source = record(params.input);
      exact(source, ["branch", "isRemote", "force", "deleteRemote", "remoteName", "remoteBranch"]);
      const branch = typeof source.branch === "string" ? source.branch.trim() : "";
      if (
        !branch ||
        branch.length > 200 ||
        branch.startsWith("-") ||
        /[\s~^:?*[\]\\]|\.\./.test(branch)
      ) {
        throw invalid();
      }
      const input: DesktopDevGitDeleteBranchInput = { branch };
      for (const flag of ["isRemote", "force", "deleteRemote"] as const) {
        if (source[flag] !== undefined) {
          if (typeof source[flag] !== "boolean") throw invalid();
          input[flag] = source[flag];
        }
      }
      if (
        source.remoteName !== undefined &&
        source.remoteName !== null &&
        source.remoteName !== ""
      ) {
        if (
          typeof source.remoteName !== "string" ||
          !remoteNamePattern.test(source.remoteName.trim())
        ) {
          throw invalid();
        }
        input.remoteName = source.remoteName.trim();
      }
      if (
        source.remoteBranch !== undefined &&
        source.remoteBranch !== null &&
        source.remoteBranch !== ""
      ) {
        const rb = typeof source.remoteBranch === "string" ? source.remoteBranch.trim() : "";
        if (!rb || rb.length > 200 || rb.startsWith("-") || /[\s~^:?*[\]\\]|\.\./.test(rb)) {
          throw invalid();
        }
        input.remoteBranch = rb;
      }
      return capability.gitDeleteBranch(entityId(params.workspaceId), input);
    }
    case "devWorkbench.gitRenameBranch": {
      exact(params, ["workspaceId", "input"]);
      const source = record(params.input);
      exact(source, ["oldBranch", "newBranch"]);
      const oldBranch = typeof source.oldBranch === "string" ? source.oldBranch.trim() : "";
      const newBranch = typeof source.newBranch === "string" ? source.newBranch.trim() : "";
      for (const name of [oldBranch, newBranch]) {
        if (
          !name ||
          name.length > 200 ||
          name.startsWith("-") ||
          /[\s~^:?*[\]\\]|\.\./.test(name)
        ) {
          throw invalid();
        }
      }
      const input: DesktopDevGitRenameBranchInput = { oldBranch, newBranch };
      return capability.gitRenameBranch(entityId(params.workspaceId), input);
    }
    case "devWorkbench.gitMergeBranch": {
      exact(params, ["workspaceId", "input"]);
      const source = record(params.input);
      exact(source, ["sourceBranch", "mode"]);
      const mode = (source.mode === undefined ? "default" : source.mode) as DesktopDevGitMergeMode;
      if (!["default", "no-ff", "squash", "abort"].includes(mode)) throw invalid();
      const input: DesktopDevGitMergeInput = { mode };
      if (mode !== "abort") {
        const ref = typeof source.sourceBranch === "string" ? source.sourceBranch.trim() : "";
        if (!ref || ref.length > 200 || ref.startsWith("-") || /[\s~^:?*[\]\\]|\.\./.test(ref)) {
          throw invalid();
        }
        input.sourceBranch = ref;
      }
      return capability.gitMergeBranch(entityId(params.workspaceId), input);
    }
    case "devWorkbench.gitRebaseBranch": {
      exact(params, ["workspaceId", "input"]);
      const source = record(params.input);
      exact(source, ["ontoBranch", "action"]);
      const action = (
        source.action === undefined ? "start" : source.action
      ) as DesktopDevGitRebaseAction;
      if (!["start", "continue", "abort"].includes(action)) throw invalid();
      const input: DesktopDevGitRebaseInput = { action };
      if (action === "start") {
        const ref = typeof source.ontoBranch === "string" ? source.ontoBranch.trim() : "";
        if (!ref || ref.length > 200 || ref.startsWith("-") || /[\s~^:?*[\]\\]|\.\./.test(ref)) {
          throw invalid();
        }
        input.ontoBranch = ref;
      }
      return capability.gitRebaseBranch(entityId(params.workspaceId), input);
    }
    case "devWorkbench.gitCherryPick": {
      exact(params, ["workspaceId", "input"]);
      const source = record(params.input);
      exact(source, ["commitHash", "action"]);
      const action = (
        source.action === undefined ? "apply" : source.action
      ) as DesktopDevGitCherryPickAction;
      if (!["apply", "continue", "abort"].includes(action)) throw invalid();
      const input: DesktopDevGitCherryPickInput = { action };
      if (action === "apply") {
        if (
          typeof source.commitHash !== "string" ||
          !commitHashPattern.test(source.commitHash.trim())
        ) {
          throw invalid();
        }
        input.commitHash = source.commitHash.trim();
      }
      return capability.gitCherryPick(entityId(params.workspaceId), input);
    }
    case "devWorkbench.gitRemotes":
      exact(params, ["projectId"]);
      return capability.gitRemotes(entityId(params.projectId));
    case "devWorkbench.gitSaveRemote":
      exact(params, ["projectId", "input"]);
      return capability.gitSaveRemote(
        entityId(params.projectId),
        parseSaveRemoteInput(params.input),
      );
    case "devWorkbench.gitRemoveRemote":
      exact(params, ["projectId", "remoteName"]);
      return capability.gitRemoveRemote(
        entityId(params.projectId),
        parseRemoteName(params.remoteName),
      );
    case "devWorkbench.testGitConnection": {
      exact(params, ["projectId", "input"]);
      const projectId = entityId(params.projectId);
      const input = parseTestGitConnectionInput(params.input);
      return input === undefined
        ? capability.testGitConnection(projectId)
        : capability.testGitConnection(projectId, input);
    }
    case "devWorkbench.gitFetch": {
      exact(params, ["workspaceId", "input"]);
      const workspaceId = entityId(params.workspaceId);
      const input = parseGitFetchInput(params.input);
      return input === undefined
        ? capability.gitFetch(workspaceId)
        : capability.gitFetch(workspaceId, input);
    }
    case "devWorkbench.gitPull": {
      exact(params, ["workspaceId", "input"]);
      const workspaceId = entityId(params.workspaceId);
      const input = parseGitPullInput(params.input);
      return input === undefined
        ? capability.gitPull(workspaceId)
        : capability.gitPull(workspaceId, input);
    }
    case "devWorkbench.gitPush": {
      exact(params, ["workspaceId", "input"]);
      const workspaceId = entityId(params.workspaceId);
      const input = parseGitPushInput(params.input);
      return input === undefined
        ? capability.gitPush(workspaceId)
        : capability.gitPush(workspaceId, input);
    }
    case "devWorkbench.gitCheckpoints":
      exact(params, ["workspaceId"]);
      return capability.gitCheckpoints(entityId(params.workspaceId));
    case "devWorkbench.createCheckpoint": {
      exact(params, ["workspaceId", "label", "paths"]);
      const { label, paths } = params;
      if (
        typeof label !== "string" ||
        !label.trim() ||
        label.length > 80 ||
        /[\p{Cc}\p{Cf}]/u.test(label) ||
        !Array.isArray(paths) ||
        !paths.length ||
        paths.length > 32 ||
        new Set(paths).size !== paths.length
      )
        throw invalid();
      const safe = Array.from(paths, (p: unknown) => {
        if (
          typeof p !== "string" ||
          !p ||
          p.trim() !== p ||
          p.length > 1024 ||
          /[:\\\p{Cc}\p{Cf}]/u.test(p) ||
          p.startsWith("-") ||
          p
            .split("/")
            .some((part) => !part || part === "." || part === ".." || part.toLowerCase() === ".git")
        )
          throw invalid();
        return p;
      });
      return capability.createCheckpoint(entityId(params.workspaceId), label.trim(), safe);
    }
    case "devWorkbench.previewCheckpoint":
      exact(params, ["workspaceId", "id"]);
      return capability.previewCheckpoint(entityId(params.workspaceId), entityId(params.id));
    case "devWorkbench.restoreCheckpoint": {
      exact(params, ["workspaceId", "id", "revision", "scope"]);
      const { revision, scope } = params;
      if (
        typeof revision !== "string" ||
        !/^[0-9A-F]{64}$/u.test(revision) ||
        (scope !== "index" && scope !== "disk" && scope !== "both")
      )
        throw invalid();
      return capability.restoreCheckpoint(
        entityId(params.workspaceId),
        entityId(params.id),
        revision,
        scope,
      );
    }
    case "devWorkbench.deleteCheckpoint":
      exact(params, ["workspaceId", "groupId"]);
      return capability.deleteCheckpoint(entityId(params.workspaceId), entityId(params.groupId));
    case "devWorkbench.gitStashes":
      exact(params, ["workspaceId"]);
      return capability.gitStashes(entityId(params.workspaceId));
    case "devWorkbench.gitStashPush": {
      exact(params, ["workspaceId", "input"]);
      const workspaceId = entityId(params.workspaceId);
      const input = parseGitStashPushInput(params.input);
      return input === undefined
        ? capability.gitStashPush(workspaceId)
        : capability.gitStashPush(workspaceId, input);
    }
    case "devWorkbench.gitStashApply":
      exact(params, ["workspaceId", "input"]);
      return capability.gitStashApply(
        entityId(params.workspaceId),
        parseGitStashApplyInput(params.input),
      );
    case "devWorkbench.gitStashDrop":
      exact(params, ["workspaceId", "input"]);
      return capability.gitStashDrop(
        entityId(params.workspaceId),
        parseGitStashDropInput(params.input),
      );
    case "devWorkbench.sessions":
      exact(params, ["workspaceId"]);
      return capability.sessions(entityId(params.workspaceId));
    case "devWorkbench.createSession": {
      exact(params, ["workspaceId", "input"]);
      const workspaceId = entityId(params.workspaceId);
      return params.input === undefined
        ? capability.createSession(workspaceId)
        : capability.createSession(workspaceId, parseCreateSessionInput(params.input));
    }
    case "devWorkbench.organizeSession": {
      exact(params, ["sessionId", "change"]);
      const id = entityId(params.sessionId);
      const input = record(params.change);
      exact(input, ["revision", "field", "value"]);
      const revision = integer(input.revision, 0, 2147483646);
      const { field, value } = input;
      if (field === "title") {
        const title = requiredText(value, 200);
        if (/[\r\n]/.test(title)) throw invalid();
        return capability.organizeSession(id, { revision, field, value: title });
      }
      if ((field !== "favorite" && field !== "archived") || typeof value !== "boolean")
        throw invalid();
      return capability.organizeSession(id, { revision, field, value });
    }
    case "devWorkbench.searchMessages":
      exact(params, ["workspaceId", "query", "beforeSessionId"]);
      return capability.searchMessages(
        entityId(params.workspaceId),
        requiredText(params.query, 120),
        params.beforeSessionId === undefined ? undefined : entityId(params.beforeSessionId),
      );
    case "devWorkbench.sourceCandidates": {
      exact(params, ["workspaceId", "query", "changedOnly"]);
      if (
        typeof params.query !== "string" ||
        params.query.length > 256 ||
        params.query.includes("\0") ||
        typeof params.changedOnly !== "boolean"
      )
        throw invalid();
      return capability.sourceCandidates(
        entityId(params.workspaceId),
        params.query,
        params.changedOnly,
      );
    }
    case "devWorkbench.listAttachments":
      exact(params, ["workspaceId"]);
      return capability.listAttachments(entityId(params.workspaceId));
    case "devWorkbench.beginAttachment": {
      exact(params, ["workspaceId", "input"]);
      const input = record(params.input);
      exact(input, ["relativePath", "size", "sha256"]);
      const relativePath = requiredText(input.relativePath, 512);
      if (
        relativePath !== input.relativePath ||
        relativePath.includes("\\") ||
        relativePath
          .split("/")
          .some((part) => !part || part === ".." || part === "." || part.toLowerCase() === ".git")
      )
        throw invalid();
      return capability.beginAttachment(entityId(params.workspaceId), {
        relativePath,
        size: integer(input.size, 1, 33554432),
        sha256: attachmentDigest(input.sha256),
      });
    }
    case "devWorkbench.uploadAttachmentPart": {
      exact(params, ["workspaceId", "attachmentId", "index", "content"]);
      const { content } = params;
      if (
        typeof content !== "string" ||
        !content.length ||
        content.length > 349528 ||
        content.length % 4 ||
        !/^[A-Za-z0-9+/]+={0,2}$/u.test(content)
      )
        throw invalid();
      return capability.uploadAttachmentPart(
        entityId(params.workspaceId),
        entityId(params.attachmentId),
        integer(params.index, 0, 127),
        content,
      );
    }
    case "devWorkbench.downloadAttachmentPart":
      exact(params, ["workspaceId", "attachmentId", "index"]);
      return capability.downloadAttachmentPart(
        entityId(params.workspaceId),
        entityId(params.attachmentId),
        integer(params.index, 0, 127),
      );
    case "devWorkbench.cancelAttachment":
      exact(params, ["workspaceId", "attachmentId"]);
      return capability.cancelAttachment(
        entityId(params.workspaceId),
        entityId(params.attachmentId),
      );
    case "devWorkbench.completeAttachment":
      exact(params, ["workspaceId", "attachmentId"]);
      return capability.completeAttachment(
        entityId(params.workspaceId),
        entityId(params.attachmentId),
      );
    case "devWorkbench.inspectAttachment":
      exact(params, ["workspaceId", "attachmentId"]);
      return capability.inspectAttachment(
        entityId(params.workspaceId),
        entityId(params.attachmentId),
      );
    case "devWorkbench.previewAttachment":
      exact(params, ["workspaceId", "target"]);
      return capability.previewAttachment(
        entityId(params.workspaceId),
        attachmentTarget(params.target),
      );
    case "devWorkbench.createReview": {
      exact(params, ["input"]);
      const r = record(params.input);
      exact(r, [
        "source",
        "requestId",
        "first",
        "last",
        "excerpt",
        "comment",
        "recipientAccountId",
        "minutes",
      ]);
      const first = integer(r.first, 1, 1048576),
        last = integer(r.last, first, 1048576);
      const { minutes, excerpt } = r;
      if (
        typeof excerpt !== "string" ||
        !excerpt.trim() ||
        excerpt.length > 16000 ||
        excerpt.includes("\\0") ||
        excerpt.includes("\\r") ||
        excerpt.split("\\n").length !== last - first + 1 ||
        (r.recipientAccountId === undefined) !== (minutes === undefined) ||
        (minutes !== undefined && minutes !== 15 && minutes !== 60 && minutes !== 1440)
      )
        throw invalid();
      return capability.createReview({
        source: reviewSource(r.source),
        requestId: parseRequestId(r.requestId),
        first,
        last,
        excerpt,
        comment: requiredText(r.comment, 2000),
        ...(minutes === undefined
          ? {}
          : { recipientAccountId: entityId(r.recipientAccountId), minutes }),
      });
    }
    case "devWorkbench.listReviews":
    case "devWorkbench.reviewThread": {
      const { direction } = params;
      if (direction !== "sent" && direction !== "received") throw invalid();
      if (method === "devWorkbench.listReviews") {
        exact(params, ["direction", "query"]);
        const q = record(params.query);
        exact(q, ["source", "beforeReviewId"]);
        if (direction === "received" && q.source !== undefined) throw invalid();
        return capability.listReviews(direction, {
          ...(q.source === undefined ? {} : { source: reviewSource(q.source) }),
          ...(q.beforeReviewId === undefined ? {} : { beforeReviewId: entityId(q.beforeReviewId) }),
        });
      }
      exact(params, ["direction", "reviewId", "input"]);
      const r = record(params.input);
      const { action } = r;
      if (
        action !== "reply" &&
        action !== "open" &&
        (direction !== "sent" ||
          (action !== "resolve" && action !== "reopen" && action !== "revoke"))
      )
        throw invalid();
      exact(r, ["action", "revision", ...(action === "reply" ? ["comment"] : [])]);
      return capability.reviewThread(direction, entityId(params.reviewId), {
        action,
        revision: integer(r.revision, 1, 2147483647),
        ...(action === "reply" ? { comment: requiredText(r.comment, 2000) } : {}),
      });
    }
    case "devWorkbench.createShare": {
      exact(params, ["input"]);
      const input = record(params.input);
      exact(input, ["requestId", "recipientAccountId", "minutes", "reference"]);
      const { requestId, minutes } = input;
      if (
        typeof requestId !== "string" ||
        !/^[a-f0-9]{32}$/u.test(requestId) ||
        (minutes !== 15 && minutes !== 60 && minutes !== 1440)
      )
        throw invalid();
      const reference = quoteReferences([input.reference], true)[0];
      if (!reference) throw invalid();
      return capability.createShare({
        requestId,
        minutes,
        recipientAccountId: entityId(input.recipientAccountId),
        reference,
      });
    }
    case "devWorkbench.viewShare":
    case "devWorkbench.listShares": {
      const { direction } = params;
      if (direction !== "sent" && direction !== "received") throw invalid();
      if (method === "devWorkbench.viewShare") {
        exact(params, ["direction", "shareId"]);
        return capability.viewShare(direction, entityId(params.shareId));
      }
      exact(params, ["direction", "beforeShareId"]);
      return capability.listShares(
        direction,
        params.beforeShareId === undefined ? undefined : entityId(params.beforeShareId),
      );
    }
    case "devWorkbench.revokeShare":
      exact(params, ["shareId"]);
      return capability.revokeShare(entityId(params.shareId));
    case "devWorkbench.previewQuote":
      exact(params, ["workspaceId", "target"]);
      return capability.previewQuote(entityId(params.workspaceId), quoteTarget(params.target));
    case "devWorkbench.inspectWorkspaceFile":
      exact(params, ["workspaceId", "path", "openRevision"]);
      return capability.inspectWorkspaceFile(
        entityId(params.workspaceId),
        sourceTarget({ path: params.path, kind: "file" }).path,
        params.openRevision === undefined ? undefined : attachmentDigest(params.openRevision),
      );
    case "devWorkbench.downloadWorkspacePart":
      exact(params, ["workspaceId", "path", "index", "sha256"]);
      return capability.downloadWorkspacePart(
        entityId(params.workspaceId),
        sourceTarget({ path: params.path, kind: "file" }).path,
        integer(params.index, 0, 127),
        attachmentDigest(params.sha256),
      );
    case "devWorkbench.previewSource":
      exact(params, ["workspaceId", "target"]);
      return capability.previewSource(entityId(params.workspaceId), sourceTarget(params.target));
    case "devWorkbench.nativeHistory":
    case "devWorkbench.previewHistory":
    case "devWorkbench.connectHistory": {
      const id = entityId(params.workspaceId);
      const engine = params.engine;
      if (engine !== "codex" && engine !== "agy") throw invalid();
      if (method === "devWorkbench.nativeHistory") {
        exact(params, ["workspaceId", "engine", "cursor"]);
        return capability.nativeHistory(id, engine, historyCursor(params.cursor));
      }
      exact(params, ["workspaceId", "engine", "input"]);
      const input = record(params.input);
      const cursor = historyCursor(input.cursor);
      const source = { externalId: historyId(input.externalId), ...(cursor ? { cursor } : {}) };
      if (method === "devWorkbench.previewHistory") {
        exact(input, ["externalId", "cursor"]);
        return capability.previewHistory(id, engine, source);
      }
      exact(input, [
        "externalId",
        "cursor",
        "revision",
        "clientRequestId",
        "action",
        "throughTurnId",
      ]);
      const { action, revision } = input;
      if (action !== "import" && action !== "fork") throw invalid();
      if (typeof revision !== "string" || !/^[0-9A-F]{64}$/.test(revision)) throw invalid();
      if (input.throughTurnId !== undefined && (engine !== "codex" || action !== "fork"))
        throw invalid();
      return capability.connectHistory(id, engine, {
        ...source,
        action,
        revision,
        clientRequestId: parseRequestId(input.clientRequestId),
        ...(input.throughTurnId !== undefined
          ? { throughTurnId: historyId(input.throughTurnId) }
          : {}),
      });
    }
    case "devWorkbench.compactSession":
      exact(params, ["sessionId", "clientRequestId", "expectedSequence"]);
      return capability.compactSession(
        entityId(params.sessionId),
        parseRequestId(params.clientRequestId),
        integer(params.expectedSequence, 1, Number.MAX_SAFE_INTEGER),
      );
    case "devWorkbench.sessionDetail":
      exact(params, ["sessionId"]);
      return capability.sessionDetail(entityId(params.sessionId));
    case "devWorkbench.handoffSession": {
      exact(params, ["sessionId", "input"]);
      const id = entityId(params.sessionId),
        r = record(params.input);
      exact(r, [
        "sourceEngine",
        "engine",
        "model",
        "effort",
        "prompt",
        "reference",
        "clientRequestId",
        "expectedSequence",
      ]);
      const { sourceEngine, engine, effort } = r;
      const model = requiredText(r.model, 256),
        reference = quoteReferences([r.reference], true)[0],
        expectedSequence = integer(r.expectedSequence, 1, Number.MAX_SAFE_INTEGER);
      if (
        (sourceEngine !== "agy" && sourceEngine !== "codex" && sourceEngine !== "custom") ||
        (engine !== "agy" && engine !== "codex" && engine !== "custom") ||
        sourceEngine === engine ||
        (engine === "custom" && (effort !== undefined || !/^[A-F0-9]{64}$/u.test(model))) ||
        (effort !== undefined && !validEfforts.has(effort as DesktopDevEffortLevel)) ||
        !reference ||
        reference.sessionId !== id ||
        reference.endSequence > expectedSequence
      )
        throw invalid();
      return capability.handoffSession(id, {
        sourceEngine,
        engine,
        model,
        ...(effort === undefined ? {} : { effort: effort as DesktopDevEffortLevel }),
        reference,
        expectedSequence,
        prompt: requiredText(r.prompt, 64000),
        clientRequestId: parseRequestId(r.clientRequestId),
      });
    }
    case "devWorkbench.sendTurn":
      exact(params, ["sessionId", "input"]);
      return capability.sendTurn(entityId(params.sessionId), parseSendTurnInput(params.input));
    case "devWorkbench.taskCenter": {
      exact(params, ["query"]);
      const query = record(params.query);
      exact(query, ["page", "pageSize", "scope", "goals", "custom", "noticeEventId"]);
      const { scope, goals, custom } = query;
      if (
        typeof goals !== "boolean" ||
        typeof custom !== "boolean" ||
        (scope !== "active" &&
          scope !== "approval" &&
          scope !== "running" &&
          scope !== "queue" &&
          scope !== "goals" &&
          scope !== "complete" &&
          scope !== "notice") ||
        (scope !== "notice" && query.noticeEventId !== undefined) ||
        (!goals && (scope === "goals" || scope === "complete"))
      )
        throw invalid();
      return capability.taskCenter({
        ...(scope === "notice" ? { noticeEventId: entityId(query.noticeEventId) } : {}),
        scope,
        goals,
        custom,
        page: integer(query.page, 1, 10000000),
        pageSize: integer(query.pageSize, 1, 100),
      });
    }
    case "devWorkbench.mergeTeam":
      exact(params, ["projectId", "command"]);
      return capability.mergeTeam(entityId(params.projectId), mergeCommand(params.command));
    case "devWorkbench.projectTeam":
      exact(params, ["projectId", "command"]);
      return capability.projectTeam(entityId(params.projectId), teamCommand(params.command));
    case "devWorkbench.sessionGoal":
      exact(params, ["sessionId", "command"]);
      return capability.sessionGoal(entityId(params.sessionId), goalCommand(params.command));
    case "devWorkbench.advanceGoal":
      exact(params, [
        "sessionId",
        "clientRequestId",
        "goalRevision",
        "expectedSequence",
        "automatic",
        "teamRevision",
      ]);
      if (typeof params.automatic !== "boolean") throw invalid();
      return capability.advanceGoal(
        entityId(params.sessionId),
        parseRequestId(params.clientRequestId),
        integer(params.goalRevision, 1, 2147483647),
        integer(params.expectedSequence, 0, Number.MAX_SAFE_INTEGER),
        params.automatic,
        ...(params.teamRevision === undefined ? [] : [integer(params.teamRevision, 1, 2147483647)]),
      );
    case "devWorkbench.turnQueue":
      exact(params, ["sessionId", "command"]);
      return capability.turnQueue(entityId(params.sessionId), parseQueueCommand(params.command));
    case "devWorkbench.dispatchQueuedTurn":
      exact(params, ["sessionId", "clientRequestId", "queueRevision", "expectedSequence"]);
      return capability.dispatchQueuedTurn(
        entityId(params.sessionId),
        parseRequestId(params.clientRequestId),
        integer(params.queueRevision, 1, 2147483647),
        integer(params.expectedSequence, 0, Number.MAX_SAFE_INTEGER),
      );
    case "devWorkbench.answerInput":
      exact(params, ["sessionId", "inputId", "answers"]);
      return capability.answerInput(
        entityId(params.sessionId),
        parseRequestId(params.inputId),
        parseAnswers(params.answers),
      );
    case "devWorkbench.steerTurn":
      exact(params, ["sessionId", "turnId", "clientRequestId", "prompt"]);
      return capability.steerTurn(
        entityId(params.sessionId),
        entityId(params.turnId),
        parseRequestId(params.clientRequestId),
        requiredText(params.prompt, 64000),
      );
    case "devWorkbench.interruptSession":
      exact(params, ["sessionId"]);
      return capability.interruptSession(entityId(params.sessionId));
    case "devWorkbench.previewTask":
    case "devWorkbench.previewEdit":
      exact(params, ["sessionId", "approvalId"]);
      if (typeof params.approvalId !== "string" || !/^[a-f0-9]{32}$/.test(params.approvalId))
        throw invalid();
      if (method === "devWorkbench.previewTask")
        return capability.previewTask(entityId(params.sessionId), params.approvalId);
      return capability.previewEdit(entityId(params.sessionId), params.approvalId);
    case "devWorkbench.forge":
      exact(params, ["workspaceId", "query"]);
      return capability.forge(entityId(params.workspaceId), forgeQuery(params.query));
    case "devWorkbench.writeForge":
      exact(params, ["workspaceId", "command"]);
      return capability.writeForge(entityId(params.workspaceId), forgeCommand(params.command));
    case "devWorkbench.projectKnowledge":
      exact(params, ["workspaceId", "projectId", "command"]);
      return capability.projectKnowledge(
        entityId(params.workspaceId),
        entityId(params.projectId),
        knowledgeCommand(params.command),
      );
    case "devWorkbench.liveSessionBrowser":
      exact(params, ["sessionId", "workspaceId", "approvalId", "command"]);
      return capability.liveSessionBrowser(
        entityId(params.sessionId),
        entityId(params.workspaceId),
        parseRequestId(params.approvalId),
        liveCommand(params.command),
      );
    case "devWorkbench.liveBrowser":
      exact(params, ["workspaceId", "clientRequestId", "command"]);
      return capability.liveBrowser(
        entityId(params.workspaceId),
        parseRequestId(params.clientRequestId),
        liveCommand(params.command),
      );
    case "devWorkbench.runBrowser": {
      exact(params, ["workspaceId", "clientRequestId", "plan"]);
      return capability.runBrowser(
        entityId(params.workspaceId),
        parseRequestId(params.clientRequestId),
        browserPlan(params.plan),
      );
    }
    case "devWorkbench.approveBrowser": {
      exact(params, ["sessionId", "approvalId", "plan"]);
      if (typeof params.approvalId !== "string" || !/^[a-f0-9]{32}$/.test(params.approvalId))
        throw invalid();
      return capability.approveBrowser(
        entityId(params.sessionId),
        params.approvalId,
        browserPlan(params.plan),
      );
    }
    case "devWorkbench.approveAction": {
      exact(params, ["sessionId", "approvalId", "approved", "reason", "editRevision", "task"]);
      if (typeof params.approvalId !== "string" || !tokenIdPattern.test(params.approvalId))
        throw invalid();
      if (typeof params.approved !== "boolean") throw invalid();
      if (params.task !== undefined) {
        const task = record(params.task);
        exact(task, ["revision", "shareOutput"]);
        if (
          !params.approved ||
          params.editRevision !== undefined ||
          !/^[a-f0-9]{32}$/.test(params.approvalId) ||
          typeof task.revision !== "string" ||
          !/^[A-F0-9]{64}$/.test(task.revision) ||
          typeof task.shareOutput !== "boolean"
        )
          throw invalid();
        return capability.approveAction(
          entityId(params.sessionId),
          params.approvalId,
          true,
          params.reason === undefined ? undefined : requiredText(params.reason, 1000),
          undefined,
          { revision: task.revision, shareOutput: task.shareOutput },
        );
      }
      if (params.editRevision !== undefined) {
        if (
          !params.approved ||
          typeof params.editRevision !== "string" ||
          !/^[A-F0-9]{64}$/.test(params.editRevision)
        )
          throw invalid();
        return capability.approveAction(
          entityId(params.sessionId),
          params.approvalId,
          true,
          params.reason === undefined ? undefined : requiredText(params.reason, 1000),
          params.editRevision,
        );
      }
      if (params.reason !== undefined) {
        const reason = requiredText(params.reason, 1000);
        return capability.approveAction(
          entityId(params.sessionId),
          params.approvalId,
          params.approved,
          reason,
        );
      }
      return capability.approveAction(
        entityId(params.sessionId),
        params.approvalId,
        params.approved,
      );
    }
    case "devWorkbench.sessionEvents": {
      exact(params, ["sessionId", "afterSeq"]);
      const sessionId = entityId(params.sessionId);
      const afterSeq =
        params.afterSeq === undefined ? undefined : integer(params.afterSeq, 0, 10_000_000);
      return afterSeq === undefined
        ? capability.sessionEvents(sessionId)
        : capability.sessionEvents(sessionId, afterSeq);
    }
    case "devWorkbench.streamSession": {
      exact(params, ["sessionId", "afterSeq", "streamId"]);
      const sessionId = entityId(params.sessionId);
      const afterSeq =
        params.afterSeq === undefined ? undefined : integer(params.afterSeq, 0, 10_000_000);
      let streamId: string | undefined;
      if (params.streamId !== undefined) {
        if (typeof params.streamId !== "string" || !tokenIdPattern.test(params.streamId))
          throw invalid();
        streamId = params.streamId;
      }
      return capability.streamSession(sessionId, afterSeq, streamId);
    }
    case "devWorkbench.stopSessionStream": {
      exact(params, ["streamId"]);
      if (typeof params.streamId !== "string" || !tokenIdPattern.test(params.streamId))
        throw invalid();
      return capability.stopSessionStream(params.streamId);
    }
    case "devWorkbench.maintenanceSettings":
      exact(params, []);
      return capability.maintenanceSettings();
    case "devWorkbench.updateMaintenanceSettings": {
      exact(params, ["input"]);
      const input = record(params.input);
      exact(input, [
        "goalScheduleEnabled",
        "goalScheduleIntervalSeconds",
        "attachmentCleanupEnabled",
        "attachmentCleanupIntervalSeconds",
        "partitionsEnabled",
        "deliveryHistoryRetentionDays",
        "partitionScheduleKind",
        "partitionIntervalSeconds",
        "partitionCronExpression",
        "timeZoneId",
        "revision",
      ]);
      if (
        typeof input.goalScheduleEnabled !== "boolean" ||
        typeof input.attachmentCleanupEnabled !== "boolean" ||
        typeof input.partitionsEnabled !== "boolean" ||
        (input.partitionScheduleKind !== "interval" && input.partitionScheduleKind !== "cron")
      )
        throw invalid();
      const cron =
        input.partitionCronExpression === null || input.partitionCronExpression === ""
          ? null
          : requiredText(input.partitionCronExpression, 200);
      const revision =
        input.revision === undefined || input.revision === null || input.revision === ""
          ? null
          : requiredText(input.revision, 40);
      return capability.updateMaintenanceSettings({
        goalScheduleEnabled: input.goalScheduleEnabled,
        goalScheduleIntervalSeconds: integer(input.goalScheduleIntervalSeconds, 5, 3600),
        attachmentCleanupEnabled: input.attachmentCleanupEnabled,
        attachmentCleanupIntervalSeconds: integer(
          input.attachmentCleanupIntervalSeconds,
          60,
          86_400,
        ),
        partitionsEnabled: input.partitionsEnabled,
        deliveryHistoryRetentionDays: integer(input.deliveryHistoryRetentionDays, 1, 3650),
        partitionScheduleKind: input.partitionScheduleKind,
        partitionIntervalSeconds: integer(input.partitionIntervalSeconds, 60, 31_536_000),
        partitionCronExpression: cron,
        timeZoneId: requiredText(input.timeZoneId, 100),
        revision,
      });
    }
    default:
      throw invalid();
  }
}
