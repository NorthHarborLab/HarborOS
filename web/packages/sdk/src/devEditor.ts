import type {
  DesktopDevDapTicketInput,
  DesktopDevEditor,
  DesktopDevEditorCopyFromHostInput,
  DesktopDevEditorCreateEntryInput,
  DesktopDevEditorDeleteEntryInput,
  DesktopDevEditorEntryKind,
  DesktopDevEditorLineEnding,
  DesktopDevEditorMethod,
  DesktopDevEditorRenameEntryInput,
  DesktopDevEditorReplaceInput,
  DesktopDevEditorSearchInput,
  DesktopDevEditorTreeQuery,
  DesktopDevEditorUploadFileInput,
  DesktopDevEditorWriteFileInput,
  DesktopDevLspTicketInput,
  DesktopDevSolutionBuildInput,
  DesktopDevSolutionPackageInput,
  DesktopDevSolutionReferenceInput,
  DesktopDevSolutionTestInput,
} from "@desktop/contracts";

const MAX_CONTENT_CHARS = 8 * 1024 * 1024;
const defined = <T extends object>(value: T): T =>
  Object.fromEntries(Object.entries(value).filter(([, item]) => item !== undefined)) as T;

function invalid(): Error {
  return Object.assign(new Error("代码编辑器请求参数无效"), {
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

function parseRootPath(value: unknown): string {
  if (
    typeof value !== "string" ||
    !value.trim() ||
    value.length > 1024 ||
    !value.trim().startsWith("/") ||
    /[\0\r\n]/.test(value)
  ) {
    throw invalid();
  }
  return value.trim();
}

function parseRelativePath(value: unknown, allowEmpty = false): string {
  if (typeof value !== "string" || value.length > 1024 || /[\0\r\n\\]/.test(value)) {
    throw invalid();
  }
  const normalized = value.trim();
  if (!normalized) {
    if (allowEmpty) return "";
    throw invalid();
  }
  if (normalized.startsWith("/") || normalized.split("/").includes("..")) {
    throw invalid();
  }
  return normalized;
}

function parseContentText(value: unknown, maxLength = MAX_CONTENT_CHARS): string {
  if (typeof value !== "string" || value.length > maxLength || value.includes("\0")) {
    throw invalid();
  }
  return value;
}

function parseOptionalNullableText(value: unknown, maxLength: number): string | null | undefined {
  if (value === undefined) return undefined;
  if (value === null) return null;
  if (typeof value !== "string" || value.length > maxLength || /[\0\r\n]/.test(value)) {
    throw invalid();
  }
  return value;
}

function parseTreeQuery(value: unknown): DesktopDevEditorTreeQuery {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["rootPath", "relativePath", "includeIgnored"]);
  const result: DesktopDevEditorTreeQuery = {
    rootPath: parseRootPath(source.rootPath),
  };
  if (source.relativePath !== undefined) {
    result.relativePath = parseRelativePath(source.relativePath, true);
  }
  if (source.includeIgnored !== undefined) {
    if (typeof source.includeIgnored !== "boolean") throw invalid();
    result.includeIgnored = source.includeIgnored;
  }
  return result;
}

function parseWriteFileInput(value: unknown): DesktopDevEditorWriteFileInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["rootPath", "relativePath", "content", "expectedEtag", "lineEnding"]);
  const result: DesktopDevEditorWriteFileInput = {
    rootPath: parseRootPath(source.rootPath),
    relativePath: parseRelativePath(source.relativePath),
    content: parseContentText(source.content),
  };
  if (source.expectedEtag !== undefined) {
    if (source.expectedEtag === null || source.expectedEtag === "") {
      result.expectedEtag = null;
    } else if (
      typeof source.expectedEtag === "string" &&
      source.expectedEtag.length <= 128 &&
      !/[\0\r\n\s]/.test(source.expectedEtag)
    ) {
      result.expectedEtag = source.expectedEtag;
    } else {
      throw invalid();
    }
  }
  if (source.lineEnding !== undefined) {
    if (source.lineEnding === null) {
      result.lineEnding = null;
    } else if (source.lineEnding === "lf" || source.lineEnding === "crlf") {
      result.lineEnding = source.lineEnding as DesktopDevEditorLineEnding;
    } else {
      throw invalid();
    }
  }
  return result;
}

function parseCreateEntryInput(value: unknown): DesktopDevEditorCreateEntryInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["rootPath", "relativePath", "kind", "initialContent"]);
  if (source.kind !== "file" && source.kind !== "directory") throw invalid();
  const result: DesktopDevEditorCreateEntryInput = {
    rootPath: parseRootPath(source.rootPath),
    relativePath: parseRelativePath(source.relativePath),
    kind: source.kind as DesktopDevEditorEntryKind,
  };
  if (source.initialContent !== undefined) {
    result.initialContent =
      source.initialContent === null ? null : parseContentText(source.initialContent);
  }
  return result;
}

function parseRenameEntryInput(value: unknown): DesktopDevEditorRenameEntryInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["rootPath", "fromRelativePath", "toRelativePath"]);
  return {
    rootPath: parseRootPath(source.rootPath),
    fromRelativePath: parseRelativePath(source.fromRelativePath),
    toRelativePath: parseRelativePath(source.toRelativePath),
  };
}

function parseDeleteEntryInput(value: unknown): DesktopDevEditorDeleteEntryInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["rootPath", "relativePath"]);
  const relativePath = parseRelativePath(source.relativePath);
  if (relativePath === ".git" || relativePath.startsWith(".git/")) throw invalid();
  return {
    rootPath: parseRootPath(source.rootPath),
    relativePath,
  };
}

function parseSingleFileName(value: unknown): string {
  if (typeof value !== "string" || !value.trim() || value.length > 255) throw invalid();
  const name = value.trim();
  if (name === "." || name === ".." || name === ".git" || /[/\\\0\r\n]/.test(name)) {
    throw invalid();
  }
  return name;
}

function parseUploadFileInput(value: unknown): DesktopDevEditorUploadFileInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["rootPath", "relativeDirectory", "fileName", "contentBase64", "overwrite"]);
  if (
    typeof source.contentBase64 !== "string" ||
    source.contentBase64.length > MAX_CONTENT_CHARS ||
    /[\0\r\n]/.test(source.contentBase64)
  ) {
    throw invalid();
  }
  const result: DesktopDevEditorUploadFileInput = {
    rootPath: parseRootPath(source.rootPath),
    fileName: parseSingleFileName(source.fileName),
    contentBase64: source.contentBase64,
  };
  if (source.relativeDirectory !== undefined) {
    result.relativeDirectory =
      source.relativeDirectory === null ? null : parseRelativePath(source.relativeDirectory, true);
  }
  if (source.overwrite !== undefined) {
    if (typeof source.overwrite !== "boolean") throw invalid();
    result.overwrite = source.overwrite;
  }
  return result;
}

function parseCopyFromHostInput(value: unknown): DesktopDevEditorCopyFromHostInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, [
    "rootPath",
    "targetDirectory",
    "sourceRootPath",
    "sourceRelativePaths",
    "overwrite",
  ]);
  if (
    !Array.isArray(source.sourceRelativePaths) ||
    source.sourceRelativePaths.length === 0 ||
    source.sourceRelativePaths.length > 100
  ) {
    throw invalid();
  }
  const result: DesktopDevEditorCopyFromHostInput = {
    rootPath: parseRootPath(source.rootPath),
    sourceRootPath: parseRootPath(source.sourceRootPath),
    sourceRelativePaths: source.sourceRelativePaths.map((item) => parseRelativePath(item)),
  };
  if (source.targetDirectory !== undefined) {
    result.targetDirectory =
      source.targetDirectory === null ? null : parseRelativePath(source.targetDirectory, true);
  }
  if (source.overwrite !== undefined) {
    if (typeof source.overwrite !== "boolean") throw invalid();
    result.overwrite = source.overwrite;
  }
  return result;
}

function parseSearchInput(value: unknown): DesktopDevEditorSearchInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, [
    "rootPath",
    "query",
    "isRegex",
    "caseSensitive",
    "wholeWord",
    "includePattern",
    "excludePattern",
    "maxResults",
  ]);
  if (
    typeof source.query !== "string" ||
    source.query.length === 0 ||
    source.query.length > 1000 ||
    /[\0\r\n]/.test(source.query)
  ) {
    throw invalid();
  }
  const result: DesktopDevEditorSearchInput = {
    rootPath: parseRootPath(source.rootPath),
    query: source.query,
  };
  for (const key of ["isRegex", "caseSensitive", "wholeWord"] as const) {
    if (source[key] !== undefined) {
      if (typeof source[key] !== "boolean") throw invalid();
      result[key] = source[key];
    }
  }
  const includePattern = parseOptionalNullableText(source.includePattern, 512);
  if (includePattern !== undefined) result.includePattern = includePattern;
  const excludePattern = parseOptionalNullableText(source.excludePattern, 512);
  if (excludePattern !== undefined) result.excludePattern = excludePattern;
  if (source.maxResults !== undefined) {
    if (
      !Number.isSafeInteger(source.maxResults) ||
      (source.maxResults as number) < 1 ||
      (source.maxResults as number) > 5000
    ) {
      throw invalid();
    }
    result.maxResults = source.maxResults as number;
  }
  return result;
}

function parseReplaceInput(value: unknown): DesktopDevEditorReplaceInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, [
    "rootPath",
    "query",
    "replacement",
    "isRegex",
    "caseSensitive",
    "wholeWord",
    "includePattern",
    "excludePattern",
    "relativePaths",
  ]);
  if (
    typeof source.query !== "string" ||
    source.query.length === 0 ||
    source.query.length > 1000 ||
    /[\0\r\n]/.test(source.query)
  ) {
    throw invalid();
  }
  const result: DesktopDevEditorReplaceInput = {
    rootPath: parseRootPath(source.rootPath),
    query: source.query,
    replacement: parseContentText(source.replacement, 65_536),
  };
  for (const key of ["isRegex", "caseSensitive", "wholeWord"] as const) {
    if (source[key] !== undefined) {
      if (typeof source[key] !== "boolean") throw invalid();
      result[key] = source[key];
    }
  }
  const includePattern = parseOptionalNullableText(source.includePattern, 512);
  if (includePattern !== undefined) result.includePattern = includePattern;
  const excludePattern = parseOptionalNullableText(source.excludePattern, 512);
  if (excludePattern !== undefined) result.excludePattern = excludePattern;
  if (source.relativePaths !== undefined) {
    if (source.relativePaths === null) {
      result.relativePaths = null;
    } else if (Array.isArray(source.relativePaths) && source.relativePaths.length <= 2000) {
      result.relativePaths = source.relativePaths.map((item) => parseRelativePath(item));
    } else {
      throw invalid();
    }
  }
  return result;
}

function parseTokenId(value: unknown, maxLength = 64): string {
  if (
    typeof value !== "string" ||
    !value.trim() ||
    value.trim().length > maxLength ||
    !/^[A-Za-z0-9][A-Za-z0-9._-]*$/.test(value.trim())
  ) {
    throw invalid();
  }
  return value.trim();
}

function parseSolutionBuildInput(value: unknown): DesktopDevSolutionBuildInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["rootPath", "targetRelativePath", "configuration", "noRestore"]);
  const result: DesktopDevSolutionBuildInput = {
    rootPath: parseRootPath(source.rootPath),
  };
  if (source.targetRelativePath !== undefined) {
    result.targetRelativePath =
      source.targetRelativePath === null
        ? null
        : parseRelativePath(source.targetRelativePath, true);
  }
  if (source.configuration !== undefined) {
    result.configuration =
      source.configuration === null || source.configuration === ""
        ? null
        : parseTokenId(source.configuration, 32);
  }
  if (source.noRestore !== undefined) {
    if (typeof source.noRestore !== "boolean") throw invalid();
    result.noRestore = source.noRestore;
  }
  return result;
}

function parseSolutionTestInput(value: unknown): DesktopDevSolutionTestInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["rootPath", "targetRelativePath", "filter", "noBuild"]);
  const result: DesktopDevSolutionTestInput = {
    rootPath: parseRootPath(source.rootPath),
  };
  if (source.targetRelativePath !== undefined) {
    result.targetRelativePath =
      source.targetRelativePath === null
        ? null
        : parseRelativePath(source.targetRelativePath, true);
  }
  const filter = parseOptionalNullableText(source.filter, 512);
  if (filter !== undefined) result.filter = filter;
  if (source.noBuild !== undefined) {
    if (typeof source.noBuild !== "boolean") throw invalid();
    result.noBuild = source.noBuild;
  }
  return result;
}

function parseSolutionPackageInput(value: unknown): DesktopDevSolutionPackageInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["rootPath", "projectRelativePath", "action", "packageId", "version"]);
  if (source.action !== "add" && source.action !== "remove") throw invalid();
  const result: DesktopDevSolutionPackageInput = {
    rootPath: parseRootPath(source.rootPath),
    projectRelativePath: parseRelativePath(source.projectRelativePath),
    action: source.action,
    packageId: parseTokenId(source.packageId, 200),
  };
  if (source.version !== undefined) {
    result.version =
      source.version === null || source.version === "" ? null : parseTokenId(source.version, 64);
  }
  return result;
}

function parseSolutionReferenceInput(value: unknown): DesktopDevSolutionReferenceInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["rootPath", "projectRelativePath", "targetProjectRelativePath", "action"]);
  if (source.action !== "add" && source.action !== "remove") throw invalid();
  return {
    rootPath: parseRootPath(source.rootPath),
    projectRelativePath: parseRelativePath(source.projectRelativePath),
    targetProjectRelativePath: parseRelativePath(source.targetProjectRelativePath),
    action: source.action,
  };
}

function parseLspTicketInput(value: unknown): DesktopDevLspTicketInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["rootPath", "languageId"]);
  return {
    rootPath: parseRootPath(source.rootPath),
    languageId: parseTokenId(source.languageId, 64),
  };
}

function parseDapTicketInput(value: unknown): DesktopDevDapTicketInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["rootPath", "adapterId"]);
  return {
    rootPath: parseRootPath(source.rootPath),
    adapterId: parseTokenId(source.adapterId, 64),
  };
}

export function createDevEditorClient(
  call: <T>(method: DesktopDevEditorMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopDevEditor {
  return {
    workspaces: () => call("devEditor.workspaces", {}),
    inspectPath: (rootPath) => call("devEditor.inspectPath", { rootPath }),
    tree: (query) => call("devEditor.tree", { query: defined({ ...query }) }),
    readFile: (rootPath, relativePath) =>
      call("devEditor.readFile", { rootPath, relativePath }, 30_000),
    writeFile: (input) => call("devEditor.writeFile", { input: defined({ ...input }) }, 30_000),
    fileDiff: (rootPath, relativePath) =>
      call("devEditor.fileDiff", { rootPath, relativePath }, 30_000),
    createEntry: (input) => call("devEditor.createEntry", { input: defined({ ...input }) }),
    renameEntry: (input) => call("devEditor.renameEntry", { input: defined({ ...input }) }),
    deleteEntry: (input) => call("devEditor.deleteEntry", { input: defined({ ...input }) }),
    uploadFile: (input) => call("devEditor.uploadFile", { input: defined({ ...input }) }, 60_000),
    copyFromHost: (input) =>
      call("devEditor.copyFromHost", { input: defined({ ...input }) }, 60_000),
    search: (input) => call("devEditor.search", { input: defined({ ...input }) }, 30_000),
    replace: (input) => call("devEditor.replace", { input: defined({ ...input }) }, 30_000),
    inspectSolution: (rootPath) => call("devEditor.inspectSolution", { rootPath }, 30_000),
    buildSolution: (input) =>
      call("devEditor.buildSolution", { input: defined({ ...input }) }, 180_000),
    testSolution: (input) =>
      call("devEditor.testSolution", { input: defined({ ...input }) }, 180_000),
    manageSolutionPackage: (input) =>
      call("devEditor.manageSolutionPackage", { input: defined({ ...input }) }, 60_000),
    manageSolutionReference: (input) =>
      call("devEditor.manageSolutionReference", { input: defined({ ...input }) }, 30_000),
    listLspServers: (rootPath) => call("devEditor.listLspServers", { rootPath }, 15_000),
    createLspTicket: (input) =>
      call("devEditor.createLspTicket", { input: defined({ ...input }) }, 15_000),
    listDapAdapters: (rootPath) => call("devEditor.listDapAdapters", { rootPath }, 15_000),
    createDapTicket: (input) =>
      call("devEditor.createDapTicket", { input: defined({ ...input }) }, 15_000),
  };
}

export async function dispatchDevEditor(
  method: DesktopDevEditorMethod,
  raw: unknown,
  capability?: DesktopDevEditor,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("模块未声明代码编辑器能力"), {
      code: "FORBIDDEN",
      status: 403,
    });
  const params = record(raw);
  switch (method) {
    case "devEditor.workspaces":
      exact(params, []);
      return capability.workspaces();
    case "devEditor.inspectPath":
      exact(params, ["rootPath"]);
      return capability.inspectPath(parseRootPath(params.rootPath));
    case "devEditor.tree":
      exact(params, ["query"]);
      return capability.tree(parseTreeQuery(params.query));
    case "devEditor.readFile":
      exact(params, ["rootPath", "relativePath"]);
      return capability.readFile(
        parseRootPath(params.rootPath),
        parseRelativePath(params.relativePath),
      );
    case "devEditor.writeFile":
      exact(params, ["input"]);
      return capability.writeFile(parseWriteFileInput(params.input));
    case "devEditor.fileDiff":
      exact(params, ["rootPath", "relativePath"]);
      return capability.fileDiff(
        parseRootPath(params.rootPath),
        parseRelativePath(params.relativePath),
      );
    case "devEditor.createEntry":
      exact(params, ["input"]);
      return capability.createEntry(parseCreateEntryInput(params.input));
    case "devEditor.renameEntry":
      exact(params, ["input"]);
      return capability.renameEntry(parseRenameEntryInput(params.input));
    case "devEditor.deleteEntry":
      exact(params, ["input"]);
      return capability.deleteEntry(parseDeleteEntryInput(params.input));
    case "devEditor.uploadFile":
      exact(params, ["input"]);
      return capability.uploadFile(parseUploadFileInput(params.input));
    case "devEditor.copyFromHost":
      exact(params, ["input"]);
      return capability.copyFromHost(parseCopyFromHostInput(params.input));
    case "devEditor.search":
      exact(params, ["input"]);
      return capability.search(parseSearchInput(params.input));
    case "devEditor.replace":
      exact(params, ["input"]);
      return capability.replace(parseReplaceInput(params.input));
    case "devEditor.inspectSolution":
      exact(params, ["rootPath"]);
      return capability.inspectSolution(parseRootPath(params.rootPath));
    case "devEditor.buildSolution":
      exact(params, ["input"]);
      return capability.buildSolution(parseSolutionBuildInput(params.input));
    case "devEditor.testSolution":
      exact(params, ["input"]);
      return capability.testSolution(parseSolutionTestInput(params.input));
    case "devEditor.manageSolutionPackage":
      exact(params, ["input"]);
      return capability.manageSolutionPackage(parseSolutionPackageInput(params.input));
    case "devEditor.manageSolutionReference":
      exact(params, ["input"]);
      return capability.manageSolutionReference(parseSolutionReferenceInput(params.input));
    case "devEditor.listLspServers":
      exact(params, ["rootPath"]);
      return capability.listLspServers(parseRootPath(params.rootPath));
    case "devEditor.createLspTicket":
      exact(params, ["input"]);
      return capability.createLspTicket(parseLspTicketInput(params.input));
    case "devEditor.listDapAdapters":
      exact(params, ["rootPath"]);
      return capability.listDapAdapters(parseRootPath(params.rootPath));
    case "devEditor.createDapTicket":
      exact(params, ["input"]);
      return capability.createDapTicket(parseDapTicketInput(params.input));
    default:
      throw invalid();
  }
}
