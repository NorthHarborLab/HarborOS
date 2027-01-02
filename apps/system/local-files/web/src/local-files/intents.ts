import {
  openAppIntent,
  parseAppIntent,
  type DesktopIntentWindowClient,
  type DesktopLocalFileEntry,
  type DesktopLocalFileList,
  type DesktopOpenLocalCwdIntent,
  type DesktopOpenParams,
  type DesktopOpenProjectPathIntent,
  type DesktopOpenRemoteFilesIntent,
  type DesktopOpenSqliteFileIntent,
  type DesktopOpenWorkspaceIntent,
  type DesktopRevealPathIntent,
} from "@mistyberry/desktop-sdk";
import { isTextPreviewable, resolveFileVisual, type FileEntryKind } from "./fileIcons";
import { expandHomeAlias } from "./homeScope";
import { isPureMediaVisual } from "./mediaPreview";
import { isUserCancelledError } from "./sudoHelpers";

export const INTENT_TARGET_APPS = {
  terminal: "host-terminal",
  codeStudio: "code-studio",
  devWorkbench: "dev-workbench",
  dbStudio: "db-studio",
  remoteFiles: "host-terminal",
} as const;

const SQLITE_FILE_EXTENSIONS = new Set([".db", ".sqlite", ".sqlite3"]);

/**
 * Normalizes an absolute POSIX path while preserving `"/"` for filesystem root.
 */
export function normalizePosixPath(rawPath: string): string {
  const trimmed = rawPath.trim();
  if (!trimmed) return "";
  if (!trimmed.startsWith("/")) {
    return trimmed.replace(/\/+$/, "");
  }

  const segments = trimmed.split("/");
  const stack: string[] = [];
  for (const seg of segments) {
    if (!seg || seg === ".") continue;
    if (seg === "..") {
      stack.pop();
    } else {
      stack.push(seg);
    }
  }
  return stack.length === 0 ? "/" : `/${stack.join("/")}`;
}

export interface PosixPathSplit {
  normalizedPath: string;
  parentPath: string | null;
  baseName: string;
}

/**
 * Splits a POSIX path into its normalized path, parent directory, and basename.
 */
export function splitPosixParentAndBase(rawPath: string): PosixPathSplit {
  const normalizedPath = normalizePosixPath(rawPath);
  if (!normalizedPath || normalizedPath === "/") {
    return {
      normalizedPath: normalizedPath || "",
      parentPath: null,
      baseName: "",
    };
  }
  const lastSlash = normalizedPath.lastIndexOf("/");
  if (lastSlash <= 0) {
    return {
      normalizedPath,
      parentPath: "/",
      baseName: normalizedPath.slice(1),
    };
  }
  return {
    normalizedPath,
    parentPath: normalizedPath.slice(0, lastSlash),
    baseName: normalizedPath.slice(lastSlash + 1),
  };
}

export function buildOpenLocalCwdIntent(cwd: string): DesktopOpenLocalCwdIntent {
  return {
    intent: "open-local-cwd",
    cwd: normalizePosixPath(cwd) || cwd.trim(),
  };
}

export function buildOpenWorkspaceIntent(
  rootPath: string,
  filePath?: string,
): DesktopOpenWorkspaceIntent {
  const cleanRoot = normalizePosixPath(rootPath) || rootPath.trim();
  const cleanFile = filePath?.trim();
  return cleanFile
    ? { intent: "open-workspace", rootPath: cleanRoot, filePath: cleanFile }
    : { intent: "open-workspace", rootPath: cleanRoot };
}

export function buildOpenProjectPathIntent(rootPath: string): DesktopOpenProjectPathIntent {
  return {
    intent: "open-project-path",
    rootPath: normalizePosixPath(rootPath) || rootPath.trim(),
  };
}

/**
 * Builds the `code-studio` `open-workspace` intent for either a folder or a text/code file.
 * When the file resides in `currentDirectoryPath`, `rootPath` is `currentDirectoryPath`
 * and `filePath` is `entry.name` (or relative path under `currentDirectoryPath`).
 */
export function buildOpenEntryInEditorIntent(
  entry: Pick<DesktopLocalFileEntry, "path" | "name" | "entryKind">,
  currentDirectoryPath: string,
): DesktopOpenWorkspaceIntent {
  if (entry.entryKind === "directory") {
    return buildOpenWorkspaceIntent(entry.path);
  }

  const normalizedDir = normalizePosixPath(currentDirectoryPath);
  const normalizedEntry = normalizePosixPath(entry.path);

  if (normalizedDir) {
    if (normalizedDir === "/") {
      const rel = normalizedEntry.startsWith("/") ? normalizedEntry.slice(1) : entry.name;
      if (rel && !rel.includes("/")) {
        return buildOpenWorkspaceIntent("/", entry.name);
      }
      if (rel) {
        return buildOpenWorkspaceIntent("/", rel);
      }
    } else if (normalizedEntry === `${normalizedDir}/${entry.name}`) {
      return buildOpenWorkspaceIntent(normalizedDir, entry.name);
    } else if (normalizedEntry.startsWith(`${normalizedDir}/`)) {
      return buildOpenWorkspaceIntent(
        normalizedDir,
        normalizedEntry.slice(normalizedDir.length + 1),
      );
    }
  }

  const split = splitPosixParentAndBase(normalizedEntry);
  return buildOpenWorkspaceIntent(split.parentPath ?? "/", entry.name || split.baseName);
}

/**
 * Determines whether a file entry is a text/code/structured file suitable for opening in `code-studio`.
 */
export function isEditorCompatibleFile(
  entry: Pick<DesktopLocalFileEntry, "name" | "entryKind" | "extension"> & {
    contentType?: string | null;
  },
): boolean {
  if (entry.entryKind !== "file") return false;
  const visual = resolveFileVisual({
    name: entry.name,
    entryKind: entry.entryKind,
    extension: entry.extension,
  });
  const lowerExt = (entry.extension ?? "").toLowerCase();
  const isSvg =
    lowerExt === ".svg" || lowerExt === "svg" || entry.name.toLowerCase().endsWith(".svg");
  if (!isPureMediaVisual(visual, isSvg) && isTextPreviewable(visual)) {
    return true;
  }
  const mime = (entry.contentType ?? "").trim().toLowerCase();
  return mime.startsWith("text/");
}

export function launchTerminalAtDirectory(
  client: DesktopIntentWindowClient,
  cwd: string,
): Promise<void> {
  return openAppIntent(client, INTENT_TARGET_APPS.terminal, buildOpenLocalCwdIntent(cwd));
}

export function launchCodeStudioWorkspace(
  client: DesktopIntentWindowClient,
  rootPath: string,
  filePath?: string,
): Promise<void> {
  return openAppIntent(
    client,
    INTENT_TARGET_APPS.codeStudio,
    buildOpenWorkspaceIntent(rootPath, filePath),
  );
}

export function launchEntryInCodeStudio(
  client: DesktopIntentWindowClient,
  entry: Pick<DesktopLocalFileEntry, "path" | "name" | "entryKind">,
  currentDirectoryPath: string,
): Promise<void> {
  return openAppIntent(
    client,
    INTENT_TARGET_APPS.codeStudio,
    buildOpenEntryInEditorIntent(entry, currentDirectoryPath),
  );
}

export function launchDevWorkbenchAtDirectory(
  client: DesktopIntentWindowClient,
  rootPath: string,
): Promise<void> {
  return openAppIntent(
    client,
    INTENT_TARGET_APPS.devWorkbench,
    buildOpenProjectPathIntent(rootPath),
  );
}

/**
 * Checks whether a file entry is a SQLite database file (`.db`, `.sqlite`, `.sqlite3`).
 */
export function isSqliteDatabaseFile(
  entry: Pick<DesktopLocalFileEntry, "name" | "entryKind" | "extension">,
): boolean {
  if (entry.entryKind !== "file") return false;
  const rawExt = (entry.extension ?? "").trim().toLowerCase();
  const normalizedExt = rawExt ? (rawExt.startsWith(".") ? rawExt : `.${rawExt}`) : "";
  if (normalizedExt && SQLITE_FILE_EXTENSIONS.has(normalizedExt)) {
    return true;
  }
  const lowerName = entry.name.trim().toLowerCase();
  for (const ext of SQLITE_FILE_EXTENSIONS) {
    if (lowerName.endsWith(ext) && lowerName.length > ext.length) {
      return true;
    }
  }
  return false;
}

export function buildOpenSqliteFileIntent(filePath: string): DesktopOpenSqliteFileIntent {
  return {
    intent: "open-sqlite-file",
    filePath: normalizePosixPath(filePath) || filePath.trim(),
  };
}

export function launchDbStudioForSqliteFile(
  client: DesktopIntentWindowClient,
  filePath: string,
): Promise<void> {
  return openAppIntent(client, INTENT_TARGET_APPS.dbStudio, buildOpenSqliteFileIntent(filePath));
}

export function buildOpenRemoteFilesFromLocalIntent(
  localPath: string,
): DesktopOpenRemoteFilesIntent {
  return {
    intent: "open-remote-files",
    localPath: normalizePosixPath(localPath) || localPath.trim(),
  };
}

export function launchRemoteFilesAtLocalDirectory(
  client: DesktopIntentWindowClient,
  localPath: string,
): Promise<void> {
  return openAppIntent(
    client,
    INTENT_TARGET_APPS.remoteFiles,
    buildOpenRemoteFilesFromLocalIntent(localPath),
  );
}

export function parseLocalFilesRevealIntent(
  params?: DesktopOpenParams | null,
): DesktopRevealPathIntent | null {
  const parsed = parseAppIntent(params);
  return parsed?.intent === "reveal-path" ? parsed : null;
}

export interface RevealInspectedEntry {
  path: string;
  name: string;
  entryKind: FileEntryKind;
}

export interface ResolveRevealPathOptions {
  rawPath: string;
  homePath: string;
  inspectEntry?: (path: string) => Promise<RevealInspectedEntry | null>;
  readDirectory: (
    path: string,
    options: { ensureHidden: boolean; search?: string },
  ) => Promise<DesktopLocalFileList>;
}

export interface ResolveRevealPathResult {
  directoryList: DesktopLocalFileList;
  revealedDirectoryPath: string;
  highlightedPath: string | null;
  highlightedName: string | null;
  fellBackToParent: boolean;
  enabledHidden: boolean;
  appliedSearchFilter: string;
}

/**
 * Resolves an incoming `reveal-path` intent:
 * - If `rawPath` is a directory, reads and enters that directory directly.
 * - If `rawPath` is a file (detected via `inspectEntry` or when `readDirectory(rawPath)` rejects as non-directory),
 *   automatically falls back to its parent directory and resolves the target entry to highlight & select.
 */
export async function resolveRevealPathNavigation(
  options: ResolveRevealPathOptions,
): Promise<ResolveRevealPathResult | null> {
  const expanded = expandHomeAlias(options.rawPath, options.homePath);
  const split = splitPosixParentAndBase(expanded);
  if (!split.normalizedPath || !split.normalizedPath.startsWith("/")) {
    return null;
  }

  const fallbackToParent = async (
    parentDir: string,
    targetPath: string,
    targetName: string,
  ): Promise<ResolveRevealPathResult> => {
    const ensureHidden = targetName.startsWith(".");
    let parentList = await options.readDirectory(parentDir, { ensureHidden });
    let matched = parentList.items.find(
      (item) => item.path === targetPath || (targetName.length > 0 && item.name === targetName),
    );
    let appliedSearchFilter = "";

    if (!matched && targetName && parentList.total > parentList.items.length) {
      const filteredList = await options.readDirectory(parentDir, {
        ensureHidden,
        search: targetName,
      });
      const filteredMatch = filteredList.items.find(
        (item) => item.path === targetPath || item.name === targetName,
      );
      if (filteredMatch) {
        parentList = filteredList;
        matched = filteredMatch;
        appliedSearchFilter = targetName;
      }
    }

    return {
      directoryList: parentList,
      revealedDirectoryPath: parentList.currentPath,
      highlightedPath: matched?.path ?? targetPath,
      highlightedName: matched?.name ?? (targetName || null),
      fellBackToParent: true,
      enabledHidden: ensureHidden,
      appliedSearchFilter,
    };
  };

  if (options.inspectEntry) {
    try {
      const info = await options.inspectEntry(split.normalizedPath);
      if (info && info.entryKind === "file") {
        const infoSplit = splitPosixParentAndBase(info.path);
        const parentDir = infoSplit.parentPath ?? split.parentPath ?? "/";
        return await fallbackToParent(
          parentDir,
          infoSplit.normalizedPath || split.normalizedPath,
          info.name || infoSplit.baseName || split.baseName,
        );
      }
    } catch (error) {
      if (isUserCancelledError(error)) {
        throw error;
      }
      // Fall through to directory read attempt & parent fallback
    }
  }

  try {
    const list = await options.readDirectory(split.normalizedPath, { ensureHidden: false });
    return {
      directoryList: list,
      revealedDirectoryPath: list.currentPath,
      highlightedPath: null,
      highlightedName: null,
      fellBackToParent: false,
      enabledHidden: false,
      appliedSearchFilter: "",
    };
  } catch (error) {
    if (isUserCancelledError(error) || !split.parentPath) {
      throw error;
    }
    return await fallbackToParent(split.parentPath, split.normalizedPath, split.baseName);
  }
}
