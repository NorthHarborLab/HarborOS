import { normalizeHostPath, shouldAutoSetUpstream } from "@mistyberry/dev-editor/helpers/gitReview";
import { parseAppIntent } from "@mistyberry/desktop-sdk";
import type {
  DesktopDevGitFetchInput,
  DesktopDevGitPullInput,
  DesktopDevGitPushInput,
  DesktopDevGitStatus,
  DesktopDevProject,
  DesktopDevWorkspace,
  DesktopOpenParams,
  ParsedUnifiedDiff,
} from "../definitions/types";

/**
 * 判断 childOrSame 是否等于 parentPath 或位于 parentPath 子目录内（按路径边界严格匹配，防止 /srv/repo 误匹配 /srv/repo-2）。
 */
export function isSameOrChildPath(parentPath: string, childOrSame: string): boolean {
  const parent = normalizeHostPath(parentPath);
  const child = normalizeHostPath(childOrSame);
  if (!parent || !child) return false;
  if (parent === child) return true;
  if (parent === "/") return child.startsWith("/");
  return child.startsWith(`${parent}/`);
}

export interface MatchedProjectWorkspace {
  project: DesktopDevProject;
  workspace: DesktopDevWorkspace | null;
  relation: "exact" | "target-inside-candidate" | "candidate-inside-target";
}

/**
 * 根据跨应用 `open-project-path` Intent 传入的 `rootPath`，在已登记项目与并行 Worktree 集合中查找匹配项。
 * 优先级：精确匹配 > 目标路径位于工作区/项目子目录内（取最长最具体路径） > 工作区/项目位于目标路径子目录内（互为父子匹配）。
 */
export function matchProjectOrWorkspaceByPath(
  rawTargetPath: string,
  projects: readonly DesktopDevProject[],
  workspacesByProject: Readonly<Record<string, readonly DesktopDevWorkspace[]>>,
): MatchedProjectWorkspace | null {
  const target = normalizeHostPath(rawTargetPath);
  if (!target || target === "/") return null;

  interface MatchCandidate {
    result: MatchedProjectWorkspace;
    tier: number;
    specificity: number;
  }

  const evaluateCandidate = (
    project: DesktopDevProject,
    workspace: DesktopDevWorkspace | null,
    candidateRawPath: string,
  ): MatchCandidate | null => {
    const candidate = normalizeHostPath(candidateRawPath);
    if (!candidate || candidate === "/") return null;

    let tier = 0;
    let relation: MatchedProjectWorkspace["relation"] | null = null;

    if (candidate === target) {
      // 同路径精确命中时，若有明确 workspace 对象优先级略高于仅 project
      tier = workspace ? 4 : 3;
      relation = "exact";
    } else if (isSameOrChildPath(candidate, target)) {
      tier = 2;
      relation = "target-inside-candidate";
    } else if (isSameOrChildPath(target, candidate)) {
      tier = 1;
      relation = "candidate-inside-target";
    }

    if (!relation) return null;
    return {
      result: { project, workspace, relation },
      tier,
      specificity: candidate.length,
    };
  };

  let bestMatch: MatchCandidate | null = null;

  const pickBetter = (next: MatchCandidate | null): void => {
    if (!next) return;
    if (
      !bestMatch ||
      next.tier > bestMatch.tier ||
      (next.tier === bestMatch.tier && next.specificity > bestMatch.specificity)
    ) {
      bestMatch = next;
    }
  };

  for (const project of projects) {
    pickBetter(evaluateCandidate(project, null, project.rootPath));
    const projectWorkspaces = workspacesByProject[project.id] ?? [];
    for (const ws of projectWorkspaces) {
      pickBetter(evaluateCandidate(project, ws, ws.worktreePath));
    }
  }

  return bestMatch ? (bestMatch as MatchCandidate).result : null;
}

/**
 * 从未登记的宿主机目录路径推导新建研发项目的预填名称与规范化路径。
 */
export function deriveProjectPrefillFromPath(rawPath: string): {
  rootPath: string;
  name: string;
} | null {
  const normalized = normalizeHostPath(rawPath);
  if (!normalized.startsWith("/") || normalized === "/") {
    return null;
  }
  const segments = normalized.split("/").filter(Boolean);
  const baseName = segments[segments.length - 1] ?? "新研发项目";
  return {
    rootPath: normalized,
    name: baseName.slice(0, 120),
  };
}

/**
 * 从桌面宿主启动参数或 `onWindowOpened` 参数解析 `open-project-path` Intent 的目标路径。
 */
export function extractOpenProjectPathIntent(params?: DesktopOpenParams | null): string | null {
  const intent = parseAppIntent(params);
  if (!intent || intent.intent !== "open-project-path") {
    return null;
  }
  const normalized = normalizeHostPath(intent.rootPath);
  return normalized && normalized.startsWith("/") && normalized !== "/" ? normalized : null;
}

/**
 * 从当前分支 upstream（如 "origin/main"）提取远程名；未绑定 upstream 时回退首选远程名或 "origin"。
 */
export function deriveRemoteFromUpstream(
  upstream: string | null | undefined,
  fallbackRemote?: string | null,
): string {
  const trimmedUpstream = upstream?.trim() ?? "";
  if (trimmedUpstream.includes("/")) {
    const remotePart = trimmedUpstream.split("/")[0]?.trim();
    if (remotePart) return remotePart;
  }
  const trimmedFallback = fallbackRemote?.trim();
  return trimmedFallback || "origin";
}

export function deriveGitFetchInput(
  status: DesktopDevGitStatus | null | undefined,
  preferredRemote?: string | null,
  prune = true,
): DesktopDevGitFetchInput {
  return {
    remoteName: deriveRemoteFromUpstream(status?.upstream, preferredRemote),
    prune,
  };
}

export function deriveGitPullInput(
  status: DesktopDevGitStatus | null | undefined,
  rebase: boolean,
  preferredRemote?: string | null,
): DesktopDevGitPullInput {
  return {
    remoteName: deriveRemoteFromUpstream(status?.upstream, preferredRemote),
    rebase,
  };
}

export function deriveGitPushInput(
  status: DesktopDevGitStatus | null | undefined,
  setUpstreamSelected: boolean,
  preferredRemote?: string | null,
): DesktopDevGitPushInput {
  const autoUpstream = shouldAutoSetUpstream(status);
  return {
    remoteName: deriveRemoteFromUpstream(status?.upstream, preferredRemote),
    setUpstream: autoUpstream ? true : setUpstreamSelected,
  };
}

/**
 * 按单个文件路径过滤已解析的多文件 Unified Diff（用于历史提交详情弹窗按文件查看差异）。
 */
export function filterParsedDiffByFile(
  parsed: ParsedUnifiedDiff,
  filePath: string | null | undefined,
): ParsedUnifiedDiff {
  if (!filePath || parsed.isEmpty) return parsed;
  const matchedFiles = parsed.files.filter((f) => f.newPath === filePath || f.oldPath === filePath);
  if (matchedFiles.length === 0) return parsed;
  const lines = matchedFiles.flatMap((f) => f.lines);
  const additions = matchedFiles.reduce((acc, f) => acc + f.additions, 0);
  const deletions = matchedFiles.reduce((acc, f) => acc + f.deletions, 0);
  return {
    files: matchedFiles,
    lines,
    additions,
    deletions,
    isEmpty: lines.length === 0,
  };
}

export { normalizeHostPath, shouldAutoSetUpstream } from "@mistyberry/dev-editor/helpers/gitReview";
