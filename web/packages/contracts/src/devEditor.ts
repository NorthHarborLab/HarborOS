export type DesktopDevEditorEntryKind = "file" | "directory";

export type DesktopDevEditorLineEnding = "lf" | "crlf";

export interface DesktopDevEditorWorkspaceItem {
  projectId: string;
  projectName: string;
  workspaceId: string;
  workspaceName: string;
  rootPath: string;
  branch: string | null;
  isPrimary: boolean;
}

export interface DesktopDevEditorWorkspaceList {
  canWrite: boolean;
  items: DesktopDevEditorWorkspaceItem[];
  total: number;
}

export interface DesktopDevEditorInspectResult {
  rootPath: string;
  name: string;
  isGitRepository: boolean;
  branch: string | null;
  canWrite: boolean;
  matchedProjectId: string | null;
  matchedWorkspaceId: string | null;
}

export interface DesktopDevEditorTreeQuery {
  rootPath: string;
  relativePath?: string;
  includeIgnored?: boolean;
}

export interface DesktopDevEditorTreeEntry {
  name: string;
  relativePath: string;
  kind: DesktopDevEditorEntryKind;
  sizeBytes: number;
  updatedAt: string;
  gitStatus: string | null;
  isIgnored: boolean;
  hasChildren: boolean;
}

export interface DesktopDevEditorTreeResult {
  rootPath: string;
  relativePath: string;
  branch: string | null;
  items: DesktopDevEditorTreeEntry[];
}

export interface DesktopDevEditorFile {
  rootPath: string;
  relativePath: string;
  name: string;
  language: string;
  content: string;
  etag: string;
  lineEnding: DesktopDevEditorLineEnding;
  sizeBytes: number;
  isBinary: boolean;
  isTooLarge: boolean;
  readOnly: boolean;
  gitStatus: string | null;
  updatedAt: string;
}

export interface DesktopDevEditorWriteFileInput {
  rootPath: string;
  relativePath: string;
  content: string;
  expectedEtag?: string | null;
  lineEnding?: DesktopDevEditorLineEnding | null;
}

export interface DesktopDevEditorWriteFileResult {
  relativePath: string;
  etag: string;
  sizeBytes: number;
  updatedAt: string;
}

export interface DesktopDevEditorFileDiff {
  relativePath: string;
  language: string;
  headExists: boolean;
  originalContent: string;
  modifiedContent: string;
  etag: string;
}

export interface DesktopDevEditorCreateEntryInput {
  rootPath: string;
  relativePath: string;
  kind: DesktopDevEditorEntryKind;
  initialContent?: string | null;
}

export interface DesktopDevEditorEntryMutationResult {
  relativePath: string;
  kind: DesktopDevEditorEntryKind;
}

export interface DesktopDevEditorRenameEntryInput {
  rootPath: string;
  fromRelativePath: string;
  toRelativePath: string;
}

export interface DesktopDevEditorDeleteEntryInput {
  rootPath: string;
  relativePath: string;
}

export interface DesktopDevEditorDeleteEntryResult {
  deleted: boolean;
  relativePath: string;
}

export interface DesktopDevEditorSearchInput {
  rootPath: string;
  query: string;
  isRegex?: boolean;
  caseSensitive?: boolean;
  wholeWord?: boolean;
  includePattern?: string | null;
  excludePattern?: string | null;
  maxResults?: number;
}

export interface DesktopDevEditorSearchLineMatch {
  line: number;
  column: number;
  matchLength: number;
  lineText: string;
}

export interface DesktopDevEditorSearchFileMatch {
  relativePath: string;
  language: string;
  matches: DesktopDevEditorSearchLineMatch[];
}

export interface DesktopDevEditorSearchResult {
  query: string;
  filesMatched: number;
  totalMatches: number;
  truncated: boolean;
  durationMs: number;
  files: DesktopDevEditorSearchFileMatch[];
}

export interface DesktopDevEditorReplaceInput {
  rootPath: string;
  query: string;
  replacement: string;
  isRegex?: boolean;
  caseSensitive?: boolean;
  wholeWord?: boolean;
  includePattern?: string | null;
  excludePattern?: string | null;
  relativePaths?: string[] | null;
}

export interface DesktopDevEditorReplaceResult {
  filesModified: number;
  replacementsCount: number;
  modifiedPaths: string[];
}

export interface DesktopDevEditorUploadFileInput {
  rootPath: string;
  relativeDirectory?: string | null;
  fileName: string;
  contentBase64: string;
  overwrite?: boolean;
}

export interface DesktopDevEditorUploadFileResult {
  relativePath: string;
  sizeBytes: number;
  updatedAt: string;
}

export interface DesktopDevEditorCopyFromHostInput {
  rootPath: string;
  targetDirectory?: string | null;
  sourceRootPath: string;
  sourceRelativePaths: string[];
  overwrite?: boolean;
}

export interface DesktopDevEditorCopyFromHostResult {
  copiedPaths: string[];
  copiedCount: number;
}

export interface DesktopDevSolutionFile {
  name: string;
  relativePath: string;
  format: string;
  projectPaths: string[];
}

export interface DesktopDevSolutionPackage {
  id: string;
  version: string;
}

export interface DesktopDevSolutionProject {
  name: string;
  relativePath: string;
  folder: string | null;
  sdk: string;
  targetFramework: string;
  outputType: string;
  isTestProject: boolean;
  projectReferences: string[];
  packages: DesktopDevSolutionPackage[];
}

export interface DesktopDevSolutionInspectResult {
  rootPath: string;
  dotnetVersion: string | null;
  solutions: DesktopDevSolutionFile[];
  projects: DesktopDevSolutionProject[];
}

export interface DesktopDevSolutionBuildInput {
  rootPath: string;
  targetRelativePath?: string | null;
  configuration?: string | null;
  noRestore?: boolean;
}

export interface DesktopDevSolutionDiagnostic {
  severity: "error" | "warning";
  code: string;
  message: string;
  relativePath: string;
  line: number;
  column: number;
}

export interface DesktopDevSolutionBuildResult {
  target: string;
  succeeded: boolean;
  exitCode: number;
  durationMs: number;
  errorCount: number;
  warningCount: number;
  diagnostics: DesktopDevSolutionDiagnostic[];
  output: string;
}

export interface DesktopDevSolutionTestInput {
  rootPath: string;
  targetRelativePath?: string | null;
  filter?: string | null;
  noBuild?: boolean;
}

export interface DesktopDevSolutionTestCase {
  name: string;
  outcome: "passed" | "failed" | "skipped";
  durationMs: number;
  errorMessage: string | null;
  stackTrace: string | null;
}

export interface DesktopDevSolutionTestResult {
  target: string;
  succeeded: boolean;
  exitCode: number;
  durationMs: number;
  total: number;
  passed: number;
  failed: number;
  skipped: number;
  cases: DesktopDevSolutionTestCase[];
  output: string;
}

export interface DesktopDevSolutionPackageInput {
  rootPath: string;
  projectRelativePath: string;
  action: "add" | "remove";
  packageId: string;
  version?: string | null;
}

export interface DesktopDevSolutionReferenceInput {
  rootPath: string;
  projectRelativePath: string;
  targetProjectRelativePath: string;
  action: "add" | "remove";
}

export interface DesktopDevSolutionMutationResult {
  action: string;
  summary: string;
  output: string;
}

export interface DesktopDevLspServerItem {
  languageId: string;
  serverId: string;
  displayName: string;
  available: boolean;
  binaryPath: string | null;
  installHint: string;
}

export interface DesktopDevLspServerList {
  items: DesktopDevLspServerItem[];
}

export interface DesktopDevLspTicketInput {
  rootPath: string;
  languageId: string;
}

export interface DesktopDevDapAdapterItem {
  adapterId: string;
  displayName: string;
  languages: string[];
  available: boolean;
  binaryPath: string | null;
  installHint: string;
}

export interface DesktopDevDapAdapterList {
  items: DesktopDevDapAdapterItem[];
}

export interface DesktopDevDapTicketInput {
  rootPath: string;
  adapterId: string;
}

export interface DesktopDevIdeWebSocketTicket {
  ticket: string;
  wsPath: string;
  wsUrl: string;
  protocol: "lsp" | "dap";
  id: string;
  displayName: string;
  expiresAt: string;
}

export interface DesktopDevEditor {
  workspaces(): Promise<DesktopDevEditorWorkspaceList>;
  inspectPath(rootPath: string): Promise<DesktopDevEditorInspectResult>;
  tree(query: DesktopDevEditorTreeQuery): Promise<DesktopDevEditorTreeResult>;
  readFile(rootPath: string, relativePath: string): Promise<DesktopDevEditorFile>;
  writeFile(input: DesktopDevEditorWriteFileInput): Promise<DesktopDevEditorWriteFileResult>;
  fileDiff(rootPath: string, relativePath: string): Promise<DesktopDevEditorFileDiff>;
  createEntry(
    input: DesktopDevEditorCreateEntryInput,
  ): Promise<DesktopDevEditorEntryMutationResult>;
  renameEntry(
    input: DesktopDevEditorRenameEntryInput,
  ): Promise<DesktopDevEditorEntryMutationResult>;
  deleteEntry(input: DesktopDevEditorDeleteEntryInput): Promise<DesktopDevEditorDeleteEntryResult>;
  uploadFile(input: DesktopDevEditorUploadFileInput): Promise<DesktopDevEditorUploadFileResult>;
  copyFromHost(
    input: DesktopDevEditorCopyFromHostInput,
  ): Promise<DesktopDevEditorCopyFromHostResult>;
  search(input: DesktopDevEditorSearchInput): Promise<DesktopDevEditorSearchResult>;
  replace(input: DesktopDevEditorReplaceInput): Promise<DesktopDevEditorReplaceResult>;
  inspectSolution(rootPath: string): Promise<DesktopDevSolutionInspectResult>;
  buildSolution(input: DesktopDevSolutionBuildInput): Promise<DesktopDevSolutionBuildResult>;
  testSolution(input: DesktopDevSolutionTestInput): Promise<DesktopDevSolutionTestResult>;
  manageSolutionPackage(
    input: DesktopDevSolutionPackageInput,
  ): Promise<DesktopDevSolutionMutationResult>;
  manageSolutionReference(
    input: DesktopDevSolutionReferenceInput,
  ): Promise<DesktopDevSolutionMutationResult>;
  listLspServers(rootPath: string): Promise<DesktopDevLspServerList>;
  createLspTicket(input: DesktopDevLspTicketInput): Promise<DesktopDevIdeWebSocketTicket>;
  listDapAdapters(rootPath: string): Promise<DesktopDevDapAdapterList>;
  createDapTicket(input: DesktopDevDapTicketInput): Promise<DesktopDevIdeWebSocketTicket>;
}

export type DesktopDevEditorMethod = `devEditor.${keyof DesktopDevEditor}`;
