import type {
  DesktopDevEditorFile,
  DesktopDevEditorLineEnding,
  DesktopDevEditorWriteFileResult,
  EditorTabItem,
} from "../definitions/types";

export function makeTabKey(rootPath: string, relativePath: string): string {
  return `${rootPath}::${relativePath}`;
}

export function computeTabDirty(tab: {
  content: string;
  savedContent: string;
  lineEnding: DesktopDevEditorLineEnding;
  savedLineEnding: DesktopDevEditorLineEnding;
  isBinary: boolean;
  isTooLarge: boolean;
}): boolean {
  if (tab.isBinary || tab.isTooLarge) return false;
  return tab.content !== tab.savedContent || tab.lineEnding !== tab.savedLineEnding;
}

export function createTabFromFile(file: DesktopDevEditorFile): EditorTabItem {
  return {
    key: makeTabKey(file.rootPath, file.relativePath),
    rootPath: file.rootPath,
    relativePath: file.relativePath,
    name: file.name,
    language: file.language,
    content: file.content,
    savedContent: file.content,
    etag: file.etag,
    lineEnding: file.lineEnding,
    savedLineEnding: file.lineEnding,
    sizeBytes: file.sizeBytes,
    isBinary: file.isBinary,
    isTooLarge: file.isTooLarge,
    readOnly: file.readOnly,
    gitStatus: file.gitStatus,
    updatedAt: file.updatedAt,
    dirty: false,
    saving: false,
    viewMode: "code",
    diffSource: "head",
    diffLoading: false,
    headDiff: null,
    conflict: null,
    cursor: { lineNumber: 1, column: 1 },
  };
}

export function updateTabContent(tab: EditorTabItem, nextContent: string): EditorTabItem {
  if (tab.isBinary || tab.isTooLarge) return tab;
  const updated: EditorTabItem = {
    ...tab,
    content: nextContent,
  };
  updated.dirty = computeTabDirty(updated);
  return updated;
}

export function updateTabLineEnding(
  tab: EditorTabItem,
  nextLineEnding: DesktopDevEditorLineEnding,
): EditorTabItem {
  if (tab.isBinary || tab.isTooLarge) return tab;
  const updated: EditorTabItem = {
    ...tab,
    lineEnding: nextLineEnding,
  };
  updated.dirty = computeTabDirty(updated);
  return updated;
}

export function applyWriteSuccess(
  tab: EditorTabItem,
  writtenContent: string,
  writtenLineEnding: DesktopDevEditorLineEnding,
  result: DesktopDevEditorWriteFileResult,
): EditorTabItem {
  const next: EditorTabItem = {
    ...tab,
    content: writtenContent,
    savedContent: writtenContent,
    lineEnding: writtenLineEnding,
    savedLineEnding: writtenLineEnding,
    etag: result.etag,
    sizeBytes: result.sizeBytes,
    updatedAt: result.updatedAt,
    saving: false,
    conflict: null,
    viewMode: tab.diffSource === "conflict" ? "code" : tab.viewMode,
    diffSource: "head",
  };
  next.dirty = computeTabDirty(next);
  return next;
}

export function applyDiskReload(tab: EditorTabItem, file: DesktopDevEditorFile): EditorTabItem {
  return {
    ...tab,
    name: file.name,
    language: file.language,
    content: file.content,
    savedContent: file.content,
    etag: file.etag,
    lineEnding: file.lineEnding,
    savedLineEnding: file.lineEnding,
    sizeBytes: file.sizeBytes,
    isBinary: file.isBinary,
    isTooLarge: file.isTooLarge,
    readOnly: file.readOnly,
    gitStatus: file.gitStatus,
    updatedAt: file.updatedAt,
    dirty: false,
    saving: false,
    conflict: null,
    viewMode: tab.diffSource === "conflict" ? "code" : tab.viewMode,
    diffSource: "head",
    headDiff: null,
  };
}

export function applyConflictDetected(tab: EditorTabItem, message: string): EditorTabItem {
  return {
    ...tab,
    saving: false,
    conflict: {
      message,
      detectedAt: new Date().toISOString(),
      diskContent: tab.conflict?.diskContent ?? null,
      diskEtag: tab.conflict?.diskEtag ?? null,
    },
  };
}

export function hasAnyDirtyTab(tabs: readonly EditorTabItem[]): boolean {
  return tabs.some((tab) => tab.dirty);
}

export function selectNextActiveTabKey(
  tabs: readonly EditorTabItem[],
  closingKey: string,
  currentActiveKey: string | null,
): string | null {
  if (currentActiveKey !== closingKey) {
    return tabs.some((tab) => tab.key === currentActiveKey)
      ? currentActiveKey
      : (tabs[0]?.key ?? null);
  }
  const index = tabs.findIndex((tab) => tab.key === closingKey);
  if (index === -1) return tabs[0]?.key ?? null;
  const rightNeighbor = tabs[index + 1];
  if (rightNeighbor) return rightNeighbor.key;
  const leftNeighbor = tabs[index - 1];
  return leftNeighbor ? leftNeighbor.key : null;
}

export function remapTabsAfterRename(
  tabs: readonly EditorTabItem[],
  rootPath: string,
  fromRelativePath: string,
  toRelativePath: string,
): EditorTabItem[] {
  const folderPrefix = `${fromRelativePath}/`;
  return tabs.map((tab) => {
    if (tab.rootPath !== rootPath) return tab;
    if (tab.relativePath === fromRelativePath) {
      const nextName = toRelativePath.split("/").at(-1) ?? toRelativePath;
      return {
        ...tab,
        key: makeTabKey(rootPath, toRelativePath),
        relativePath: toRelativePath,
        name: nextName,
      };
    }
    if (tab.relativePath.startsWith(folderPrefix)) {
      const nextRelative = `${toRelativePath}/${tab.relativePath.slice(folderPrefix.length)}`;
      return {
        ...tab,
        key: makeTabKey(rootPath, nextRelative),
        relativePath: nextRelative,
      };
    }
    return tab;
  });
}

export function buildTabDisambiguatedLabels(
  tabs: readonly Pick<EditorTabItem, "key" | "name" | "relativePath">[],
): Record<string, string> {
  const counts = new Map<string, number>();
  for (const tab of tabs) {
    counts.set(tab.name, (counts.get(tab.name) ?? 0) + 1);
  }
  const result: Record<string, string> = {};
  for (const tab of tabs) {
    if ((counts.get(tab.name) ?? 0) <= 1) {
      result[tab.key] = "";
    } else {
      const idx = tab.relativePath.lastIndexOf("/");
      result[tab.key] = idx > 0 ? tab.relativePath.slice(0, idx) : ".";
    }
  }
  return result;
}

export function isEditorConflictError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  const rec = error as { status?: unknown; code?: unknown; message?: unknown };
  if (rec.status === 409) return true;
  if (typeof rec.code === "string") {
    const code = rec.code.toLowerCase();
    if (code === "editor_file_conflict" || code.includes("conflict")) return true;
  }
  if (
    typeof rec.message === "string" &&
    rec.message.toLowerCase().includes("editor_file_conflict")
  ) {
    return true;
  }
  return false;
}

export function isEditorForbiddenError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  const rec = error as { status?: unknown; code?: unknown };
  return rec.status === 403 || rec.code === "FORBIDDEN";
}

export function formatEditorError(error: unknown, fallback: string): string {
  if (error instanceof Error && error.message.trim()) {
    return error.message.trim();
  }
  return fallback;
}
