<script setup lang="ts">
import type {
  DesktopDevEditorTreeEntry,
  DesktopDevEditorTreeQuery,
  DesktopDevEditorTreeResult,
  DesktopDevGitFileStatus,
} from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import TextInput from "@harbor/desktop-sdk/ui/TextInput.vue";
import {
  AlertCircle,
  AlertTriangle,
  Blocks,
  Box,
  CheckCircle2,
  ChevronDown,
  ChevronRight,
  Cpu,
  Crosshair,
  Database,
  Eye,
  EyeOff,
  FileCode2,
  FilePlus2,
  FlaskConical,
  Folder,
  FolderCog,
  FolderKanban,
  FolderOpen,
  FolderPlus,
  Globe,
  Hammer,
  HardDrive,
  Layers,
  LayoutGrid,
  Library,
  Link2,
  ListCollapse,
  Package,
  Pencil,
  Plus,
  Puzzle,
  RefreshCw,
  Route,
  Search,
  SlidersHorizontal,
  Sparkles,
  Terminal,
  TerminalSquare,
  Trash2,
  Upload,
  Wrench,
  X,
  XCircle,
} from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { gitStatusTone } from "../definitions/constants";
import FileIcon from "../extensions/FileIcon.vue";
import { buildGitStatusMap } from "../helpers/explorer";
import { useGitMenu, type GitAction, type MenuEvent } from "../helpers/gitMenu";
import {
  buildSolutionFolderTree,
  classifyProjectKind,
  classifySpecialFolder,
  filterProjectDirectoryEntries,
  findOwningProject,
  isSolutionItemFile,
  projectDirectoryOf,
  projectKindLabel,
  type SolutionFolderNode,
  type SolutionProjectKind,
  type SpecialFolderKind,
} from "../helpers/solutionTree";

export interface SolutionFile {
  name: string;
  relativePath: string;
  format: string;
  projectPaths: string[];
}

export interface SolutionPackage {
  id: string;
  version: string;
}

export interface SolutionProject {
  name: string;
  relativePath: string;
  folder: string | null;
  sdk: string;
  targetFramework: string;
  outputType: string;
  isTestProject: boolean;
  projectReferences: string[];
  packages: SolutionPackage[];
}

export interface SolutionInspectResult {
  rootPath: string;
  dotnetVersion: string | null;
  solutions: SolutionFile[];
  projects: SolutionProject[];
}

export interface SolutionBuildInput {
  rootPath: string;
  targetRelativePath?: string | null;
  configuration?: string | null;
  noRestore?: boolean;
}

export interface SolutionDiagnostic {
  severity: "error" | "warning";
  code: string;
  message: string;
  relativePath: string;
  line: number;
  column: number;
}

export interface SolutionBuildResult {
  target: string;
  succeeded: boolean;
  exitCode: number;
  durationMs: number;
  errorCount: number;
  warningCount: number;
  diagnostics: SolutionDiagnostic[];
  output: string;
}

export interface SolutionTestInput {
  rootPath: string;
  targetRelativePath?: string | null;
  filter?: string | null;
  noBuild?: boolean;
}

export interface SolutionTestCase {
  name: string;
  outcome: "passed" | "failed" | "skipped";
  durationMs: number;
  errorMessage: string | null;
  stackTrace: string | null;
}

export interface SolutionTestResult {
  target: string;
  succeeded: boolean;
  exitCode: number;
  durationMs: number;
  total: number;
  passed: number;
  failed: number;
  skipped: number;
  cases: SolutionTestCase[];
  output: string;
}

export interface SolutionPackageInput {
  rootPath: string;
  projectRelativePath: string;
  action: "add" | "remove";
  packageId: string;
  version?: string | null;
}

export interface SolutionReferenceInput {
  rootPath: string;
  projectRelativePath: string;
  targetProjectRelativePath: string;
  action: "add" | "remove";
}

export interface SolutionMutationResult {
  action: string;
  summary: string;
  output: string;
}

export interface SolutionExplorerApi {
  inspectSolution(rootPath: string): Promise<SolutionInspectResult>;
  buildSolution(input: SolutionBuildInput): Promise<SolutionBuildResult>;
  testSolution(input: SolutionTestInput): Promise<SolutionTestResult>;
  manageSolutionPackage(input: SolutionPackageInput): Promise<SolutionMutationResult>;
  manageSolutionReference(input: SolutionReferenceInput): Promise<SolutionMutationResult>;
  tree(query: DesktopDevEditorTreeQuery): Promise<DesktopDevEditorTreeResult>;
}

type ActiveTab = "tree" | "build" | "test";

interface SolutionGroup {
  key: string;
  solution: SolutionFile | null;
  projects: SolutionProject[];
}

type FlatSolutionRow =
  | {
      kind: "solution";
      key: string;
      depth: number;
      group: SolutionGroup;
      expanded: boolean;
    }
  | {
      kind: "solution-items";
      key: string;
      depth: number;
      count: number;
      expanded: boolean;
    }
  | {
      kind: "solution-folder";
      key: string;
      depth: number;
      node: SolutionFolderNode<SolutionProject>;
      expanded: boolean;
    }
  | {
      kind: "project";
      key: string;
      depth: number;
      project: SolutionProject;
      projectKind: SolutionProjectKind;
      expanded: boolean;
      gitStatus: string | null;
    }
  | {
      kind: "dependencies";
      key: string;
      depth: number;
      project: SolutionProject;
      totalDeps: number;
      expanded: boolean;
    }
  | {
      kind: "dep-refs";
      key: string;
      depth: number;
      project: SolutionProject;
      expanded: boolean;
    }
  | {
      kind: "dep-ref-item";
      key: string;
      depth: number;
      project: SolutionProject;
      targetPath: string;
      displayName: string;
    }
  | {
      kind: "dep-pkgs";
      key: string;
      depth: number;
      project: SolutionProject;
      expanded: boolean;
    }
  | {
      kind: "dep-pkg-item";
      key: string;
      depth: number;
      project: SolutionProject;
      pkg: SolutionPackage;
    }
  | {
      kind: "fs-loading";
      key: string;
      depth: number;
    }
  | {
      kind: "fs-dir";
      key: string;
      depth: number;
      entry: DesktopDevEditorTreeEntry;
      special: SpecialFolderKind;
      expanded: boolean;
      dimmed: boolean;
      gitStatus: string | null;
    }
  | {
      kind: "fs-file";
      key: string;
      depth: number;
      entry: DesktopDevEditorTreeEntry;
      dimmed: boolean;
      active: boolean;
      gitStatus: string | null;
      missing?: boolean;
    };

const props = defineProps<{
  rootPath: string;
  canWrite: boolean;
  api: SolutionExplorerApi;
  activeFilePath?: string | null;
  changes?: readonly DesktopDevGitFileStatus[];
  gitColors?: boolean;
  revision?: number;
}>();

const emit = defineEmits<{
  "open-file": [relativePath: string, reveal?: { line: number; column: number }];
  "refresh-explorer": [];
  "create-file": [parentDir?: string];
  "create-directory": [parentDir?: string];
  "upload-files": [targetDir?: string];
  rename: [entry: DesktopDevEditorTreeEntry];
  delete: [entry: DesktopDevEditorTreeEntry];
}>();

const menu = useGitMenu();

const activeTab = ref<ActiveTab>("tree");
const loading = ref(false);
const buildingTarget = ref<string | null>(null);
const testingTarget = ref<string | null>(null);
const mutating = ref(false);
const errorMessage = ref("");
const statusMessage = ref("");

const inspection = ref<SolutionInspectResult | null>(null);
const buildResult = ref<SolutionBuildResult | null>(null);
const testResult = ref<SolutionTestResult | null>(null);
const showRawBuildOutput = ref(false);
const showRawTestOutput = ref(false);
const expandedTestCase = ref<string | null>(null);

// Rider-style view controls
const filterText = ref("");
const showAllFiles = ref(false);
const rootSolutionItems = ref<DesktopDevEditorTreeEntry[]>([]);

// Expansion states
const expandedSolutions = ref<Record<string, boolean>>({});
const expandedSolutionItems = ref<Record<string, boolean>>({});
const expandedSolutionFolders = ref<Record<string, boolean>>({});
const expandedProjects = ref<Record<string, boolean>>({});
const expandedDeps = ref<Record<string, boolean>>({});
const expandedSections = ref<Record<string, boolean>>({});
const expandedDirs = ref<Record<string, boolean>>({});

// Lazy-loaded directory entries cache (relativePath -> entries)
const dirEntries = ref<Record<string, DesktopDevEditorTreeEntry[]>>({});
const loadingDirs = ref<Record<string, boolean>>({});

// Add NuGet Package modal state
const pkgModalOpen = ref(false);
const pkgTargetProject = ref<SolutionProject | null>(null);
const pkgIdDraft = ref("");
const pkgVersionDraft = ref("");
const pkgError = ref("");

// Add Project Reference modal state
const refModalOpen = ref(false);
const refTargetProject = ref<SolutionProject | null>(null);
const refSelectedTarget = ref("");
const refError = ref("");

const isBusy = computed(
  () =>
    loading.value ||
    buildingTarget.value !== null ||
    testingTarget.value !== null ||
    mutating.value,
);

const projectMap = computed(() => {
  const map = new Map<string, SolutionProject>();
  for (const project of inspection.value?.projects ?? []) {
    map.set(project.relativePath, project);
  }
  return map;
});

const solutionGroups = computed<SolutionGroup[]>(() => {
  const data = inspection.value;
  if (!data) {
    return [];
  }
  const assigned = new Set<string>();
  const groups: SolutionGroup[] = [];

  for (const solution of data.solutions) {
    const projects: SolutionProject[] = [];
    for (const relPath of solution.projectPaths) {
      const proj = projectMap.value.get(relPath);
      if (proj) {
        projects.push(proj);
        assigned.add(proj.relativePath);
      }
    }
    groups.push({ key: solution.relativePath, solution, projects });
  }

  const standalone = data.projects.filter((project) => !assigned.has(project.relativePath));
  if (standalone.length > 0) {
    groups.push({ key: "__standalone__", solution: null, projects: standalone });
  }
  return groups;
});

const primarySolutionPath = computed<string | null>(
  () => inspection.value?.solutions[0]?.relativePath ?? null,
);

const availableReferenceTargets = computed<SolutionProject[]>(() => {
  const source = refTargetProject.value;
  if (!source || !inspection.value) {
    return [];
  }
  const existing = new Set(source.projectReferences);
  return inspection.value.projects.filter(
    (candidate) =>
      candidate.relativePath !== source.relativePath && !existing.has(candidate.relativePath),
  );
});

const buildBadgeCount = computed(() => {
  if (!buildResult.value) {
    return 0;
  }
  return buildResult.value.errorCount + buildResult.value.warningCount;
});

const normalizedFilter = computed(() => filterText.value.trim().toLowerCase());

function formatError(err: unknown): string {
  return err instanceof Error ? err.message : String(err);
}

function projectNameByPath(relativePath: string): string {
  const found = projectMap.value.get(relativePath);
  if (found) {
    return found.name;
  }
  const fileName = relativePath.split("/").pop() ?? relativePath;
  return fileName.replace(/\.csproj$/i, "");
}

function isSolutionExpanded(key: string): boolean {
  return expandedSolutions.value[key] ?? true;
}

function isSolutionItemsExpanded(key: string): boolean {
  return expandedSolutionItems.value[key] ?? false;
}

function isSolutionFolderExpanded(key: string): boolean {
  return expandedSolutionFolders.value[key] ?? true;
}

function isProjectExpanded(relativePath: string): boolean {
  return expandedProjects.value[relativePath] ?? false;
}

function isDepsExpanded(relativePath: string): boolean {
  return expandedDeps.value[relativePath] ?? false;
}

function sectionKey(projectPath: string, section: "refs" | "pkgs"): string {
  return `${projectPath}::${section}`;
}

function isSectionExpanded(projectPath: string, section: "refs" | "pkgs"): boolean {
  return expandedSections.value[sectionKey(projectPath, section)] ?? true;
}

function isDirExpanded(relativePath: string): boolean {
  return expandedDirs.value[relativePath] ?? false;
}

async function loadDirectory(relativePath: string, force = false): Promise<void> {
  if (!props.rootPath) {
    return;
  }
  if (!force && Object.hasOwn(dirEntries.value, relativePath)) {
    return;
  }
  loadingDirs.value = { ...loadingDirs.value, [relativePath]: true };
  try {
    const result = await props.api.tree({
      rootPath: props.rootPath,
      relativePath: relativePath || undefined,
      includeIgnored: showAllFiles.value,
    });
    dirEntries.value = {
      ...dirEntries.value,
      [relativePath]: result.items,
    };
  } catch (err) {
    errorMessage.value = `读取目录 ${relativePath || "/"} 失败：${formatError(err)}`;
  } finally {
    const next = { ...loadingDirs.value };
    delete next[relativePath];
    loadingDirs.value = next;
  }
}

async function loadRootSolutionItems(): Promise<void> {
  if (!props.rootPath) {
    rootSolutionItems.value = [];
    return;
  }
  try {
    const result = await props.api.tree({
      rootPath: props.rootPath,
      includeIgnored: false,
    });
    rootSolutionItems.value = result.items
      .filter((entry) => isSolutionItemFile(entry))
      .sort((a, b) => a.name.localeCompare(b.name, undefined, { sensitivity: "base" }));
  } catch {
    rootSolutionItems.value = [];
  }
}

function toggleSolution(key: string): void {
  expandedSolutions.value = {
    ...expandedSolutions.value,
    [key]: !isSolutionExpanded(key),
  };
}

function toggleSolutionItems(key: string): void {
  expandedSolutionItems.value = {
    ...expandedSolutionItems.value,
    [key]: !isSolutionItemsExpanded(key),
  };
}

function toggleSolutionFolder(key: string): void {
  expandedSolutionFolders.value = {
    ...expandedSolutionFolders.value,
    [key]: !isSolutionFolderExpanded(key),
  };
}

async function toggleProject(project: SolutionProject): Promise<void> {
  const next = !isProjectExpanded(project.relativePath);
  expandedProjects.value = {
    ...expandedProjects.value,
    [project.relativePath]: next,
  };
  if (next) {
    const dir = projectDirectoryOf(project.relativePath);
    await loadDirectory(dir);
  }
}

function toggleDeps(projectPath: string): void {
  expandedDeps.value = {
    ...expandedDeps.value,
    [projectPath]: !isDepsExpanded(projectPath),
  };
}

function toggleSection(projectPath: string, section: "refs" | "pkgs"): void {
  const key = sectionKey(projectPath, section);
  expandedSections.value = {
    ...expandedSections.value,
    [key]: !isSectionExpanded(projectPath, section),
  };
}

async function toggleDirectory(relativePath: string): Promise<void> {
  const next = !isDirExpanded(relativePath);
  expandedDirs.value = {
    ...expandedDirs.value,
    [relativePath]: next,
  };
  if (next) {
    await loadDirectory(relativePath);
  }
}

function collapseAll(): void {
  expandedSolutionItems.value = {};
  expandedProjects.value = {};
  expandedDeps.value = {};
  expandedDirs.value = {};
  const collapsedFolders: Record<string, boolean> = {};
  for (const key of Object.keys(expandedSolutionFolders.value)) {
    collapsedFolders[key] = false;
  }
  expandedSolutionFolders.value = collapsedFolders;
}

async function locateActiveFile(): Promise<void> {
  const active = props.activeFilePath;
  if (!active || !inspection.value) {
    return;
  }
  const normalized = active.replace(/\\/g, "/").replace(/^\/+/, "");
  const owner = findOwningProject(inspection.value.projects, normalized);
  if (!owner) {
    // Could be a root solution item
    const primary = solutionGroups.value[0];
    if (primary && rootSolutionItems.value.some((item) => item.relativePath === normalized)) {
      expandedSolutions.value = { ...expandedSolutions.value, [primary.key]: true };
      expandedSolutionItems.value = { ...expandedSolutionItems.value, [primary.key]: true };
    }
    return;
  }

  // Expand owning solution and solution folders
  const group = solutionGroups.value.find((g) =>
    g.projects.some((p) => p.relativePath === owner.relativePath),
  );
  if (group) {
    expandedSolutions.value = { ...expandedSolutions.value, [group.key]: true };
    if (owner.folder) {
      const parts = owner.folder.split("/").filter(Boolean);
      let acc = "";
      const nextFolders = { ...expandedSolutionFolders.value };
      for (const part of parts) {
        acc = acc ? `${acc}/${part}` : part;
        nextFolders[`${group.key}::sf::${acc}`] = true;
      }
      expandedSolutionFolders.value = nextFolders;
    }
  }

  // Expand project and walk ancestor directories
  expandedProjects.value = { ...expandedProjects.value, [owner.relativePath]: true };
  const projDir = projectDirectoryOf(owner.relativePath);
  await loadDirectory(projDir);

  if (normalized.toLowerCase() !== owner.relativePath.toLowerCase()) {
    const rest = projDir ? normalized.slice(projDir.length + 1) : normalized;
    const segments = rest.split("/").filter(Boolean);
    segments.pop(); // remove file name
    let cur = projDir;
    const nextDirs = { ...expandedDirs.value };
    for (const seg of segments) {
      cur = cur ? `${cur}/${seg}` : seg;
      nextDirs[cur] = true;
      await loadDirectory(cur);
    }
    expandedDirs.value = nextDirs;
  }
}

async function toggleShowAllFiles(): Promise<void> {
  showAllFiles.value = !showAllFiles.value;
  // Reload currently expanded directories with the new includeIgnored flag
  const toReload = new Set<string>();
  for (const [projPath, open] of Object.entries(expandedProjects.value)) {
    if (open) {
      toReload.add(projectDirectoryOf(projPath));
    }
  }
  for (const [dirPath, open] of Object.entries(expandedDirs.value)) {
    if (open) {
      toReload.add(dirPath);
    }
  }
  dirEntries.value = {};
  await Promise.all([...toReload].map((dir) => loadDirectory(dir, true)));
}

function matchesFilter(text: string): boolean {
  const q = normalizedFilter.value;
  if (!q) {
    return true;
  }
  return text.toLowerCase().includes(q);
}

function folderHasMatch(node: SolutionFolderNode<SolutionProject>): boolean {
  if (!normalizedFilter.value) {
    return true;
  }
  if (matchesFilter(node.name)) {
    return true;
  }
  if (node.projects.some((p) => matchesFilter(p.name) || matchesFilter(p.relativePath))) {
    return true;
  }
  return node.folders.some((child) => folderHasMatch(child));
}

const gitColorsEnabled = computed(() => props.gitColors !== false);
const gitStatusMap = computed(() => buildGitStatusMap(props.changes ?? []));
const deletedPaths = computed(() => {
  const result: string[] = [];
  for (const file of props.changes ?? []) {
    if (file.conflicted) continue;
    const idx = (file.indexStatus ?? "").trim().toUpperCase();
    const wt = (file.worktreeStatus ?? "").trim().toUpperCase();
    if (idx !== "D" && wt !== "D") continue;
    const normalized = file.path.replace(/\\/g, "/").replace(/^\/+|\/+$/g, "");
    if (normalized) result.push(normalized);
  }
  result.sort((a, b) => a.localeCompare(b, undefined, { sensitivity: "base" }));
  return result;
});

function resolveEntryGitStatus(entry: DesktopDevEditorTreeEntry): string | null {
  if (entry.isIgnored) {
    return null;
  }
  const normalized = entry.relativePath.replace(/\\/g, "/").replace(/^\/+|\/+$/g, "");
  return gitStatusMap.value.get(normalized) ?? entry.gitStatus ?? null;
}

function rowGitTone(row: FlatSolutionRow): "warning" | "success" | "danger" | "info" | "neutral" {
  if (!gitColorsEnabled.value) {
    return "neutral";
  }
  if (row.kind === "project") {
    return gitStatusTone(row.gitStatus);
  }
  if (row.kind === "fs-dir" || row.kind === "fs-file") {
    if (row.entry.isIgnored) {
      return "neutral";
    }
    return gitStatusTone(row.gitStatus);
  }
  return "neutral";
}

const visibleRows = computed<FlatSolutionRow[]>(() => {
  const rows: FlatSolutionRow[] = [];
  const q = normalizedFilter.value;
  const activePath = props.activeFilePath?.replace(/\\/g, "/").replace(/^\/+/, "") ?? null;

  const pushDirectoryEntries = (dirPath: string, projectPath: string, depth: number): void => {
    if (loadingDirs.value[dirPath]) {
      rows.push({ kind: "fs-loading", key: `loading::${dirPath}`, depth });
      return;
    }
    const raw = dirEntries.value[dirPath];
    if (!raw) {
      return;
    }
    const entries = filterProjectDirectoryEntries(raw, projectPath, showAllFiles.value);
    const presentDirs = new Set<string>();
    const presentFiles = new Set<string>();
    for (const entry of entries) {
      const normalized = entry.relativePath.replace(/\\/g, "/").replace(/^\/+|\/+$/g, "");
      if (entry.kind === "directory") {
        presentDirs.add(normalized);
      } else {
        presentFiles.add(normalized);
      }
      const dimmed = entry.isIgnored || /^(bin|obj)$/i.test(entry.name);
      const gitStatus = resolveEntryGitStatus(entry);
      if (entry.kind === "directory") {
        const expanded = isDirExpanded(entry.relativePath);
        rows.push({
          kind: "fs-dir",
          key: `dir::${entry.relativePath}`,
          depth,
          entry,
          special: classifySpecialFolder(entry.name),
          expanded,
          dimmed,
          gitStatus,
        });
        if (expanded) {
          pushDirectoryEntries(entry.relativePath, projectPath, depth + 1);
        }
      } else {
        if (q && !matchesFilter(entry.name) && !matchesFilter(entry.relativePath)) {
          continue;
        }
        rows.push({
          kind: "fs-file",
          key: `file::${entry.relativePath}`,
          depth,
          entry,
          dimmed,
          active: activePath === entry.relativePath,
          gitStatus,
        });
      }
    }

    const prefix = dirPath ? `${dirPath.replace(/\\/g, "/").replace(/^\/+|\/+$/g, "")}/` : "";
    for (const path of deletedPaths.value) {
      if (prefix && !path.startsWith(prefix)) continue;
      if (presentFiles.has(path)) continue;
      const tail = prefix ? path.slice(prefix.length) : path;
      if (!tail) continue;
      const slash = tail.indexOf("/");
      if (slash > 0) {
        const firstChildDir = prefix + tail.slice(0, slash);
        if (presentDirs.has(firstChildDir)) {
          continue;
        }
      }
      if (q && !matchesFilter(tail) && !matchesFilter(path)) {
        continue;
      }
      rows.push({
        kind: "fs-file",
        key: `deleted::${path}`,
        depth,
        entry: {
          name: tail,
          relativePath: path,
          kind: "file",
          sizeBytes: 0,
          updatedAt: "",
          gitStatus: "D",
          isIgnored: false,
          hasChildren: false,
        },
        dimmed: false,
        active: false,
        gitStatus: "D",
        missing: true,
      });
    }
  };

  const pushProject = (project: SolutionProject, depth: number): void => {
    if (q && !matchesFilter(project.name) && !matchesFilter(project.relativePath)) {
      // Allow project if it is expanded and has matching cached files, otherwise skip
      if (!isProjectExpanded(project.relativePath)) {
        return;
      }
    }
    const expanded = isProjectExpanded(project.relativePath);
    const projDir = projectDirectoryOf(project.relativePath);
    const projRel = project.relativePath.replace(/\\/g, "/").replace(/^\/+|\/+$/g, "");
    const projGitStatus =
      (projDir ? gitStatusMap.value.get(projDir) : undefined) ??
      gitStatusMap.value.get(projRel) ??
      null;
    rows.push({
      kind: "project",
      key: `proj::${project.relativePath}`,
      depth,
      project,
      projectKind: classifyProjectKind(project),
      expanded,
      gitStatus: projGitStatus,
    });
    if (!expanded) {
      return;
    }

    // 1. Dependencies virtual node (Rider style: always first inside project)
    const depsExpanded = isDepsExpanded(project.relativePath);
    const totalDeps = project.projectReferences.length + project.packages.length;
    rows.push({
      kind: "dependencies",
      key: `deps::${project.relativePath}`,
      depth: depth + 1,
      project,
      totalDeps,
      expanded: depsExpanded,
    });
    if (depsExpanded) {
      const refsExpanded = isSectionExpanded(project.relativePath, "refs");
      rows.push({
        kind: "dep-refs",
        key: `refs::${project.relativePath}`,
        depth: depth + 2,
        project,
        expanded: refsExpanded,
      });
      if (refsExpanded) {
        for (const targetPath of project.projectReferences) {
          rows.push({
            kind: "dep-ref-item",
            key: `ref::${project.relativePath}::${targetPath}`,
            depth: depth + 3,
            project,
            targetPath,
            displayName: projectNameByPath(targetPath),
          });
        }
      }

      const pkgsExpanded = isSectionExpanded(project.relativePath, "pkgs");
      rows.push({
        kind: "dep-pkgs",
        key: `pkgs::${project.relativePath}`,
        depth: depth + 2,
        project,
        expanded: pkgsExpanded,
      });
      if (pkgsExpanded) {
        for (const pkg of project.packages) {
          rows.push({
            kind: "dep-pkg-item",
            key: `pkg::${project.relativePath}::${pkg.id}`,
            depth: depth + 3,
            project,
            pkg,
          });
        }
      }
    }

    // 2. Physical project files & folders
    pushDirectoryEntries(projDir, project.relativePath, depth + 1);
  };

  const pushSolutionFolder = (node: SolutionFolderNode<SolutionProject>, depth: number): void => {
    if (!folderHasMatch(node)) {
      return;
    }
    const expanded = q ? true : isSolutionFolderExpanded(node.key);
    rows.push({
      kind: "solution-folder",
      key: node.key,
      depth,
      node,
      expanded,
    });
    if (!expanded) {
      return;
    }
    for (const childFolder of node.folders) {
      pushSolutionFolder(childFolder, depth + 1);
    }
    for (const project of node.projects) {
      pushProject(project, depth + 1);
    }
  };

  for (const [i, group] of solutionGroups.value.entries()) {
    const expanded = isSolutionExpanded(group.key);
    rows.push({
      kind: "solution",
      key: `sln::${group.key}`,
      depth: 0,
      group,
      expanded,
    });
    if (!expanded) {
      continue;
    }

    // Show Solution Items under the primary solution
    if (i === 0 && group.solution && rootSolutionItems.value.length > 0) {
      const itemsExpanded = isSolutionItemsExpanded(group.key);
      rows.push({
        kind: "solution-items",
        key: `sln-items::${group.key}`,
        depth: 1,
        count: rootSolutionItems.value.length,
        expanded: itemsExpanded,
      });
      if (itemsExpanded) {
        for (const item of rootSolutionItems.value) {
          if (q && !matchesFilter(item.name)) {
            continue;
          }
          rows.push({
            kind: "fs-file",
            key: `sln-item::${item.relativePath}`,
            depth: 2,
            entry: item,
            dimmed: false,
            active: activePath === item.relativePath,
            gitStatus: resolveEntryGitStatus(item),
          });
        }
      }
    }

    const { folders, rootProjects } = buildSolutionFolderTree(group.key, group.projects);
    for (const folder of folders) {
      pushSolutionFolder(folder, 1);
    }
    for (const project of rootProjects) {
      pushProject(project, 1);
    }
  }

  return rows;
});

function openRowContextMenu(event: MenuEvent, row: FlatSolutionRow): void {
  if (!menu.value || (row.kind === "fs-file" && row.missing)) {
    return;
  }
  const actions: GitAction[] = [];

  if (row.kind === "solution") {
    const target = row.group.solution?.relativePath ?? null;
    actions.push(
      {
        label: "构建解决方案",
        icon: Hammer,
        run: () => void runBuild(target),
      },
      {
        label: "运行解决方案测试",
        icon: FlaskConical,
        run: () => void runTests(target),
      },
    );
    if (row.group.solution) {
      actions.push({
        label: `编辑 ${row.group.solution.name}`,
        icon: FileCode2,
        divider: true,
        run: () => emit("open-file", row.group.solution!.relativePath),
      });
    }
    actions.push({
      label: "刷新解决方案",
      icon: RefreshCw,
      divider: true,
      run: () => void refreshSolution(),
    });
    menu.value.open(event, row.group.solution?.name ?? "独立项目", actions);
    return;
  }

  if (row.kind === "project") {
    const project = row.project;
    const projDir = projectDirectoryOf(project.relativePath);
    actions.push(
      {
        label: "构建项目",
        icon: Hammer,
        run: () => void runBuild(project.relativePath),
      },
      {
        label: "运行测试",
        icon: FlaskConical,
        run: () => void runTests(project.relativePath),
      },
      {
        label: "编辑 .csproj 文件",
        icon: FileCode2,
        divider: true,
        run: () => emit("open-file", project.relativePath),
      },
    );
    if (props.canWrite) {
      actions.push(
        {
          label: "新建文件…",
          icon: FilePlus2,
          divider: true,
          run: () => emit("create-file", projDir),
        },
        {
          label: "新建文件夹…",
          icon: FolderPlus,
          run: () => emit("create-directory", projDir),
        },
        {
          label: "上传或复制文件…",
          icon: Upload,
          run: () => emit("upload-files", projDir),
        },
        {
          label: "添加 NuGet 包…",
          icon: Package,
          divider: true,
          run: () => openAddPackageModal(project),
        },
        {
          label: "添加项目引用…",
          icon: Link2,
          run: () => openAddReferenceModal(project),
        },
      );
    }
    menu.value.open(event, project.name, actions);
    return;
  }

  if (row.kind === "fs-dir") {
    if (props.canWrite) {
      actions.push(
        {
          label: "新建文件…",
          icon: FilePlus2,
          run: () => emit("create-file", row.entry.relativePath),
        },
        {
          label: "新建文件夹…",
          icon: FolderPlus,
          run: () => emit("create-directory", row.entry.relativePath),
        },
        {
          label: "上传或复制文件…",
          icon: Upload,
          run: () => emit("upload-files", row.entry.relativePath),
        },
        {
          label: "重命名…",
          icon: Pencil,
          divider: true,
          run: () => emit("rename", row.entry),
        },
        {
          label: "删除…",
          icon: Trash2,
          danger: true,
          run: () => emit("delete", row.entry),
        },
      );
      menu.value.open(event, row.entry.name, actions);
    }
    return;
  }

  if (row.kind === "fs-file") {
    actions.push({
      label: "打开文件",
      icon: FileCode2,
      run: () => emit("open-file", row.entry.relativePath),
    });
    if (props.canWrite) {
      actions.push(
        {
          label: "重命名…",
          icon: Pencil,
          divider: true,
          run: () => emit("rename", row.entry),
        },
        {
          label: "删除…",
          icon: Trash2,
          danger: true,
          run: () => emit("delete", row.entry),
        },
      );
    }
    menu.value.open(event, row.entry.name, actions);
  }
}

async function refreshSolution(): Promise<void> {
  if (!props.rootPath) {
    inspection.value = null;
    rootSolutionItems.value = [];
    dirEntries.value = {};
    return;
  }
  loading.value = true;
  errorMessage.value = "";
  try {
    const [inspectResult] = await Promise.all([
      props.api.inspectSolution(props.rootPath),
      loadRootSolutionItems(),
    ]);
    inspection.value = inspectResult;

    // Reload any currently expanded directories so newly created/deleted files appear
    const toReload = new Set<string>();
    for (const [projPath, open] of Object.entries(expandedProjects.value)) {
      if (open) {
        toReload.add(projectDirectoryOf(projPath));
      }
    }
    for (const [dirPath, open] of Object.entries(expandedDirs.value)) {
      if (open) {
        toReload.add(dirPath);
      }
    }
    dirEntries.value = {};
    await Promise.all([...toReload].map((dir) => loadDirectory(dir, true)));
  } catch (err) {
    errorMessage.value = `加载解决方案失败：${formatError(err)}`;
  } finally {
    loading.value = false;
  }
}

async function runBuild(targetRelativePath?: string | null): Promise<void> {
  if (!props.rootPath || isBusy.value) {
    return;
  }
  const target = targetRelativePath ?? primarySolutionPath.value;
  buildingTarget.value = target ?? "__workspace__";
  errorMessage.value = "";
  statusMessage.value = "";
  activeTab.value = "build";
  try {
    const result = await props.api.buildSolution({
      rootPath: props.rootPath,
      targetRelativePath: target,
    });
    buildResult.value = result;
    statusMessage.value = result.succeeded
      ? `构建成功（${result.durationMs} ms）`
      : `构建失败：${result.errorCount} 个错误，${result.warningCount} 个警告`;
  } catch (err) {
    errorMessage.value = `构建执行失败：${formatError(err)}`;
  } finally {
    buildingTarget.value = null;
  }
}

async function runTests(targetRelativePath?: string | null): Promise<void> {
  if (!props.rootPath || isBusy.value) {
    return;
  }
  const target = targetRelativePath ?? primarySolutionPath.value;
  testingTarget.value = target ?? "__workspace__";
  errorMessage.value = "";
  statusMessage.value = "";
  activeTab.value = "test";
  expandedTestCase.value = null;
  try {
    const result = await props.api.testSolution({
      rootPath: props.rootPath,
      targetRelativePath: target,
    });
    testResult.value = result;
    statusMessage.value = result.succeeded
      ? `测试通过：${result.passed}/${result.total}（${result.durationMs} ms）`
      : `测试存在失败：通过 ${result.passed}，失败 ${result.failed}，跳过 ${result.skipped}`;
  } catch (err) {
    errorMessage.value = `测试执行失败：${formatError(err)}`;
  } finally {
    testingTarget.value = null;
  }
}

function openAddPackageModal(project: SolutionProject): void {
  if (!props.canWrite) {
    return;
  }
  pkgTargetProject.value = project;
  pkgIdDraft.value = "";
  pkgVersionDraft.value = "";
  pkgError.value = "";
  pkgModalOpen.value = true;
}

function resetPackageModal(): void {
  pkgIdDraft.value = "";
  pkgVersionDraft.value = "";
  pkgError.value = "";
}

async function submitAddPackage(): Promise<void> {
  const project = pkgTargetProject.value;
  const packageId = pkgIdDraft.value.trim();
  const version = pkgVersionDraft.value.trim();
  if (!project) {
    return;
  }
  if (!packageId) {
    pkgError.value = "请输入 NuGet 包 ID";
    return;
  }
  mutating.value = true;
  pkgError.value = "";
  errorMessage.value = "";
  try {
    const res = await props.api.manageSolutionPackage({
      rootPath: props.rootPath,
      projectRelativePath: project.relativePath,
      action: "add",
      packageId,
      version: version || null,
    });
    statusMessage.value = res.summary || `已添加包 ${packageId}`;
    pkgModalOpen.value = false;
    await refreshSolution();
    emit("refresh-explorer");
  } catch (err) {
    pkgError.value = `添加包失败：${formatError(err)}`;
  } finally {
    mutating.value = false;
  }
}

async function removePackage(project: SolutionProject, pkg: SolutionPackage): Promise<void> {
  if (!props.canWrite || isBusy.value) {
    return;
  }
  mutating.value = true;
  errorMessage.value = "";
  try {
    const res = await props.api.manageSolutionPackage({
      rootPath: props.rootPath,
      projectRelativePath: project.relativePath,
      action: "remove",
      packageId: pkg.id,
    });
    statusMessage.value = res.summary || `已移除包 ${pkg.id}`;
    await refreshSolution();
    emit("refresh-explorer");
  } catch (err) {
    errorMessage.value = `移除包失败：${formatError(err)}`;
  } finally {
    mutating.value = false;
  }
}

function openAddReferenceModal(project: SolutionProject): void {
  if (!props.canWrite) {
    return;
  }
  refTargetProject.value = project;
  refSelectedTarget.value = "";
  refError.value = "";
  const candidates = (inspection.value?.projects ?? []).filter(
    (p) =>
      p.relativePath !== project.relativePath &&
      !project.projectReferences.includes(p.relativePath),
  );
  const firstCandidate = candidates[0];
  if (firstCandidate) {
    refSelectedTarget.value = firstCandidate.relativePath;
  }
  refModalOpen.value = true;
}

function resetReferenceModal(): void {
  refSelectedTarget.value = "";
  refError.value = "";
}

async function submitAddReference(): Promise<void> {
  const project = refTargetProject.value;
  const target = refSelectedTarget.value;
  if (!project) {
    return;
  }
  if (!target) {
    refError.value = "请选择目标项目";
    return;
  }
  mutating.value = true;
  refError.value = "";
  errorMessage.value = "";
  try {
    const res = await props.api.manageSolutionReference({
      rootPath: props.rootPath,
      projectRelativePath: project.relativePath,
      targetProjectRelativePath: target,
      action: "add",
    });
    statusMessage.value = res.summary || "已添加项目引用";
    refModalOpen.value = false;
    await refreshSolution();
    emit("refresh-explorer");
  } catch (err) {
    refError.value = `添加引用失败：${formatError(err)}`;
  } finally {
    mutating.value = false;
  }
}

async function removeReference(project: SolutionProject, targetPath: string): Promise<void> {
  if (!props.canWrite || isBusy.value) {
    return;
  }
  mutating.value = true;
  errorMessage.value = "";
  try {
    const res = await props.api.manageSolutionReference({
      rootPath: props.rootPath,
      projectRelativePath: project.relativePath,
      targetProjectRelativePath: targetPath,
      action: "remove",
    });
    statusMessage.value = res.summary || "已移除项目引用";
    await refreshSolution();
    emit("refresh-explorer");
  } catch (err) {
    errorMessage.value = `移除引用失败：${formatError(err)}`;
  } finally {
    mutating.value = false;
  }
}

function revealDiagnostic(diag: SolutionDiagnostic): void {
  if (!diag.relativePath) {
    return;
  }
  emit("open-file", diag.relativePath, {
    line: Math.max(1, diag.line),
    column: Math.max(1, diag.column),
  });
}

function toggleTestCaseDetail(name: string): void {
  expandedTestCase.value = expandedTestCase.value === name ? null : name;
}

watch(
  () => props.rootPath,
  () => {
    buildResult.value = null;
    testResult.value = null;
    statusMessage.value = "";
    errorMessage.value = "";
    expandedSolutions.value = {};
    expandedSolutionItems.value = {};
    expandedSolutionFolders.value = {};
    expandedProjects.value = {};
    expandedDeps.value = {};
    expandedDirs.value = {};
    dirEntries.value = {};
    void refreshSolution();
  },
  { immediate: true },
);

watch(
  () => props.revision,
  () => {
    if (props.rootPath && inspection.value) {
      void refreshSolution();
    }
  },
);
</script>

<template>
  <div class="cs-sln-panel">
    <!-- Rider-style Top Toolbar -->
    <div class="cs-sln-toolbar">
      <div class="cs-sln-toolbar-left">
        <span
          v-if="inspection?.dotnetVersion"
          class="cs-sln-sdk-pill"
          :title="`已检测到 .NET SDK ${inspection.dotnetVersion}`"
        >
          .NET {{ inspection.dotnetVersion }}
        </span>
        <span
          v-else-if="inspection"
          class="cs-sln-sdk-pill is-warn"
          title="宿主机未检测到 dotnet CLI"
        >
          无 dotnet
        </span>
      </div>
      <div class="cs-sln-toolbar-actions">
        <button
          type="button"
          class="cs-sln-icon-btn"
          :disabled="!rootPath || isBusy"
          title="构建解决方案 (dotnet build)"
          @click="runBuild()"
        >
          <Hammer :size="14" />
        </button>
        <button
          type="button"
          class="cs-sln-icon-btn"
          :disabled="!rootPath || isBusy"
          title="运行解决方案测试 (dotnet test)"
          @click="runTests()"
        >
          <FlaskConical :size="14" />
        </button>
        <button
          type="button"
          class="cs-sln-icon-btn"
          :class="{ 'is-active': showAllFiles }"
          :disabled="!rootPath"
          :title="
            showAllFiles
              ? '隐藏 bin/obj 与忽略文件（解决方案视图）'
              : '显示所有文件（包含 bin/obj 与 .csproj）'
          "
          @click="toggleShowAllFiles"
        >
          <Eye v-if="showAllFiles" :size="14" />
          <EyeOff v-else :size="14" />
        </button>
        <button
          type="button"
          class="cs-sln-icon-btn"
          :disabled="!activeFilePath || !inspection"
          title="定位当前打开的文件"
          @click="locateActiveFile"
        >
          <Crosshair :size="14" />
        </button>
        <button
          type="button"
          class="cs-sln-icon-btn"
          :disabled="!inspection"
          title="全部折叠"
          @click="collapseAll"
        >
          <ListCollapse :size="14" />
        </button>
        <button
          type="button"
          class="cs-sln-icon-btn"
          :disabled="!rootPath || loading"
          title="刷新解决方案"
          @click="refreshSolution"
        >
          <RefreshCw :size="14" :class="{ 'cs-sln-spin': loading }" />
        </button>
      </div>
    </div>

    <!-- Segmented View Tabs -->
    <div class="cs-sln-tabs" role="tablist">
      <button
        type="button"
        role="tab"
        class="cs-sln-tab"
        :aria-selected="activeTab === 'tree'"
        @click="activeTab = 'tree'"
      >
        <span>解决方案</span>
        <span v-if="inspection" class="cs-sln-badge">{{ inspection.projects.length }}</span>
      </button>
      <button
        type="button"
        role="tab"
        class="cs-sln-tab"
        :aria-selected="activeTab === 'build'"
        @click="activeTab = 'build'"
      >
        <span>构建</span>
        <span
          v-if="buildBadgeCount > 0"
          class="cs-sln-badge"
          :class="buildResult?.errorCount ? 'is-err' : 'is-warn'"
        >
          {{ buildBadgeCount }}
        </span>
      </button>
      <button
        type="button"
        role="tab"
        class="cs-sln-tab"
        :aria-selected="activeTab === 'test'"
        @click="activeTab = 'test'"
      >
        <span>测试</span>
        <span
          v-if="testResult"
          class="cs-sln-badge"
          :class="testResult.failed > 0 ? 'is-err' : 'is-ok'"
        >
          {{ testResult.passed }}/{{ testResult.total }}
        </span>
      </button>
    </div>

    <!-- Quick Filter Bar (Tree Tab) -->
    <div v-if="activeTab === 'tree' && inspection" class="cs-sln-filter-bar">
      <Search :size="13" class="cs-sln-filter-icon" />
      <input
        v-model="filterText"
        type="text"
        class="cs-sln-filter-input"
        placeholder="筛选项目或已展开文件…"
      />
      <button
        v-if="filterText"
        type="button"
        class="cs-sln-filter-clear"
        title="清除筛选"
        @click="filterText = ''"
      >
        <X :size="12" />
      </button>
    </div>

    <!-- Feedback Banners -->
    <div v-if="errorMessage" class="cs-sln-banner is-err" role="alert">
      <AlertCircle :size="14" />
      <span>{{ errorMessage }}</span>
    </div>
    <div v-else-if="statusMessage" class="cs-sln-banner is-info" role="status">
      <span>{{ statusMessage }}</span>
    </div>

    <!-- Empty Workspace -->
    <div v-if="!rootPath" class="cs-sln-empty">
      <p>请先打开一个包含 .NET 解决方案或项目的工作区。</p>
    </div>

    <!-- TAB 1: Rider-style Solution Explorer Tree -->
    <div v-else-if="activeTab === 'tree'" class="cs-sln-body">
      <div v-if="loading && !inspection" class="cs-sln-empty">正在扫描解决方案与项目结构…</div>
      <div v-else-if="solutionGroups.length === 0" class="cs-sln-empty">
        当前工作区未检测到 .slnx / .sln / .csproj 文件。
      </div>

      <div v-else class="cs-sln-tree" role="tree">
        <div
          v-for="row in visibleRows"
          :key="row.key"
          class="cs-sln-row"
          :data-tone="rowGitTone(row)"
          :class="[
            `is-${row.kind}`,
            {
              'is-active': row.kind === 'fs-file' && row.active,
              'is-dimmed': (row.kind === 'fs-dir' || row.kind === 'fs-file') && row.dimmed,
              'is-missing': row.kind === 'fs-file' && !!row.missing,
            },
          ]"
          :style="{ paddingLeft: `${row.depth * 14 + 8}px` }"
          :title="
            row.kind === 'project'
              ? `${row.project.relativePath} · ${projectKindLabel(row.projectKind)} (${row.project.targetFramework || 'default'})`
              : row.kind === 'fs-file'
                ? row.missing
                  ? `${row.entry.relativePath}（已删除）`
                  : row.entry.relativePath
                : row.kind === 'fs-dir'
                  ? row.entry.relativePath
                  : row.kind === 'solution'
                    ? (row.group.solution?.relativePath ?? '独立项目')
                    : undefined
          "
          @contextmenu.prevent="openRowContextMenu($event, row)"
        >
          <!-- 1. Solution Root -->
          <template v-if="row.kind === 'solution'">
            <button type="button" class="cs-sln-hit" @click="toggleSolution(row.group.key)">
              <ChevronDown v-if="row.expanded" :size="14" class="cs-sln-chev" />
              <ChevronRight v-else :size="14" class="cs-sln-chev" />
              <Layers :size="15" class="cs-ico-solution" />
              <span class="cs-sln-name is-bold">
                {{ row.group.solution ? row.group.solution.name : "独立项目" }}
              </span>
              <span class="cs-sln-meta">{{ row.group.projects.length }} 个项目</span>
            </button>
            <div class="cs-sln-row-actions">
              <button
                v-if="row.group.solution"
                type="button"
                class="cs-sln-mini-btn"
                title="编辑解决方案文件"
                @click.stop="emit('open-file', row.group.solution.relativePath)"
              >
                <FileCode2 :size="13" />
              </button>
              <button
                type="button"
                class="cs-sln-mini-btn"
                :disabled="isBusy"
                title="构建此解决方案"
                @click.stop="runBuild(row.group.solution?.relativePath ?? null)"
              >
                <Hammer :size="13" />
              </button>
              <button
                type="button"
                class="cs-sln-mini-btn"
                :disabled="isBusy"
                title="测试此解决方案"
                @click.stop="runTests(row.group.solution?.relativePath ?? null)"
              >
                <FlaskConical :size="13" />
              </button>
            </div>
          </template>

          <!-- 2. Solution Items Virtual Folder -->
          <template v-else-if="row.kind === 'solution-items'">
            <button
              type="button"
              class="cs-sln-hit"
              @click="toggleSolutionItems(row.key.replace('sln-items::', ''))"
            >
              <ChevronDown v-if="row.expanded" :size="14" class="cs-sln-chev" />
              <ChevronRight v-else :size="14" class="cs-sln-chev" />
              <FolderCog :size="15" class="cs-ico-sln-items" />
              <span class="cs-sln-name">Solution Items</span>
              <span class="cs-sln-meta">{{ row.count }}</span>
            </button>
          </template>

          <!-- 3. Solution Virtual Folder (.slnx / .sln Folder) -->
          <template v-else-if="row.kind === 'solution-folder'">
            <button type="button" class="cs-sln-hit" @click="toggleSolutionFolder(row.node.key)">
              <ChevronDown v-if="row.expanded" :size="14" class="cs-sln-chev" />
              <ChevronRight v-else :size="14" class="cs-sln-chev" />
              <FolderKanban :size="15" class="cs-ico-sln-folder" />
              <span class="cs-sln-name">{{ row.node.name }}</span>
              <span class="cs-sln-meta">{{ row.node.totalProjects }}</span>
            </button>
          </template>

          <!-- 4. Project Node (.csproj) with Rider Project-Type Icon -->
          <template v-else-if="row.kind === 'project'">
            <button type="button" class="cs-sln-hit" @click="toggleProject(row.project)">
              <ChevronDown v-if="row.expanded" :size="14" class="cs-sln-chev" />
              <ChevronRight v-else :size="14" class="cs-sln-chev" />
              <Globe v-if="row.projectKind === 'web'" :size="15" class="cs-ico-proj-web" />
              <FlaskConical
                v-else-if="row.projectKind === 'test'"
                :size="15"
                class="cs-ico-proj-test"
              />
              <Cpu v-else-if="row.projectKind === 'worker'" :size="15" class="cs-ico-proj-worker" />
              <Sparkles
                v-else-if="row.projectKind === 'razor'"
                :size="15"
                class="cs-ico-proj-razor"
              />
              <TerminalSquare
                v-else-if="row.projectKind === 'console'"
                :size="15"
                class="cs-ico-proj-console"
              />
              <Box v-else :size="15" class="cs-ico-proj-lib" />
              <span class="cs-sln-name is-medium">{{ row.project.name }}</span>
              <span v-if="row.project.targetFramework" class="cs-sln-tfm">
                {{ row.project.targetFramework }}
              </span>
              <span
                v-if="row.gitStatus"
                class="cs-sln-git-badge"
                :title="`Git 状态: ${row.gitStatus}`"
              >
                {{ row.gitStatus }}
              </span>
            </button>
            <div class="cs-sln-row-actions">
              <button
                type="button"
                class="cs-sln-mini-btn"
                title="编辑 .csproj"
                @click.stop="emit('open-file', row.project.relativePath)"
              >
                <FileCode2 :size="13" />
              </button>
              <button
                type="button"
                class="cs-sln-mini-btn"
                :disabled="isBusy"
                title="构建项目"
                @click.stop="runBuild(row.project.relativePath)"
              >
                <Hammer :size="13" />
              </button>
              <button
                v-if="row.project.isTestProject"
                type="button"
                class="cs-sln-mini-btn"
                :disabled="isBusy"
                title="运行项目测试"
                @click.stop="runTests(row.project.relativePath)"
              >
                <FlaskConical :size="13" />
              </button>
            </div>
          </template>

          <!-- 5. Dependencies Virtual Node -->
          <template v-else-if="row.kind === 'dependencies'">
            <button type="button" class="cs-sln-hit" @click="toggleDeps(row.project.relativePath)">
              <ChevronDown v-if="row.expanded" :size="14" class="cs-sln-chev" />
              <ChevronRight v-else :size="14" class="cs-sln-chev" />
              <Library :size="14" class="cs-ico-deps" />
              <span class="cs-sln-name">Dependencies</span>
              <span class="cs-sln-meta">{{ row.totalDeps }}</span>
            </button>
          </template>

          <!-- 6. Project References Section -->
          <template v-else-if="row.kind === 'dep-refs'">
            <button
              type="button"
              class="cs-sln-hit"
              @click="toggleSection(row.project.relativePath, 'refs')"
            >
              <ChevronDown v-if="row.expanded" :size="14" class="cs-sln-chev" />
              <ChevronRight v-else :size="14" class="cs-sln-chev" />
              <Link2 :size="14" class="cs-ico-ref" />
              <span class="cs-sln-name">Projects</span>
              <span class="cs-sln-meta">{{ row.project.projectReferences.length }}</span>
            </button>
            <div v-if="canWrite" class="cs-sln-row-actions">
              <button
                type="button"
                class="cs-sln-mini-btn"
                :disabled="isBusy"
                title="添加项目引用"
                @click.stop="openAddReferenceModal(row.project)"
              >
                <Plus :size="13" />
              </button>
            </div>
          </template>

          <!-- 7. Individual Project Reference -->
          <template v-else-if="row.kind === 'dep-ref-item'">
            <button
              type="button"
              class="cs-sln-hit"
              :title="row.targetPath"
              @click="emit('open-file', row.targetPath)"
            >
              <span class="cs-sln-leaf-spacer" />
              <Box :size="13" class="cs-ico-ref" />
              <span class="cs-sln-name">{{ row.displayName }}</span>
            </button>
            <div v-if="canWrite" class="cs-sln-row-actions">
              <button
                type="button"
                class="cs-sln-mini-btn is-danger"
                :disabled="isBusy"
                title="移除项目引用"
                @click.stop="removeReference(row.project, row.targetPath)"
              >
                <Trash2 :size="12" />
              </button>
            </div>
          </template>

          <!-- 8. NuGet Packages Section -->
          <template v-else-if="row.kind === 'dep-pkgs'">
            <button
              type="button"
              class="cs-sln-hit"
              @click="toggleSection(row.project.relativePath, 'pkgs')"
            >
              <ChevronDown v-if="row.expanded" :size="14" class="cs-sln-chev" />
              <ChevronRight v-else :size="14" class="cs-sln-chev" />
              <Package :size="14" class="cs-ico-pkg" />
              <span class="cs-sln-name">Packages</span>
              <span class="cs-sln-meta">{{ row.project.packages.length }}</span>
            </button>
            <div v-if="canWrite" class="cs-sln-row-actions">
              <button
                type="button"
                class="cs-sln-mini-btn"
                :disabled="isBusy"
                title="添加 NuGet 包"
                @click.stop="openAddPackageModal(row.project)"
              >
                <Plus :size="13" />
              </button>
            </div>
          </template>

          <!-- 9. Individual NuGet Package -->
          <template v-else-if="row.kind === 'dep-pkg-item'">
            <div class="cs-sln-hit is-static">
              <span class="cs-sln-leaf-spacer" />
              <Package :size="13" class="cs-ico-pkg" />
              <span class="cs-sln-name">{{ row.pkg.id }}</span>
              <span v-if="row.pkg.version" class="cs-sln-meta">{{ row.pkg.version }}</span>
            </div>
            <div v-if="canWrite" class="cs-sln-row-actions">
              <button
                type="button"
                class="cs-sln-mini-btn is-danger"
                :disabled="isBusy"
                title="移除 NuGet 包"
                @click.stop="removePackage(row.project, row.pkg)"
              >
                <Trash2 :size="12" />
              </button>
            </div>
          </template>

          <!-- 10. Loading Directory Placeholder -->
          <template v-else-if="row.kind === 'fs-loading'">
            <div class="cs-sln-hit is-static">
              <span class="cs-sln-leaf-spacer" />
              <RefreshCw :size="12" class="cs-sln-spin cs-sln-meta" />
              <span class="cs-sln-meta">正在加载目录…</span>
            </div>
          </template>

          <!-- 11. Physical Directory with Rider Special Folder Icons -->
          <template v-else-if="row.kind === 'fs-dir'">
            <button
              type="button"
              class="cs-sln-hit"
              @click="toggleDirectory(row.entry.relativePath)"
            >
              <ChevronDown v-if="row.expanded" :size="14" class="cs-sln-chev" />
              <ChevronRight v-else :size="14" class="cs-sln-chev" />
              <Wrench v-if="row.special === 'properties'" :size="15" class="cs-ico-dir-props" />
              <Route v-else-if="row.special === 'controllers'" :size="15" class="cs-ico-dir-ctrl" />
              <Database v-else-if="row.special === 'models'" :size="15" class="cs-ico-dir-model" />
              <Layers v-else-if="row.special === 'services'" :size="15" class="cs-ico-dir-svc" />
              <HardDrive
                v-else-if="row.special === 'infrastructure'"
                :size="15"
                class="cs-ico-dir-infra"
              />
              <Globe v-else-if="row.special === 'wwwroot'" :size="15" class="cs-ico-dir-web" />
              <LayoutGrid v-else-if="row.special === 'views'" :size="15" class="cs-ico-dir-view" />
              <Puzzle v-else-if="row.special === 'common'" :size="15" class="cs-ico-dir-common" />
              <Blocks v-else-if="row.special === 'modules'" :size="15" class="cs-ico-dir-mod" />
              <SlidersHorizontal
                v-else-if="row.special === 'config'"
                :size="15"
                class="cs-ico-dir-cfg"
              />
              <FlaskConical
                v-else-if="row.special === 'tests'"
                :size="15"
                class="cs-ico-dir-test"
              />
              <FileIcon
                v-else
                :path="row.entry.relativePath"
                folder
                :expanded="row.expanded"
                :size="15"
              >
                <FolderOpen v-if="row.expanded" :size="15" class="cs-ico-dir-default" />
                <Folder v-else :size="15" class="cs-ico-dir-default" />
              </FileIcon>
              <span class="cs-sln-name">{{ row.entry.name }}</span>
              <span
                v-if="row.gitStatus"
                class="cs-sln-git-badge"
                :title="`Git 状态: ${row.gitStatus}`"
              >
                {{ row.gitStatus }}
              </span>
            </button>
          </template>

          <!-- 12. Physical Code / Config File with Material FileIcon + Git Status -->
          <template v-else-if="row.kind === 'fs-file'">
            <button
              type="button"
              class="cs-sln-hit"
              :disabled="row.missing"
              @click="!row.missing && emit('open-file', row.entry.relativePath)"
            >
              <span class="cs-sln-leaf-spacer" />
              <FileIcon :path="row.entry.relativePath" :size="15">
                <FileCode2 :size="14" class="cs-ico-file-default" />
              </FileIcon>
              <span class="cs-sln-name">
                {{ row.entry.name }}
              </span>
              <span
                v-if="row.gitStatus"
                class="cs-sln-git-badge"
                :title="`Git 状态: ${row.gitStatus}`"
              >
                {{ row.gitStatus }}
              </span>
            </button>
          </template>
        </div>
      </div>
    </div>

    <!-- TAB 2: Build Diagnostics -->
    <div v-else-if="activeTab === 'build'" class="cs-sln-body">
      <div v-if="buildingTarget" class="cs-sln-empty">
        <RefreshCw :size="15" class="cs-sln-spin" />
        <span>正在构建 {{ buildingTarget === "__workspace__" ? "工作区" : buildingTarget }}…</span>
      </div>
      <div v-else-if="!buildResult" class="cs-sln-empty">
        <p>尚未执行构建，点击工具栏「构建解决方案」或右键单个项目即可开始。</p>
      </div>
      <div v-else class="cs-sln-result">
        <div class="cs-sln-summary" :class="buildResult.succeeded ? 'is-ok' : 'is-err'">
          <CheckCircle2 v-if="buildResult.succeeded" :size="15" />
          <XCircle v-else :size="15" />
          <span class="cs-sln-summary-text">
            {{ buildResult.succeeded ? "构建成功" : "构建失败" }} ·
            {{ buildResult.errorCount }} 错误 · {{ buildResult.warningCount }} 警告 ·
            {{ buildResult.durationMs }} ms
          </span>
          <button
            type="button"
            class="cs-sln-link-btn"
            @click="showRawBuildOutput = !showRawBuildOutput"
          >
            <Terminal :size="12" />
            <span>{{ showRawBuildOutput ? "隐藏日志" : "原始日志" }}</span>
          </button>
        </div>

        <pre v-if="showRawBuildOutput" class="cs-sln-output">{{ buildResult.output }}</pre>

        <div v-if="buildResult.diagnostics.length === 0" class="cs-sln-empty">
          没有 MSBuild 错误或警告诊断。
        </div>
        <div v-else class="cs-sln-diag-list">
          <button
            v-for="(diag, idx) in buildResult.diagnostics"
            :key="`${diag.relativePath}:${diag.line}:${idx}`"
            type="button"
            class="cs-sln-diag-item"
            @click="revealDiagnostic(diag)"
          >
            <AlertCircle v-if="diag.severity === 'error'" :size="14" class="cs-sln-err-ico" />
            <AlertTriangle v-else :size="14" class="cs-sln-warn-ico" />
            <div class="cs-sln-diag-content">
              <div class="cs-sln-diag-msg">
                <span v-if="diag.code" class="cs-sln-diag-code">{{ diag.code }}</span>
                <span>{{ diag.message }}</span>
              </div>
              <div class="cs-sln-diag-loc">
                {{ diag.relativePath }}:{{ diag.line }}:{{ diag.column }}
              </div>
            </div>
          </button>
        </div>
      </div>
    </div>

    <!-- TAB 3: Test Results -->
    <div v-else class="cs-sln-body">
      <div v-if="testingTarget" class="cs-sln-empty">
        <RefreshCw :size="15" class="cs-sln-spin" />
        <span
          >正在运行测试 {{ testingTarget === "__workspace__" ? "工作区" : testingTarget }}…</span
        >
      </div>
      <div v-else-if="!testResult" class="cs-sln-empty">
        <p>尚未运行测试，点击工具栏「运行测试」或右键测试项目即可开始。</p>
      </div>
      <div v-else class="cs-sln-result">
        <div class="cs-sln-summary" :class="testResult.succeeded ? 'is-ok' : 'is-err'">
          <CheckCircle2 v-if="testResult.succeeded" :size="15" />
          <XCircle v-else :size="15" />
          <span class="cs-sln-summary-text">
            通过 {{ testResult.passed }} · 失败 {{ testResult.failed }} · 跳过
            {{ testResult.skipped }} · {{ testResult.durationMs }} ms
          </span>
          <button
            type="button"
            class="cs-sln-link-btn"
            @click="showRawTestOutput = !showRawTestOutput"
          >
            <Terminal :size="12" />
            <span>{{ showRawTestOutput ? "隐藏日志" : "原始日志" }}</span>
          </button>
        </div>

        <pre v-if="showRawTestOutput" class="cs-sln-output">{{ testResult.output }}</pre>

        <div v-if="testResult.cases.length === 0" class="cs-sln-empty">
          未收集到测试用例明细，可查看原始日志。
        </div>
        <div v-else class="cs-sln-case-list">
          <div v-for="tc in testResult.cases" :key="tc.name" class="cs-sln-case-wrap">
            <button type="button" class="cs-sln-case-row" @click="toggleTestCaseDetail(tc.name)">
              <CheckCircle2 v-if="tc.outcome === 'passed'" :size="14" class="cs-sln-ok-ico" />
              <XCircle v-else-if="tc.outcome === 'failed'" :size="14" class="cs-sln-err-ico" />
              <AlertTriangle v-else :size="14" class="cs-sln-warn-ico" />
              <span class="cs-sln-case-name" :title="tc.name">{{ tc.name }}</span>
              <span class="cs-sln-meta">{{ tc.durationMs }} ms</span>
            </button>
            <div
              v-if="expandedTestCase === tc.name && (tc.errorMessage || tc.stackTrace)"
              class="cs-sln-case-detail"
            >
              <div v-if="tc.errorMessage" class="cs-sln-case-err">{{ tc.errorMessage }}</div>
              <pre v-if="tc.stackTrace" class="cs-sln-output">{{ tc.stackTrace }}</pre>
            </div>
          </div>
        </div>
      </div>
    </div>

    <!-- Add NuGet Package Modal -->
    <FormModal
      v-model:open="pkgModalOpen"
      title="添加 NuGet 包"
      :busy="mutating"
      submit-text="添加"
      @submit="submitAddPackage"
      @reset="resetPackageModal"
    >
      <div class="cs-sln-modal-form">
        <p class="cs-sln-modal-desc">目标项目：{{ pkgTargetProject?.name }}</p>
        <label class="cs-sln-field">
          <span>包 ID</span>
          <TextInput v-model="pkgIdDraft" placeholder="例如 Newtonsoft.Json" />
        </label>
        <label class="cs-sln-field">
          <span>版本（可选，留空默认最新稳定版）</span>
          <TextInput v-model="pkgVersionDraft" placeholder="例如 13.0.3" />
        </label>
        <p v-if="pkgError" class="cs-sln-field-err">{{ pkgError }}</p>
      </div>
    </FormModal>

    <!-- Add Project Reference Modal -->
    <FormModal
      v-model:open="refModalOpen"
      title="添加项目引用"
      :busy="mutating"
      submit-text="添加"
      @submit="submitAddReference"
      @reset="resetReferenceModal"
    >
      <div class="cs-sln-modal-form">
        <p class="cs-sln-modal-desc">源项目：{{ refTargetProject?.name }}</p>
        <label class="cs-sln-field">
          <span>目标项目</span>
          <select v-model="refSelectedTarget" class="cs-sln-select">
            <option value="" disabled>请选择要引用的项目</option>
            <option
              v-for="cand in availableReferenceTargets"
              :key="cand.relativePath"
              :value="cand.relativePath"
            >
              {{ cand.name }} ({{ cand.relativePath }})
            </option>
          </select>
        </label>
        <p v-if="availableReferenceTargets.length === 0" class="cs-sln-modal-desc">
          当前解决方案中没有可新增引用的其他项目。
        </p>
        <p v-if="refError" class="cs-sln-field-err">{{ refError }}</p>
      </div>
    </FormModal>
  </div>
</template>

<style scoped>
.cs-sln-panel {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
  color: var(--text);
  background: var(--surface);
  font-size: 12.5px;
}

.cs-sln-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  padding: 6px 8px;
  background: var(--surface-muted);
  border-bottom: 1px solid var(--border);
}

.cs-sln-toolbar-left {
  display: flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
}

.cs-sln-sdk-pill {
  display: inline-flex;
  align-items: center;
  padding: 1px 6px;
  border-radius: 999px;
  font-size: 11px;
  font-weight: 500;
  background: var(--accent-soft);
  color: var(--accent-text);
}

.cs-sln-sdk-pill.is-warn {
  background: var(--warning-soft, rgba(245, 158, 11, 0.18));
  color: var(--warning);
}

.cs-sln-toolbar-actions {
  display: flex;
  align-items: center;
  gap: 2px;
}

.cs-sln-icon-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 24px;
  height: 24px;
  border: none;
  border-radius: 5px;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
}

.cs-sln-icon-btn:hover:not(:disabled) {
  color: var(--text-strong);
  background: var(--control-hover);
}

.cs-sln-icon-btn.is-active {
  background: var(--accent-soft);
  color: var(--accent-text);
}

.cs-sln-icon-btn:disabled {
  opacity: 0.35;
  cursor: not-allowed;
}

.cs-sln-tabs {
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  background: var(--surface-muted);
  border-bottom: 1px solid var(--border);
}

.cs-sln-tab {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 5px;
  padding: 6px 4px;
  border: none;
  border-bottom: 2px solid transparent;
  background: transparent;
  color: var(--text-muted);
  font-size: 12px;
  cursor: pointer;
}

.cs-sln-tab:hover {
  color: var(--text);
  background: var(--control-hover);
}

.cs-sln-tab[aria-selected="true"] {
  border-bottom-color: var(--accent);
  color: var(--text-strong);
  font-weight: 600;
}

.cs-sln-badge {
  display: inline-flex;
  align-items: center;
  padding: 0 5px;
  border-radius: 999px;
  font-size: 10.5px;
  background: var(--surface-subtle);
  color: var(--text-muted);
}

.cs-sln-badge.is-err {
  background: var(--danger-soft);
  color: var(--danger);
}

.cs-sln-badge.is-warn {
  background: var(--warning-soft, rgba(245, 158, 11, 0.18));
  color: var(--warning);
}

.cs-sln-badge.is-ok {
  background: var(--success-soft, rgba(16, 185, 129, 0.18));
  color: var(--success);
}

.cs-sln-filter-bar {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 5px 8px;
  border-bottom: 1px solid var(--border);
}

.cs-sln-filter-icon {
  flex: none;
  color: var(--text-muted);
}

.cs-sln-filter-input {
  flex: 1;
  min-width: 0;
  border: none;
  outline: none;
  background: transparent;
  color: var(--text);
  font-size: 12px;
}

.cs-sln-filter-input::placeholder {
  color: var(--text-subtle);
}

.cs-sln-filter-clear {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  border: none;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
  padding: 2px;
}

.cs-sln-filter-clear:hover {
  color: var(--text-strong);
}

.cs-sln-banner {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 6px 8px;
  font-size: 12px;
  border-bottom: 1px solid var(--border);
}

.cs-sln-banner.is-err {
  background: var(--danger-soft);
  color: var(--danger);
}

.cs-sln-banner.is-info {
  background: var(--accent-soft);
  color: var(--text);
}

.cs-sln-body {
  flex: 1;
  min-height: 0;
  overflow: auto;
  padding: 4px 0;
  scrollbar-width: thin;
}

.cs-sln-empty {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 8px;
  padding: 20px 12px;
  text-align: center;
  color: var(--text-muted);
  font-size: 12px;
}

.cs-sln-tree {
  display: flex;
  flex-direction: column;
}

.cs-sln-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 4px;
  min-height: 26px;
  padding-right: 6px;
  border-radius: 4px;
  margin: 0 4px;
  color: var(--text);
  user-select: none;
}

.cs-sln-row:hover {
  background: var(--control-hover);
}

.cs-sln-row.is-active {
  color: var(--accent-text);
  background: var(--accent-soft);
}

.cs-sln-row.is-dimmed {
  color: var(--text-subtle);
  opacity: 0.72;
  font-style: italic;
}

.cs-sln-hit {
  flex: 1;
  min-width: 0;
  display: flex;
  align-items: center;
  gap: 5px;
  padding: 2px 0;
  border: none;
  background: transparent;
  color: inherit;
  text-align: left;
  cursor: pointer;
  font-size: 12.5px;
}

.cs-sln-hit.is-static {
  cursor: default;
}

.cs-sln-chev {
  flex: none;
  color: var(--text-muted);
}

.cs-sln-leaf-spacer {
  display: inline-block;
  width: 14px;
  flex: none;
}

.cs-sln-name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.cs-sln-name.is-bold {
  font-weight: 600;
  color: var(--text-strong);
}

.cs-sln-name.is-medium {
  font-weight: 500;
}

.cs-sln-meta {
  flex: none;
  font-size: 11px;
  color: var(--text-muted);
  margin-left: 2px;
}

.cs-sln-tfm {
  flex: none;
  padding: 0 4px;
  border-radius: 4px;
  font-size: 10.5px;
  background: var(--surface-subtle);
  color: var(--text-muted);
}

.cs-sln-git-badge {
  flex: none;
  margin-left: auto;
  font-size: 10.5px;
  font-weight: 600;
}

.cs-sln-row[data-tone="warning"] .cs-sln-name,
.cs-sln-row[data-tone="warning"] .cs-sln-git-badge {
  color: var(--warning);
}

.cs-sln-row[data-tone="success"] .cs-sln-name,
.cs-sln-row[data-tone="success"] .cs-sln-git-badge {
  color: var(--success);
}

.cs-sln-row[data-tone="danger"] .cs-sln-name,
.cs-sln-row[data-tone="danger"] .cs-sln-git-badge {
  color: var(--danger);
}

.cs-sln-row[data-tone="info"] .cs-sln-name,
.cs-sln-row[data-tone="info"] .cs-sln-git-badge {
  color: var(--info);
}

.cs-sln-row.is-missing .cs-sln-hit {
  cursor: default;
}

.cs-sln-row.is-missing .cs-sln-name {
  text-decoration: line-through;
  opacity: 0.85;
}

.cs-sln-row-actions {
  display: flex;
  align-items: center;
  gap: 2px;
  opacity: 0;
  transition: opacity 0.12s ease;
}

.cs-sln-row:hover .cs-sln-row-actions,
.cs-sln-row:focus-within .cs-sln-row-actions {
  opacity: 1;
}

.cs-sln-mini-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 20px;
  height: 20px;
  border: none;
  border-radius: 4px;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
}

.cs-sln-mini-btn:hover:not(:disabled) {
  color: var(--text-strong);
  background: var(--control-active);
}

.cs-sln-mini-btn.is-danger:hover:not(:disabled) {
  color: var(--danger);
  background: var(--danger-soft);
}

/* Rider-inspired Semantic Icon Palette */
.cs-ico-solution {
  flex: none;
  color: #7c3aed;
}

.cs-ico-sln-folder {
  flex: none;
  color: #6366f1;
}

.cs-ico-sln-items {
  flex: none;
  color: #64748b;
}

.cs-ico-proj-web {
  flex: none;
  color: #0284c7;
}

.cs-ico-proj-test {
  flex: none;
  color: #059669;
}

.cs-ico-proj-worker {
  flex: none;
  color: #d97706;
}

.cs-ico-proj-razor {
  flex: none;
  color: #9333ea;
}

.cs-ico-proj-console {
  flex: none;
  color: #2563eb;
}

.cs-ico-proj-lib {
  flex: none;
  color: #7c3aed;
}

.cs-ico-deps {
  flex: none;
  color: #0d9488;
}

.cs-ico-ref {
  flex: none;
  color: #3b82f6;
}

.cs-ico-pkg {
  flex: none;
  color: #ea580c;
}

/* Special Folder Icons */
.cs-ico-dir-props {
  flex: none;
  color: #d97706;
}

.cs-ico-dir-ctrl {
  flex: none;
  color: #0284c7;
}

.cs-ico-dir-model {
  flex: none;
  color: #4f46e5;
}

.cs-ico-dir-svc {
  flex: none;
  color: #7c3aed;
}

.cs-ico-dir-infra {
  flex: none;
  color: #0d9488;
}

.cs-ico-dir-web {
  flex: none;
  color: #059669;
}

.cs-ico-dir-view {
  flex: none;
  color: #db2777;
}

.cs-ico-dir-common {
  flex: none;
  color: #6366f1;
}

.cs-ico-dir-mod {
  flex: none;
  color: #ea580c;
}

.cs-ico-dir-cfg {
  flex: none;
  color: #b45309;
}

.cs-ico-dir-test {
  flex: none;
  color: #10b981;
}

.cs-ico-dir-default,
.cs-ico-file-default {
  flex: none;
  opacity: 0.72;
}

/* Build & Test Results */
.cs-sln-result {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 8px;
}

.cs-sln-summary {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 6px 8px;
  border-radius: 6px;
  font-size: 12px;
}

.cs-sln-summary.is-ok {
  background: var(--success-soft, rgba(16, 185, 129, 0.15));
  color: var(--success);
}

.cs-sln-summary.is-err {
  background: var(--danger-soft);
  color: var(--danger);
}

.cs-sln-summary-text {
  flex: 1;
  min-width: 0;
}

.cs-sln-link-btn {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  border: none;
  background: transparent;
  color: inherit;
  font-size: 11px;
  cursor: pointer;
  text-decoration: underline;
}

.cs-sln-output {
  margin: 0;
  padding: 8px;
  border-radius: 6px;
  background: var(--surface-muted);
  color: var(--text);
  font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
  font-size: 11px;
  line-height: 1.45;
  white-space: pre-wrap;
  word-break: break-all;
  max-height: 220px;
  overflow: auto;
}

.cs-sln-diag-list,
.cs-sln-case-list {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.cs-sln-diag-item {
  display: flex;
  align-items: flex-start;
  gap: 6px;
  padding: 6px 8px;
  border: 1px solid var(--border);
  border-radius: 6px;
  background: transparent;
  color: var(--text);
  text-align: left;
  cursor: pointer;
}

.cs-sln-diag-item:hover {
  background: var(--control-hover);
}

.cs-sln-diag-content {
  flex: 1;
  min-width: 0;
}

.cs-sln-diag-msg {
  font-size: 12px;
  line-height: 1.4;
  word-break: break-word;
}

.cs-sln-diag-code {
  display: inline-block;
  margin-right: 5px;
  font-family: ui-monospace, monospace;
  font-weight: 600;
  font-size: 11px;
  opacity: 0.85;
}

.cs-sln-diag-loc {
  margin-top: 2px;
  font-size: 11px;
  color: var(--text-muted);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.cs-sln-case-wrap {
  border: 1px solid var(--border);
  border-radius: 6px;
  overflow: hidden;
}

.cs-sln-case-row {
  width: 100%;
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 6px 8px;
  border: none;
  background: transparent;
  color: var(--text);
  text-align: left;
  cursor: pointer;
  font-size: 12px;
}

.cs-sln-case-row:hover {
  background: var(--control-hover);
}

.cs-sln-case-name {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.cs-sln-case-detail {
  padding: 6px 8px 8px;
  border-top: 1px solid var(--border);
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.cs-sln-case-err {
  color: var(--danger);
  font-size: 11.5px;
  white-space: pre-wrap;
}

.cs-sln-err-ico {
  flex: none;
  color: var(--danger);
}

.cs-sln-warn-ico {
  flex: none;
  color: var(--warning);
}

.cs-sln-ok-ico {
  flex: none;
  color: var(--success);
}

.cs-sln-modal-form {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.cs-sln-modal-desc {
  margin: 0;
  font-size: 12px;
  color: var(--text-muted);
}

.cs-sln-field {
  display: flex;
  flex-direction: column;
  gap: 4px;
  font-size: 12px;
  color: var(--text);
}

.cs-sln-select {
  height: 32px;
  padding: 0 8px;
  border-radius: 6px;
  border: 1px solid var(--border);
  background: var(--surface);
  color: var(--text);
  font-size: 12.5px;
}

.cs-sln-field-err {
  margin: 0;
  color: var(--danger);
  font-size: 12px;
}

.cs-sln-spin {
  animation: cs-sln-rotate 1s linear infinite;
}

@keyframes cs-sln-rotate {
  from {
    transform: rotate(0deg);
  }
  to {
    transform: rotate(360deg);
  }
}
</style>
