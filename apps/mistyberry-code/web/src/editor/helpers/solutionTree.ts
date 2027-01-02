import type { DesktopDevEditorTreeEntry } from "@mistyberry/desktop-sdk";

export type SolutionProjectKind = "web" | "test" | "worker" | "razor" | "console" | "library";

export type SpecialFolderKind =
  | "properties"
  | "controllers"
  | "models"
  | "services"
  | "infrastructure"
  | "wwwroot"
  | "views"
  | "common"
  | "modules"
  | "config"
  | "tests"
  | null;

export interface SolutionFolderNode<TProject> {
  kind: "solution-folder";
  key: string;
  name: string;
  path: string;
  folders: SolutionFolderNode<TProject>[];
  projects: TProject[];
  totalProjects: number;
}

export interface ProjectDescriptor {
  name: string;
  relativePath: string;
  folder: string | null;
  sdk: string;
  targetFramework: string;
  outputType: string;
  isTestProject: boolean;
}

const SOLUTION_ITEM_NAMES = new Set([
  "directory.build.props",
  "directory.build.targets",
  "directory.packages.props",
  "global.json",
  "nuget.config",
  ".editorconfig",
  "readme.md",
  "agent.md",
  "agents.md",
  "mistyberry.slnx.dotsettings",
]);

const HIDDEN_PROJECT_DIRS = new Set(["bin", "obj", ".vs", ".idea", "testresults"]);

export function classifyProjectKind(project: ProjectDescriptor): SolutionProjectKind {
  if (project.isTestProject) {
    return "test";
  }
  const sdk = (project.sdk || "").toLowerCase();
  if (sdk.includes("sdk.web") || sdk.includes("blazorwebassembly")) {
    return "web";
  }
  if (sdk.includes("sdk.razor")) {
    return "razor";
  }
  if (sdk.includes("sdk.worker")) {
    return "worker";
  }
  const out = (project.outputType || "").toLowerCase();
  if (out === "exe" || out === "winexe") {
    return "console";
  }
  return "library";
}

export function projectKindLabel(kind: SolutionProjectKind): string {
  switch (kind) {
    case "web":
      return "Web 应用";
    case "test":
      return "测试项目";
    case "worker":
      return "后台服务";
    case "razor":
      return "Razor 组件库";
    case "console":
      return "可执行程序";
    case "library":
      return "类库";
  }
}

export function classifySpecialFolder(folderName: string): SpecialFolderKind {
  const lower = folderName.trim().toLowerCase();
  if (!lower) {
    return null;
  }
  if (lower === "properties") {
    return "properties";
  }
  if (lower === "controllers" || lower === "endpoints" || lower === "apis" || lower === "api") {
    return "controllers";
  }
  if (
    lower === "models" ||
    lower === "entities" ||
    lower === "contracts" ||
    lower === "dtos" ||
    lower === "viewmodels" ||
    lower === "records" ||
    lower === "schemas"
  ) {
    return "models";
  }
  if (
    lower === "services" ||
    lower === "application" ||
    lower === "domain" ||
    lower === "handlers" ||
    lower === "usecases" ||
    lower === "workers" ||
    lower === "hosting"
  ) {
    return "services";
  }
  if (
    lower === "infrastructure" ||
    lower === "persistence" ||
    lower === "data" ||
    lower === "repositories" ||
    lower === "migrations" ||
    lower === "storage"
  ) {
    return "infrastructure";
  }
  if (lower === "wwwroot" || lower === "public" || lower === "static" || lower === "assets") {
    return "wwwroot";
  }
  if (
    lower === "components" ||
    lower === "pages" ||
    lower === "views" ||
    lower === "templates" ||
    lower === "layouts"
  ) {
    return "views";
  }
  if (
    lower === "common" ||
    lower === "shared" ||
    lower === "utils" ||
    lower === "helpers" ||
    lower === "extensions" ||
    lower === "internal"
  ) {
    return "common";
  }
  if (lower === "modules" || lower === "plugins" || lower === "features" || lower === "areas") {
    return "modules";
  }
  if (
    lower === "configuration" ||
    lower === "config" ||
    lower === "options" ||
    lower === "settings"
  ) {
    return "config";
  }
  if (
    lower === "tests" ||
    lower === "test" ||
    lower === "unittests" ||
    lower === "integrationtests" ||
    lower === "__tests__"
  ) {
    return "tests";
  }
  return null;
}

export function projectDirectoryOf(projectRelativePath: string): string {
  const normalized = projectRelativePath.replace(/\\/g, "/").replace(/^\/+/, "");
  const slash = normalized.lastIndexOf("/");
  return slash > 0 ? normalized.slice(0, slash) : "";
}

export function isSolutionItemFile(entry: DesktopDevEditorTreeEntry): boolean {
  if (entry.kind !== "file") {
    return false;
  }
  const lower = entry.name.toLowerCase();
  if (SOLUTION_ITEM_NAMES.has(lower)) {
    return true;
  }
  return lower.endsWith(".props") || lower.endsWith(".targets") || lower.endsWith(".dotsettings");
}

export function filterProjectDirectoryEntries(
  entries: readonly DesktopDevEditorTreeEntry[],
  projectRelativePath: string,
  showAllFiles: boolean,
): DesktopDevEditorTreeEntry[] {
  const normalizedProject = projectRelativePath.replace(/\\/g, "/").toLowerCase();
  const filtered = entries.filter((entry) => {
    if (showAllFiles) {
      return true;
    }
    if (entry.kind === "directory" && HIDDEN_PROJECT_DIRS.has(entry.name.toLowerCase())) {
      return false;
    }
    if (
      entry.kind === "file" &&
      entry.relativePath.replace(/\\/g, "/").toLowerCase() === normalizedProject
    ) {
      return false;
    }
    return !entry.isIgnored;
  });

  return [...filtered].sort((a, b) => {
    if (a.kind !== b.kind) {
      return a.kind === "directory" ? -1 : 1;
    }
    // Rider places Properties folder at the very top of a project directory
    if (a.kind === "directory") {
      const aProps = a.name.toLowerCase() === "properties";
      const bProps = b.name.toLowerCase() === "properties";
      if (aProps !== bProps) {
        return aProps ? -1 : 1;
      }
    }
    return a.name.localeCompare(b.name, undefined, { sensitivity: "base" });
  });
}

export function buildSolutionFolderTree<TProject extends ProjectDescriptor>(
  solutionKey: string,
  projects: readonly TProject[],
): { folders: SolutionFolderNode<TProject>[]; rootProjects: TProject[] } {
  const rootFolders: SolutionFolderNode<TProject>[] = [];
  const rootProjects: TProject[] = [];
  const folderByPath = new Map<string, SolutionFolderNode<TProject>>();

  const ensureFolder = (segments: string[]): SolutionFolderNode<TProject> => {
    let parentList = rootFolders;
    let currentPath = "";
    let node!: SolutionFolderNode<TProject>;
    for (const segment of segments) {
      currentPath = currentPath ? `${currentPath}/${segment}` : segment;
      let existing = folderByPath.get(currentPath);
      if (!existing) {
        existing = {
          kind: "solution-folder",
          key: `${solutionKey}::sf::${currentPath}`,
          name: segment,
          path: currentPath,
          folders: [],
          projects: [],
          totalProjects: 0,
        };
        folderByPath.set(currentPath, existing);
        parentList.push(existing);
      }
      node = existing;
      parentList = existing.folders;
    }
    return node;
  };

  for (const project of projects) {
    const rawFolder =
      project.folder
        ?.trim()
        .replace(/\\/g, "/")
        .replace(/^\/+|\/+$/g, "") ?? "";
    if (!rawFolder) {
      rootProjects.push(project);
      continue;
    }
    const segments = rawFolder.split("/").filter(Boolean);
    if (segments.length === 0) {
      rootProjects.push(project);
      continue;
    }
    const target = ensureFolder(segments);
    target.projects.push(project);
  }

  const finalize = (node: SolutionFolderNode<TProject>): number => {
    node.folders.sort((a, b) => a.name.localeCompare(b.name, undefined, { sensitivity: "base" }));
    node.projects.sort((a, b) => a.name.localeCompare(b.name, undefined, { sensitivity: "base" }));
    let count = node.projects.length;
    for (const child of node.folders) {
      count += finalize(child);
    }
    node.totalProjects = count;
    return count;
  };

  rootFolders.sort((a, b) => a.name.localeCompare(b.name, undefined, { sensitivity: "base" }));
  for (const folder of rootFolders) {
    finalize(folder);
  }
  rootProjects.sort((a, b) => a.name.localeCompare(b.name, undefined, { sensitivity: "base" }));

  return { folders: rootFolders, rootProjects };
}

export function findOwningProject<TProject extends ProjectDescriptor>(
  projects: readonly TProject[],
  relativeFilePath: string,
): TProject | null {
  const normalizedFile = relativeFilePath.replace(/\\/g, "/").replace(/^\/+/, "");
  let best: TProject | null = null;
  let bestDirLen = -1;
  for (const project of projects) {
    const dir = projectDirectoryOf(project.relativePath);
    const matches =
      normalizedFile.toLowerCase() === project.relativePath.replace(/\\/g, "/").toLowerCase() ||
      (dir === "" ? true : normalizedFile.toLowerCase().startsWith(`${dir.toLowerCase()}/`));
    if (matches && dir.length > bestDirLen) {
      best = project;
      bestDirLen = dir.length;
    }
  }
  return best;
}
