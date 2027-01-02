import { readdirSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";
import {
  encodeAppIntent,
  parseAppIntent,
  type DesktopIntentWindowClient,
  type DesktopLocalFileEntry,
  type DesktopLocalFileList,
} from "@mistyberry/desktop-sdk";
import { describe, expect, it, vi } from "vitest";
import {
  buildOpenEntryInEditorIntent,
  buildOpenLocalCwdIntent,
  buildOpenProjectPathIntent,
  buildOpenRemoteFilesFromLocalIntent,
  buildOpenSqliteFileIntent,
  buildOpenWorkspaceIntent,
  isEditorCompatibleFile,
  isSqliteDatabaseFile,
  launchCodeStudioWorkspace,
  launchDbStudioForSqliteFile,
  launchDevWorkbenchAtDirectory,
  launchEntryInCodeStudio,
  launchRemoteFilesAtLocalDirectory,
  launchTerminalAtDirectory,
  normalizePosixPath,
  parseLocalFilesRevealIntent,
  resolveRevealPathNavigation,
  splitPosixParentAndBase,
} from "./intents";

function makeEntry(overrides: Partial<DesktopLocalFileEntry> = {}): DesktopLocalFileEntry {
  return {
    path: "/home/hope/project/README.md",
    parentPath: "/home/hope/project",
    name: "README.md",
    extension: ".md",
    entryKind: "file",
    sizeBytes: 1024,
    sizeIndexed: true,
    recursiveFileCount: 0,
    recursiveDirectoryCount: 0,
    unixMode: 0o644,
    modeText: "-rw-r--r--",
    modeOctal: "0644",
    ownerName: "hope",
    groupName: "hope",
    isHidden: false,
    isReadOnly: false,
    writable: true,
    symlinkTarget: null,
    contentType: "text/markdown",
    modifiedAt: "2026-12-20T00:00:00Z",
    ...overrides,
  };
}

function makeDirectoryList(
  currentPath: string,
  items: DesktopLocalFileEntry[],
  total = items.length,
): DesktopLocalFileList {
  return {
    currentPath,
    parentPath: currentPath === "/" ? null : "/home/hope",
    writable: true,
    blockedReason: null,
    indexed: true,
    breadcrumbs: [
      { name: "/", path: "/" },
      { name: currentPath.split("/").pop() || "/", path: currentPath },
    ],
    items,
    total,
    page: 1,
    pageSize: 50,
  };
}

describe("local-files cross-app outbound intent builders & launchers", () => {
  it("normalizes POSIX paths and splits parent/basename including root edge cases", () => {
    expect(normalizePosixPath("/")).toBe("/");
    expect(normalizePosixPath("/home/hope/work///")).toBe("/home/hope/work");
    expect(normalizePosixPath("/home/hope/a/../b/./c.ts")).toBe("/home/hope/b/c.ts");

    expect(splitPosixParentAndBase("/")).toEqual({
      normalizedPath: "/",
      parentPath: null,
      baseName: "",
    });
    expect(splitPosixParentAndBase("/etc")).toEqual({
      normalizedPath: "/etc",
      parentPath: "/",
      baseName: "etc",
    });
    expect(splitPosixParentAndBase("/home/hope/MistyBerry/package.json")).toEqual({
      normalizedPath: "/home/hope/MistyBerry/package.json",
      parentPath: "/home/hope/MistyBerry",
      baseName: "package.json",
    });
  });

  it("dispatches open-local-cwd, open-workspace, and open-project-path intents for current directory", async () => {
    const openSpy = vi.fn().mockResolvedValue(undefined);
    const mockClient: DesktopIntentWindowClient = {
      window: { open: openSpy },
    };

    await launchTerminalAtDirectory(mockClient, "/home/hope/MistyBerry/");
    expect(openSpy).toHaveBeenNthCalledWith(1, "host-terminal", {
      intent: "open-local-cwd",
      cwd: "/home/hope/MistyBerry",
    });

    await launchCodeStudioWorkspace(mockClient, "/home/hope/MistyBerry");
    expect(openSpy).toHaveBeenNthCalledWith(2, "code-studio", {
      intent: "open-workspace",
      rootPath: "/home/hope/MistyBerry",
    });

    await launchDevWorkbenchAtDirectory(mockClient, "/home/hope/MistyBerry");
    expect(openSpy).toHaveBeenNthCalledWith(3, "dev-workbench", {
      intent: "open-project-path",
      rootPath: "/home/hope/MistyBerry",
    });

    expect(buildOpenLocalCwdIntent("/var/log")).toEqual({
      intent: "open-local-cwd",
      cwd: "/var/log",
    });
    expect(buildOpenWorkspaceIntent("/srv/app")).toEqual({
      intent: "open-workspace",
      rootPath: "/srv/app",
    });
    expect(buildOpenProjectPathIntent("/srv/app")).toEqual({
      intent: "open-project-path",
      rootPath: "/srv/app",
    });
  });

  it("builds open-workspace intents for directory rows, current-dir files, and nested/cross-dir index search files", async () => {
    const openSpy = vi.fn().mockResolvedValue(undefined);
    const mockClient: DesktopIntentWindowClient = { window: { open: openSpy } };

    const folder = makeEntry({
      path: "/home/hope/project/src",
      name: "src",
      extension: "",
      entryKind: "directory",
    });
    await launchEntryInCodeStudio(mockClient, folder, "/home/hope/project");
    expect(openSpy).toHaveBeenLastCalledWith("code-studio", {
      intent: "open-workspace",
      rootPath: "/home/hope/project/src",
    });

    const directFile = makeEntry({
      path: "/home/hope/project/vite.config.ts",
      name: "vite.config.ts",
      extension: ".ts",
      entryKind: "file",
    });
    await launchEntryInCodeStudio(mockClient, directFile, "/home/hope/project");
    expect(openSpy).toHaveBeenLastCalledWith("code-studio", {
      intent: "open-workspace",
      rootPath: "/home/hope/project",
      filePath: "vite.config.ts",
    });

    // Nested file under currentDirectoryPath (e.g. from SQLite index search)
    const nestedFile = makeEntry({
      path: "/home/hope/project/src/components/App.vue",
      name: "App.vue",
      extension: ".vue",
    });
    expect(buildOpenEntryInEditorIntent(nestedFile, "/home/hope/project")).toEqual({
      intent: "open-workspace",
      rootPath: "/home/hope/project",
      filePath: "src/components/App.vue",
    });

    // Cross-directory file outside currentDirectoryPath falls back to file's parent directory
    const outsideFile = makeEntry({
      path: "/home/hope/another/main.rs",
      name: "main.rs",
      extension: ".rs",
    });
    expect(buildOpenEntryInEditorIntent(outsideFile, "/home/hope/project")).toEqual({
      intent: "open-workspace",
      rootPath: "/home/hope/another",
      filePath: "main.rs",
    });
  });

  it("identifies text, code, config, and SVG files as editor-compatible while excluding directories, archives, and pure media", () => {
    expect(isEditorCompatibleFile({ name: "App.vue", entryKind: "file", extension: ".vue" })).toBe(
      true,
    );
    expect(
      isEditorCompatibleFile({ name: "Program.cs", entryKind: "file", extension: ".cs" }),
    ).toBe(true);
    expect(isEditorCompatibleFile({ name: "logo.svg", entryKind: "file", extension: ".svg" })).toBe(
      true,
    );
    expect(
      isEditorCompatibleFile({
        name: "CUSTOM_NOTE",
        entryKind: "file",
        extension: "",
        contentType: "text/plain; charset=utf-8",
      }),
    ).toBe(true);

    expect(isEditorCompatibleFile({ name: "src", entryKind: "directory", extension: "" })).toBe(
      false,
    );
    expect(
      isEditorCompatibleFile({ name: "photo.png", entryKind: "file", extension: ".png" }),
    ).toBe(false);
    expect(isEditorCompatibleFile({ name: "demo.mp4", entryKind: "file", extension: ".mp4" })).toBe(
      false,
    );
    expect(
      isEditorCompatibleFile({
        name: "bundle.tar.gz",
        entryKind: "file",
        extension: ".gz",
        contentType: "application/gzip",
      }),
    ).toBe(false);
  });

  it("identifies SQLite files (.db, .sqlite, .sqlite3) and dispatches open-sqlite-file and open-remote-files intents", async () => {
    expect(isSqliteDatabaseFile({ name: "identity.db", entryKind: "file", extension: ".db" })).toBe(
      true,
    );
    expect(
      isSqliteDatabaseFile({ name: "cache.sqlite", entryKind: "file", extension: ".sqlite" }),
    ).toBe(true);
    expect(
      isSqliteDatabaseFile({ name: "analytics.SQLITE3", entryKind: "file", extension: "" }),
    ).toBe(true);
    expect(
      isSqliteDatabaseFile({ name: "db.sqlite", entryKind: "directory", extension: ".sqlite" }),
    ).toBe(false);
    expect(isSqliteDatabaseFile({ name: "schema.sql", entryKind: "file", extension: ".sql" })).toBe(
      false,
    );

    const sqliteIntent = buildOpenSqliteFileIntent("/home/hope/data/identity.db");
    expect(sqliteIntent).toEqual({
      intent: "open-sqlite-file",
      filePath: "/home/hope/data/identity.db",
    });
    expect(parseAppIntent(encodeAppIntent(sqliteIntent))).toEqual(sqliteIntent);

    const remoteFilesIntent = buildOpenRemoteFilesFromLocalIntent("/home/hope/releases/");
    expect(remoteFilesIntent).toEqual({
      intent: "open-remote-files",
      localPath: "/home/hope/releases",
    });
    expect(parseAppIntent(encodeAppIntent(remoteFilesIntent))).toEqual(remoteFilesIntent);

    const openSpy = vi.fn().mockResolvedValue(undefined);
    const mockClient: DesktopIntentWindowClient = {
      window: { open: openSpy },
    };

    await launchDbStudioForSqliteFile(mockClient, "/home/hope/data/identity.db");
    expect(openSpy).toHaveBeenNthCalledWith(1, "db-studio", {
      intent: "open-sqlite-file",
      filePath: "/home/hope/data/identity.db",
    });

    await launchRemoteFilesAtLocalDirectory(mockClient, "/home/hope/releases/");
    expect(openSpy).toHaveBeenNthCalledWith(2, "host-terminal", {
      intent: "open-remote-files",
      localPath: "/home/hope/releases",
    });
  });
});

describe("local-files inbound reveal-path intent parsing & fallback navigation", () => {
  it("parses valid reveal-path params and ignores unrelated or malformed params", () => {
    const encoded = encodeAppIntent({ intent: "reveal-path", path: "/home/hope/MistyBerry" });
    expect(parseLocalFilesRevealIntent(encoded)).toEqual({
      intent: "reveal-path",
      path: "/home/hope/MistyBerry",
    });
    expect(parseLocalFilesRevealIntent({ intent: "open-local-cwd", cwd: "/home/hope" })).toBeNull();
    expect(parseLocalFilesRevealIntent({ intent: "reveal-path", path: "   " })).toBeNull();
    expect(parseLocalFilesRevealIntent(undefined)).toBeNull();
  });

  it("navigates directly into target path when reveal-path points to a directory", async () => {
    const item = makeEntry({ path: "/home/hope/project/index.ts", name: "index.ts" });
    const readDirectory = vi
      .fn()
      .mockResolvedValue(makeDirectoryList("/home/hope/project", [item]));
    const inspectEntry = vi.fn().mockResolvedValue({
      path: "/home/hope/project",
      name: "project",
      entryKind: "directory" as const,
    });

    const result = await resolveRevealPathNavigation({
      rawPath: "~/project",
      homePath: "/home/hope",
      inspectEntry,
      readDirectory,
    });

    expect(result).not.toBeNull();
    expect(result?.revealedDirectoryPath).toBe("/home/hope/project");
    expect(result?.fellBackToParent).toBe(false);
    expect(result?.highlightedPath).toBeNull();
    expect(readDirectory).toHaveBeenCalledWith("/home/hope/project", { ensureHidden: false });
  });

  it("falls back to parent directory and selects target item when reveal-path points to a file", async () => {
    const targetFile = makeEntry({
      path: "/home/hope/project/.env.local",
      name: ".env.local",
      extension: ".local",
      isHidden: true,
    });
    const sibling = makeEntry({
      path: "/home/hope/project/package.json",
      name: "package.json",
      extension: ".json",
    });

    const inspectEntry = vi.fn().mockResolvedValue({
      path: "/home/hope/project/.env.local",
      name: ".env.local",
      entryKind: "file" as const,
    });
    const readDirectory = vi
      .fn()
      .mockResolvedValue(makeDirectoryList("/home/hope/project", [targetFile, sibling]));

    const result = await resolveRevealPathNavigation({
      rawPath: "/home/hope/project/.env.local",
      homePath: "/home/hope",
      inspectEntry,
      readDirectory,
    });

    expect(result?.fellBackToParent).toBe(true);
    expect(result?.revealedDirectoryPath).toBe("/home/hope/project");
    expect(result?.highlightedPath).toBe("/home/hope/project/.env.local");
    expect(result?.highlightedName).toBe(".env.local");
    expect(result?.enabledHidden).toBe(true);
    expect(readDirectory).toHaveBeenCalledWith("/home/hope/project", { ensureHidden: true });
  });

  it("falls back to parent directory and highlights target item when reading target as directory throws non-directory error", async () => {
    const targetFile = makeEntry({
      path: "/opt/mistyberry/MistyBerry.Workbench",
      parentPath: "/opt/mistyberry",
      name: "MistyBerry.Workbench",
      extension: "",
    });
    const readDirectory = vi
      .fn()
      .mockRejectedValueOnce(Object.assign(new Error("目标路径不是目录"), { status: 400 }))
      .mockResolvedValueOnce(makeDirectoryList("/opt/mistyberry", [targetFile]));

    const result = await resolveRevealPathNavigation({
      rawPath: "/opt/mistyberry/MistyBerry.Workbench",
      homePath: "/home/hope",
      readDirectory,
    });

    expect(result?.fellBackToParent).toBe(true);
    expect(result?.revealedDirectoryPath).toBe("/opt/mistyberry");
    expect(result?.highlightedPath).toBe("/opt/mistyberry/MistyBerry.Workbench");
    expect(readDirectory).toHaveBeenNthCalledWith(1, "/opt/mistyberry/MistyBerry.Workbench", {
      ensureHidden: false,
    });
    expect(readDirectory).toHaveBeenNthCalledWith(2, "/opt/mistyberry", {
      ensureHidden: false,
    });
  });

  it("applies directory search filter when parent directory exceeds page size and target file is beyond page 1", async () => {
    const pageOneItem = makeEntry({
      path: "/home/hope/project/a-first.ts",
      name: "a-first.ts",
    });
    const deepItem = makeEntry({
      path: "/home/hope/project/z-target.ts",
      name: "z-target.ts",
    });

    const inspectEntry = vi.fn().mockResolvedValue({
      path: "/home/hope/project/z-target.ts",
      name: "z-target.ts",
      entryKind: "file" as const,
    });
    const readDirectory = vi
      .fn()
      .mockResolvedValueOnce(makeDirectoryList("/home/hope/project", [pageOneItem], 120))
      .mockResolvedValueOnce(makeDirectoryList("/home/hope/project", [deepItem], 1));

    const result = await resolveRevealPathNavigation({
      rawPath: "/home/hope/project/z-target.ts",
      homePath: "/home/hope",
      inspectEntry,
      readDirectory,
    });

    expect(result?.appliedSearchFilter).toBe("z-target.ts");
    expect(result?.highlightedPath).toBe("/home/hope/project/z-target.ts");
    expect(readDirectory).toHaveBeenNthCalledWith(2, "/home/hope/project", {
      ensureHidden: false,
      search: "z-target.ts",
    });
  });
});

describe("local-files Windows 11 Fluent UI token hygiene", () => {
  it("contains zero hardcoded hex, rgb(), or hsl() colors and zero redundant <h1> headers in .vue and .css files", () => {
    const srcRoot = resolve(fileURLToPath(new URL("..", import.meta.url)));
    const uiFiles: string[] = [];
    const walk = (dir: string): void => {
      for (const item of readdirSync(dir, { withFileTypes: true })) {
        const full = resolve(dir, item.name);
        if (item.isDirectory()) {
          walk(full);
        } else if (item.name.endsWith(".vue") || item.name.endsWith(".css")) {
          uiFiles.push(full);
        }
      }
    };
    walk(srcRoot);
    expect(uiFiles.length).toBeGreaterThanOrEqual(12);

    const forbiddenColorPattern = /#[0-9a-fA-F]{3,8}\b|\brgba?\s*\(|\bhsla?\s*\(/;
    for (const filePath of uiFiles) {
      const content = readFileSync(filePath, "utf8");
      expect(content, `Hardcoded color found in ${filePath}`).not.toMatch(forbiddenColorPattern);
      if (filePath.endsWith(".vue") && !filePath.endsWith("LocalFileMarkdownBlocks.vue")) {
        expect(content, `Redundant <h1> header found in ${filePath}`).not.toMatch(/<h1[\s>]/i);
      }
    }
  });
});
