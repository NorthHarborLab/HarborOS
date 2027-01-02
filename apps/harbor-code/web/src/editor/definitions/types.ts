import type {
  DesktopDevEditorEntryKind,
  DesktopDevEditorFile,
  DesktopDevEditorFileDiff,
  DesktopDevEditorLineEnding,
  DesktopDevEditorSearchFileMatch,
  DesktopDevEditorSearchLineMatch,
  DesktopDevEditorSearchResult,
  DesktopDevEditorTreeEntry,
  DesktopDevEditorWorkspaceItem,
  DesktopDevEditorWriteFileResult,
} from "@mistyberry/desktop-sdk";

export type EditorViewMode = "code" | "diff";

export type DiffSourceKind = "head" | "conflict";

export interface WorkspaceOption {
  key: string;
  rootPath: string;
  label: string;
  projectName: string;
  workspaceName: string;
  branch: string | null;
  isPrimary: boolean;
  isExternal: boolean;
  projectId: string | null;
  workspaceId: string | null;
}

export interface SavedWorkspaceRecord {
  rootPath: string;
  name: string;
  pinned: boolean;
  lastOpenedAt: string;
  branch?: string | null;
  isGitRepository?: boolean;
}

export interface ManagedWorkspaceEntry {
  key: string;
  rootPath: string;
  name: string;
  projectName: string;
  workspaceName: string;
  branch: string | null;
  isPrimary: boolean;
  isExternal: boolean;
  pinned: boolean;
  lastOpenedAt: string | null;
  projectId: string | null;
  workspaceId: string | null;
}

export interface TreeDirectoryNodeState {
  relativePath: string;
  expanded: boolean;
  loading: boolean;
  loaded: boolean;
  items: DesktopDevEditorTreeEntry[];
}

export interface FlattenedTreeRow {
  entry: DesktopDevEditorTreeEntry;
  depth: number;
  expanded: boolean;
  loading: boolean;
}

export interface EditorConflictState {
  message: string;
  detectedAt: string;
  diskContent: string | null;
  diskEtag: string | null;
}

export interface EditorCursorPosition {
  lineNumber: number;
  column: number;
}

export interface PendingEditorReveal {
  lineNumber: number;
  column: number;
  matchLength?: number;
  revision: number;
}

export interface EditorTabItem {
  key: string;
  rootPath: string;
  relativePath: string;
  name: string;
  language: string;
  content: string;
  savedContent: string;
  etag: string;
  lineEnding: DesktopDevEditorLineEnding;
  savedLineEnding: DesktopDevEditorLineEnding;
  sizeBytes: number;
  isBinary: boolean;
  isTooLarge: boolean;
  readOnly: boolean;
  gitStatus: string | null;
  updatedAt: string;
  dirty: boolean;
  saving: boolean;
  viewMode: EditorViewMode;
  diffSource: DiffSourceKind;
  diffLoading: boolean;
  headDiff: DesktopDevEditorFileDiff | null;
  conflict: EditorConflictState | null;
  cursor: EditorCursorPosition;
}

export interface SearchFormState {
  query: string;
  replacement: string;
  caseSensitive: boolean;
  wholeWord: boolean;
  isRegex: boolean;
  includePattern: string;
  excludePattern: string;
  showReplace: boolean;
}

export interface EntryModalDraft {
  mode: "create-file" | "create-directory" | "rename";
  targetPath: string;
  fromRelativePath: string;
}

export interface DeleteModalTarget {
  relativePath: string;
  name: string;
  kind: DesktopDevEditorEntryKind;
}

export interface ReplaceConfirmTarget {
  scope: "all" | "file";
  relativePath: string | null;
  matchCount: number;
  fileCount: number;
}

export interface QuickOpenCandidate {
  relativePath: string;
  name: string;
  directory: string;
  isOpenTab: boolean;
  gitStatus: string | null;
}

export type {
  DesktopDevEditorEntryKind,
  DesktopDevEditorFile,
  DesktopDevEditorFileDiff,
  DesktopDevEditorLineEnding,
  DesktopDevEditorSearchFileMatch,
  DesktopDevEditorSearchLineMatch,
  DesktopDevEditorSearchResult,
  DesktopDevEditorTreeEntry,
  DesktopDevEditorWorkspaceItem,
  DesktopDevEditorWriteFileResult,
};
