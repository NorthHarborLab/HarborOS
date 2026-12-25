import type {
  DesktopDevDapAdapterItem,
  DesktopDevDapAdapterList,
  DesktopDevEditorCopyFromHostResult,
  DesktopDevEditorDeleteEntryResult,
  DesktopDevEditorEntryKind,
  DesktopDevEditorEntryMutationResult,
  DesktopDevEditorFile,
  DesktopDevEditorFileDiff,
  DesktopDevEditorInspectResult,
  DesktopDevEditorLineEnding,
  DesktopDevEditorReplaceResult,
  DesktopDevEditorSearchFileMatch,
  DesktopDevEditorSearchLineMatch,
  DesktopDevEditorSearchResult,
  DesktopDevEditorTreeEntry,
  DesktopDevEditorTreeResult,
  DesktopDevEditorUploadFileResult,
  DesktopDevEditorWorkspaceItem,
  DesktopDevEditorWorkspaceList,
  DesktopDevEditorWriteFileResult,
  DesktopDevIdeWebSocketTicket,
  DesktopDevLspServerItem,
  DesktopDevLspServerList,
  DesktopDevSolutionBuildResult,
  DesktopDevSolutionDiagnostic,
  DesktopDevSolutionFile,
  DesktopDevSolutionInspectResult,
  DesktopDevSolutionMutationResult,
  DesktopDevSolutionPackage,
  DesktopDevSolutionProject,
  DesktopDevSolutionTestCase,
  DesktopDevSolutionTestResult,
} from "@desktop/contracts";

function asRecord(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) {
    throw new Error("代码编辑器响应格式无效");
  }
  return value as Record<string, unknown>;
}

function asString(value: unknown): string {
  if (typeof value !== "string") throw new Error("代码编辑器响应字符串字段无效");
  return value;
}

function asNullableString(value: unknown): string | null {
  if (value === null || value === undefined) return null;
  return asString(value);
}

function asIdString(value: unknown): string {
  if (typeof value === "string" && value.length > 0) return value;
  if (typeof value === "number" && Number.isSafeInteger(value)) return String(value);
  throw new Error("代码编辑器响应标识字段无效");
}

function asNullableIdString(value: unknown): string | null {
  if (value === null || value === undefined) return null;
  return asIdString(value);
}

function asNumber(value: unknown): number {
  if (typeof value === "number" && Number.isFinite(value)) return value;
  if (typeof value === "string" && /^-?\d+(?:\.\d+)?$/.test(value)) return Number(value);
  throw new Error("代码编辑器响应数值字段无效");
}

function asBool(value: unknown): boolean {
  if (typeof value !== "boolean") throw new Error("代码编辑器响应布尔字段无效");
  return value;
}

function parseEntryKind(value: unknown): DesktopDevEditorEntryKind {
  const raw = asString(value).toLowerCase();
  if (raw === "file" || raw === "directory") return raw;
  throw new Error(`不支持的目录项类型: ${raw}`);
}

function parseLineEnding(value: unknown): DesktopDevEditorLineEnding {
  if (typeof value === "string" && value.toLowerCase() === "crlf") return "crlf";
  return "lf";
}

function parseWorkspaceItem(value: unknown): DesktopDevEditorWorkspaceItem {
  const r = asRecord(value);
  return {
    projectId: asIdString(r.projectId),
    projectName: asString(r.projectName),
    workspaceId: asIdString(r.workspaceId),
    workspaceName: asString(r.workspaceName),
    rootPath: asString(r.rootPath),
    branch: asNullableString(r.branch),
    isPrimary: r.isPrimary === undefined ? false : asBool(r.isPrimary),
  };
}

export function parseDevEditorWorkspaceList(value: unknown): DesktopDevEditorWorkspaceList {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("编辑器工作区列表响应无效");
  const items = r.items.map(parseWorkspaceItem);
  return {
    canWrite: r.canWrite === undefined ? false : asBool(r.canWrite),
    items,
    total: r.total === undefined ? items.length : asNumber(r.total),
  };
}

export function parseDevEditorInspectResult(value: unknown): DesktopDevEditorInspectResult {
  const r = asRecord(value);
  return {
    rootPath: asString(r.rootPath),
    name: asString(r.name),
    isGitRepository: r.isGitRepository === undefined ? false : asBool(r.isGitRepository),
    branch: asNullableString(r.branch),
    canWrite: r.canWrite === undefined ? false : asBool(r.canWrite),
    matchedProjectId: asNullableIdString(r.matchedProjectId),
    matchedWorkspaceId: asNullableIdString(r.matchedWorkspaceId),
  };
}

function parseTreeEntry(value: unknown): DesktopDevEditorTreeEntry {
  const r = asRecord(value);
  const kind = parseEntryKind(r.kind);
  return {
    name: asString(r.name),
    relativePath: asString(r.relativePath),
    kind,
    sizeBytes: r.sizeBytes === undefined || r.sizeBytes === null ? 0 : asNumber(r.sizeBytes),
    updatedAt: r.updatedAt === undefined || r.updatedAt === null ? "" : asString(r.updatedAt),
    gitStatus: asNullableString(r.gitStatus),
    isIgnored: r.isIgnored === undefined ? false : asBool(r.isIgnored),
    hasChildren: r.hasChildren === undefined ? kind === "directory" : asBool(r.hasChildren),
  };
}

export function parseDevEditorTreeResult(value: unknown): DesktopDevEditorTreeResult {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("编辑器目录树响应无效");
  return {
    rootPath: asString(r.rootPath),
    relativePath:
      r.relativePath === undefined || r.relativePath === null ? "" : asString(r.relativePath),
    branch: asNullableString(r.branch),
    items: r.items.map(parseTreeEntry),
  };
}

export function parseDevEditorFile(value: unknown): DesktopDevEditorFile {
  const r = asRecord(value);
  const isBinary = r.isBinary === undefined ? false : asBool(r.isBinary);
  const isTooLarge = r.isTooLarge === undefined ? false : asBool(r.isTooLarge);
  return {
    rootPath: asString(r.rootPath),
    relativePath: asString(r.relativePath),
    name: asString(r.name),
    language: typeof r.language === "string" && r.language ? r.language : "plaintext",
    content: r.content === undefined || r.content === null ? "" : asString(r.content),
    etag: r.etag === undefined || r.etag === null ? "" : asString(r.etag),
    lineEnding: parseLineEnding(r.lineEnding),
    sizeBytes: asNumber(r.sizeBytes),
    isBinary,
    isTooLarge,
    readOnly: r.readOnly === undefined ? isBinary || isTooLarge : asBool(r.readOnly),
    gitStatus: asNullableString(r.gitStatus),
    updatedAt: r.updatedAt === undefined || r.updatedAt === null ? "" : asString(r.updatedAt),
  };
}

export function parseDevEditorWriteFileResult(value: unknown): DesktopDevEditorWriteFileResult {
  const r = asRecord(value);
  return {
    relativePath: asString(r.relativePath),
    etag: asString(r.etag),
    sizeBytes: asNumber(r.sizeBytes),
    updatedAt: r.updatedAt === undefined || r.updatedAt === null ? "" : asString(r.updatedAt),
  };
}

export function parseDevEditorFileDiff(value: unknown): DesktopDevEditorFileDiff {
  const r = asRecord(value);
  return {
    relativePath: asString(r.relativePath),
    language: typeof r.language === "string" && r.language ? r.language : "plaintext",
    headExists: asBool(r.headExists),
    originalContent:
      r.originalContent === undefined || r.originalContent === null
        ? ""
        : asString(r.originalContent),
    modifiedContent:
      r.modifiedContent === undefined || r.modifiedContent === null
        ? ""
        : asString(r.modifiedContent),
    etag: r.etag === undefined || r.etag === null ? "" : asString(r.etag),
  };
}

export function parseDevEditorEntryMutationResult(
  value: unknown,
): DesktopDevEditorEntryMutationResult {
  const r = asRecord(value);
  return {
    relativePath: asString(r.relativePath),
    kind: parseEntryKind(r.kind),
  };
}

export function parseDevEditorDeleteEntryResult(value: unknown): DesktopDevEditorDeleteEntryResult {
  const r = asRecord(value);
  return {
    deleted: r.deleted === undefined ? true : asBool(r.deleted),
    relativePath: asString(r.relativePath),
  };
}

function parseSearchLineMatch(value: unknown): DesktopDevEditorSearchLineMatch {
  const r = asRecord(value);
  return {
    line: asNumber(r.line),
    column: asNumber(r.column),
    matchLength: asNumber(r.matchLength),
    lineText: asString(r.lineText),
  };
}

function parseSearchFileMatch(value: unknown): DesktopDevEditorSearchFileMatch {
  const r = asRecord(value);
  if (!Array.isArray(r.matches)) throw new Error("编辑器文件搜索匹配列表无效");
  return {
    relativePath: asString(r.relativePath),
    language: typeof r.language === "string" && r.language ? r.language : "plaintext",
    matches: r.matches.map(parseSearchLineMatch),
  };
}

export function parseDevEditorSearchResult(value: unknown): DesktopDevEditorSearchResult {
  const r = asRecord(value);
  if (!Array.isArray(r.files)) throw new Error("编辑器全文搜索结果无效");
  return {
    query: asString(r.query),
    filesMatched: asNumber(r.filesMatched),
    totalMatches: asNumber(r.totalMatches),
    truncated: r.truncated === undefined ? false : asBool(r.truncated),
    durationMs: r.durationMs === undefined ? 0 : asNumber(r.durationMs),
    files: r.files.map(parseSearchFileMatch),
  };
}

export function parseDevEditorReplaceResult(value: unknown): DesktopDevEditorReplaceResult {
  const r = asRecord(value);
  return {
    filesModified: asNumber(r.filesModified),
    replacementsCount: asNumber(r.replacementsCount),
    modifiedPaths: Array.isArray(r.modifiedPaths) ? r.modifiedPaths.map(asString) : [],
  };
}

export function parseDevEditorUploadFileResult(value: unknown): DesktopDevEditorUploadFileResult {
  const r = asRecord(value);
  return {
    relativePath: asString(r.relativePath),
    sizeBytes: asNumber(r.sizeBytes),
    updatedAt: r.updatedAt === undefined || r.updatedAt === null ? "" : asString(r.updatedAt),
  };
}

export function parseDevEditorCopyFromHostResult(
  value: unknown,
): DesktopDevEditorCopyFromHostResult {
  const r = asRecord(value);
  const copiedPaths = Array.isArray(r.copiedPaths) ? r.copiedPaths.map(asString) : [];
  return {
    copiedPaths,
    copiedCount: r.copiedCount === undefined ? copiedPaths.length : asNumber(r.copiedCount),
  };
}

function parseSolutionFile(value: unknown): DesktopDevSolutionFile {
  const r = asRecord(value);
  return {
    name: asString(r.name),
    relativePath: asString(r.relativePath),
    format: asString(r.format),
    projectPaths: Array.isArray(r.projectPaths) ? r.projectPaths.map(asString) : [],
  };
}

function parseSolutionPackage(value: unknown): DesktopDevSolutionPackage {
  const r = asRecord(value);
  return {
    id: asString(r.id),
    version: r.version === undefined || r.version === null ? "" : asString(r.version),
  };
}

function parseSolutionProject(value: unknown): DesktopDevSolutionProject {
  const r = asRecord(value);
  return {
    name: asString(r.name),
    relativePath: asString(r.relativePath),
    folder: asNullableString(r.folder),
    sdk: r.sdk === undefined || r.sdk === null ? "" : asString(r.sdk),
    targetFramework:
      r.targetFramework === undefined || r.targetFramework === null
        ? ""
        : asString(r.targetFramework),
    outputType:
      r.outputType === undefined || r.outputType === null ? "Library" : asString(r.outputType),
    isTestProject: r.isTestProject === undefined ? false : asBool(r.isTestProject),
    projectReferences: Array.isArray(r.projectReferences) ? r.projectReferences.map(asString) : [],
    packages: Array.isArray(r.packages) ? r.packages.map(parseSolutionPackage) : [],
  };
}

export function parseDevSolutionInspectResult(value: unknown): DesktopDevSolutionInspectResult {
  const r = asRecord(value);
  return {
    rootPath: asString(r.rootPath),
    dotnetVersion: asNullableString(r.dotnetVersion),
    solutions: Array.isArray(r.solutions) ? r.solutions.map(parseSolutionFile) : [],
    projects: Array.isArray(r.projects) ? r.projects.map(parseSolutionProject) : [],
  };
}

function parseSolutionDiagnostic(value: unknown): DesktopDevSolutionDiagnostic {
  const r = asRecord(value);
  const sev = asString(r.severity).toLowerCase() === "error" ? "error" : "warning";
  return {
    severity: sev,
    code: r.code === undefined || r.code === null ? "" : asString(r.code),
    message: asString(r.message),
    relativePath:
      r.relativePath === undefined || r.relativePath === null ? "" : asString(r.relativePath),
    line: r.line === undefined ? 0 : asNumber(r.line),
    column: r.column === undefined ? 0 : asNumber(r.column),
  };
}

export function parseDevSolutionBuildResult(value: unknown): DesktopDevSolutionBuildResult {
  const r = asRecord(value);
  return {
    target: asString(r.target),
    succeeded: asBool(r.succeeded),
    exitCode: asNumber(r.exitCode),
    durationMs: r.durationMs === undefined ? 0 : asNumber(r.durationMs),
    errorCount: r.errorCount === undefined ? 0 : asNumber(r.errorCount),
    warningCount: r.warningCount === undefined ? 0 : asNumber(r.warningCount),
    diagnostics: Array.isArray(r.diagnostics) ? r.diagnostics.map(parseSolutionDiagnostic) : [],
    output: r.output === undefined || r.output === null ? "" : asString(r.output),
  };
}

function parseSolutionTestCase(value: unknown): DesktopDevSolutionTestCase {
  const r = asRecord(value);
  const raw = asString(r.outcome).toLowerCase();
  const outcome = raw === "passed" ? "passed" : raw === "failed" ? "failed" : "skipped";
  return {
    name: asString(r.name),
    outcome,
    durationMs: r.durationMs === undefined ? 0 : asNumber(r.durationMs),
    errorMessage: asNullableString(r.errorMessage),
    stackTrace: asNullableString(r.stackTrace),
  };
}

export function parseDevSolutionTestResult(value: unknown): DesktopDevSolutionTestResult {
  const r = asRecord(value);
  return {
    target: asString(r.target),
    succeeded: asBool(r.succeeded),
    exitCode: asNumber(r.exitCode),
    durationMs: r.durationMs === undefined ? 0 : asNumber(r.durationMs),
    total: r.total === undefined ? 0 : asNumber(r.total),
    passed: r.passed === undefined ? 0 : asNumber(r.passed),
    failed: r.failed === undefined ? 0 : asNumber(r.failed),
    skipped: r.skipped === undefined ? 0 : asNumber(r.skipped),
    cases: Array.isArray(r.cases) ? r.cases.map(parseSolutionTestCase) : [],
    output: r.output === undefined || r.output === null ? "" : asString(r.output),
  };
}

export function parseDevSolutionMutationResult(value: unknown): DesktopDevSolutionMutationResult {
  const r = asRecord(value);
  return {
    action: asString(r.action),
    summary: r.summary === undefined || r.summary === null ? "" : asString(r.summary),
    output: r.output === undefined || r.output === null ? "" : asString(r.output),
  };
}

function parseLspServerItem(value: unknown): DesktopDevLspServerItem {
  const r = asRecord(value);
  return {
    languageId: asString(r.languageId),
    serverId: asString(r.serverId),
    displayName: asString(r.displayName),
    available: asBool(r.available),
    binaryPath: asNullableString(r.binaryPath),
    installHint:
      r.installHint === undefined || r.installHint === null ? "" : asString(r.installHint),
  };
}

export function parseDevLspServerList(value: unknown): DesktopDevLspServerList {
  const r = asRecord(value);
  return {
    items: Array.isArray(r.items) ? r.items.map(parseLspServerItem) : [],
  };
}

function parseDapAdapterItem(value: unknown): DesktopDevDapAdapterItem {
  const r = asRecord(value);
  return {
    adapterId: asString(r.adapterId),
    displayName: asString(r.displayName),
    languages: Array.isArray(r.languages) ? r.languages.map(asString) : [],
    available: asBool(r.available),
    binaryPath: asNullableString(r.binaryPath),
    installHint:
      r.installHint === undefined || r.installHint === null ? "" : asString(r.installHint),
  };
}

export function parseDevDapAdapterList(value: unknown): DesktopDevDapAdapterList {
  const r = asRecord(value);
  return {
    items: Array.isArray(r.items) ? r.items.map(parseDapAdapterItem) : [],
  };
}

export function parseDevIdeWebSocketTicket(value: unknown): DesktopDevIdeWebSocketTicket {
  const r = asRecord(value);
  const protocol = asString(r.protocol).toLowerCase() === "dap" ? "dap" : "lsp";
  return {
    ticket: asString(r.ticket),
    wsPath: asString(r.wsPath),
    wsUrl: asString(r.wsUrl),
    protocol,
    id: asString(r.id),
    displayName: asString(r.displayName),
    expiresAt: asString(r.expiresAt),
  };
}
