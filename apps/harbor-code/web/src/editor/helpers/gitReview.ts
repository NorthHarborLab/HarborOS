import type { DesktopDevGitCheckoutInput } from "@mistyberry/desktop-sdk";
import type {
  DesktopDevGitStatus,
  DesktopDevGitAuthMode,
  DesktopSaveDevGitRemoteInput,
  DesktopDevGitFileStatus,
  DesktopDevGitBranchItem,
  DesktopDevGitCommitItem,
  DesktopDevGitConnectionTestResult,
  DesktopDevGitRemoteItem,
  DesktopDevGitStashItem,
  DesktopDevGitSyncOperation,
  DesktopDevProject,
  DesktopDevWorkspace,
} from "@mistyberry/desktop-sdk";
export type {
  DesktopDevGitStatus,
  DesktopDevGitAuthMode,
  DesktopSaveDevGitRemoteInput,
  DesktopDevGitFileStatus,
  DesktopDevGitBranchItem,
  DesktopDevGitCommitItem,
  DesktopDevGitConnectionTestResult,
  DesktopDevGitRemoteItem,
  DesktopDevGitStashItem,
  DesktopDevGitSyncOperation,
  DesktopDevProject,
  DesktopDevWorkspace,
};
export type { CommitGraphLayout } from "./commitGraph";
export type SemanticTone = "success" | "warning" | "danger" | "info" | "neutral";
export type GitCollabTab = "changes" | "history" | "branches";
export interface RemoteFormDraft {
  name: string;
  url: string;
}

export interface RemoteFormErrors {
  name?: string;
  url?: string;
}

export type GitFileSection = "staged" | "unstaged" | "untracked";

export interface CategorizedGitFile {
  key: string;
  section: GitFileSection;
  path: string;
  originalPath: string | null;
  badge: string;
  tone: SemanticTone;
  stagedQuery: boolean;
  raw: DesktopDevGitFileStatus;
}

export interface SelectedDiffTarget {
  path: string;
  staged: boolean;
  section: GitFileSection;
}

function mapStatusCodeMeta(
  code: string,
  fallback: string,
  conflicted: boolean,
): { badge: string; tone: SemanticTone } {
  if (conflicted) return { badge: "U", tone: "danger" };
  const normalized = code.trim().toUpperCase() || fallback;
  switch (normalized) {
    case "A":
      return { badge: "A", tone: "success" };
    case "D":
      return { badge: "D", tone: "danger" };
    case "R":
    case "C":
      return { badge: normalized, tone: "info" };
    case "?":
      return { badge: "?", tone: "info" };
    case "M":
    default:
      return { badge: normalized[0] ?? "M", tone: "warning" };
  }
}

/**
 * 将工作区 Git 文件状态快照拆分为「已暂存 Staged」「未暂存修改」「未跟踪新文件」三组视图。
 * 同一文件同时具备暂存与未暂存变更（如 MM）时会分别出现在两组中并绑定对应的 staged diff 查询标记。
 */
export function categorizeGitFiles(status: DesktopDevGitStatus | null | undefined): {
  stagedFiles: CategorizedGitFile[];
  unstagedFiles: CategorizedGitFile[];
  untrackedFiles: CategorizedGitFile[];
  totalCount: number;
} {
  if (!status || !Array.isArray(status.files) || status.files.length === 0) {
    return {
      stagedFiles: [],
      unstagedFiles: [],
      untrackedFiles: [],
      totalCount: 0,
    };
  }

  const stagedFiles: CategorizedGitFile[] = [];
  const unstagedFiles: CategorizedGitFile[] = [];
  const untrackedFiles: CategorizedGitFile[] = [];

  for (const file of status.files) {
    classifySingleGitFile(file, stagedFiles, unstagedFiles, untrackedFiles);
  }

  return {
    stagedFiles,
    unstagedFiles,
    untrackedFiles,
    totalCount: status.files.length,
  };
}

function classifySingleGitFile(
  file: DesktopDevGitFileStatus,
  stagedFiles: CategorizedGitFile[],
  unstagedFiles: CategorizedGitFile[],
  untrackedFiles: CategorizedGitFile[],
): void {
  if (file.untracked) {
    untrackedFiles.push({
      key: `untracked:${file.path}`,
      section: "untracked",
      path: file.path,
      originalPath: file.originalPath,
      badge: "U",
      tone: "info",
      stagedQuery: false,
      raw: file,
    });
    return;
  }

  if (file.staged) {
    const meta = mapStatusCodeMeta(file.indexStatus, "M", file.conflicted);
    stagedFiles.push({
      key: `staged:${file.path}`,
      section: "staged",
      path: file.path,
      originalPath: file.originalPath,
      badge: meta.badge,
      tone: meta.tone,
      stagedQuery: true,
      raw: file,
    });
  }

  if (file.unstaged || (file.conflicted && !file.staged)) {
    const meta = mapStatusCodeMeta(file.worktreeStatus, "M", file.conflicted);
    unstagedFiles.push({
      key: `unstaged:${file.path}`,
      section: "unstaged",
      path: file.path,
      originalPath: file.originalPath,
      badge: meta.badge,
      tone: meta.tone,
      stagedQuery: false,
      raw: file,
    });
  }
}
const SAFE_REMOTE_NAME_PATTERN = /^[A-Za-z0-9._-]{1,128}$/;
export function validateRemoteDraft(draft: RemoteFormDraft): {
  valid: boolean;
  errors: RemoteFormErrors;
} {
  const errors: RemoteFormErrors = {};
  const name = draft.name.trim();
  if (!name) {
    errors.name = "请输入远程名称（例如 origin）";
  } else if (name.startsWith("-") || name.includes("..") || !SAFE_REMOTE_NAME_PATTERN.test(name)) {
    errors.name = "远程名称仅支持字母、数字、.、_ 与 -，且不能以 - 开头";
  }

  const url = draft.url.trim();
  if (!url) {
    errors.url = "请输入远程仓库 URL";
  } else if (url.length > 1024 || url.startsWith("-") || /[\s\0\r\n]/.test(url)) {
    errors.url = "远程仓库 URL 格式不合法或包含空白控制字符";
  } else if (!/^(?:https?:\/\/|ssh:\/\/|git:\/\/|[A-Za-z0-9._-]+@[A-Za-z0-9._-]+:|\/)/i.test(url)) {
    errors.url = "请输入有效的 SSH (git@host:org/repo.git) 或 HTTPS 仓库地址";
  }

  return {
    valid: Object.keys(errors).length === 0,
    errors,
  };
}

export function buildSaveRemotePayload(draft: RemoteFormDraft): DesktopSaveDevGitRemoteInput {
  return {
    name: draft.name.trim(),
    url: draft.url.trim(),
  };
}

export function validateCommitInput(options: {
  message: string;
  stagedCount: number;
  totalChangedCount: number;
  autoStageAll: boolean;
}): string | null {
  const trimmed = options.message.trim();
  if (!trimmed) {
    return "请输入 Git 提交说明";
  }
  if (trimmed.length > 4000 || trimmed.includes("\0")) {
    return "提交说明长度不能超过 4000 个字符";
  }
  if (options.stagedCount === 0 && !(options.autoStageAll && options.totalChangedCount > 0)) {
    return "当前没有已暂存文件，请先暂存变更或勾选自动暂存";
  }
  return null;
}

export function shortSha(sha: string | null | undefined): string {
  if (!sha) return "—";
  return sha.slice(0, 7);
}

export function formatShortTime(iso: string | null | undefined): string {
  if (!iso) return "—";
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return "—";
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${pad(date.getMonth() + 1)}-${pad(date.getDate())} ${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

export function formatRelativeOrShortTime(
  iso: string | null | undefined,
  nowMs = Date.now(),
): string {
  if (!iso) return "—";
  const date = new Date(iso);
  const timeMs = date.getTime();
  if (Number.isNaN(timeMs)) return "—";
  const diffSec = Math.floor((nowMs - timeMs) / 1000);
  if (diffSec >= 0 && diffSec < 60) return "刚刚";
  if (diffSec >= 60 && diffSec < 3600) return `${Math.floor(diffSec / 60)} 分钟前`;
  if (diffSec >= 3600 && diffSec < 86400) return `${Math.floor(diffSec / 3600)} 小时前`;
  if (diffSec >= 86400 && diffSec < 86400 * 7) return `${Math.floor(diffSec / 86400)} 天前`;
  return formatShortTime(iso);
}
/**
 * 规范化宿主机 POSIX 路径：去除首尾空白、合并连续斜杠并移除末尾多余斜杠（保留根 "/"）。
 */
export function normalizeHostPath(rawPath: string | null | undefined): string {
  if (!rawPath) return "";
  const trimmed = rawPath.trim();
  if (!trimmed) return "";
  const collapsed = trimmed.replace(/\/+/g, "/");
  if (collapsed === "/") return "/";
  return collapsed.endsWith("/") ? collapsed.slice(0, -1) : collapsed;
}
/**
 * 判断当前工作区分支是否尚未绑定上游远程分支（无 upstream 时 Push 应默认勾选 setUpstream: true）。
 */
export function shouldAutoSetUpstream(status: DesktopDevGitStatus | null | undefined): boolean {
  return !status?.upstream || status.upstream.trim().length === 0;
}
export const GIT_AUTH_MODE_OPTIONS: ReadonlyArray<{
  value: DesktopDevGitAuthMode;
  label: string;
  shortLabel: string;
  hint: string;
}> = [
  {
    value: "default",
    label: "默认系统环境 (default)",
    shortLabel: "默认环境",
    hint: "复用宿主机当前用户的默认 SSH 配置与 Git 凭据助手",
  },
  {
    value: "local-ssh-key",
    label: "本机 ~/.ssh 指定密钥",
    shortLabel: "本机 SSH 密钥",
    hint: "从宿主机 ~/.ssh 选择指定私钥文件用于 Git 远程认证",
  },
  {
    value: "secret-ssh-key",
    label: "密钥库 SSH 私钥零落盘注入",
    shortLabel: "密钥库 SSH",
    hint: "执行远程同步时从密钥库内存注入 SSH 私钥，磁盘零落盘",
  },
  {
    value: "secret-https-token",
    label: "密钥库 HTTPS Token 零落盘注入",
    shortLabel: "密钥库 HTTPS",
    hint: "执行远程同步时从密钥库动态注入 HTTPS 访问令牌，零明文落盘",
  },
];
export function formatGitAuthModeLabel(mode: DesktopDevGitAuthMode | null | undefined): string {
  const found = GIT_AUTH_MODE_OPTIONS.find((item) => item.value === (mode ?? "default"));
  return found?.shortLabel ?? "默认环境";
}
export interface BranchCreateDraft {
  branch: string;
  startPoint: string;
}

export interface BranchCreateErrors {
  branch?: string;
  startPoint?: string;
}

const SAFE_GIT_REF_PATTERN = /^[A-Za-z0-9._/-]{1,128}$/;
export function validateGitBranchLike(raw: string, label: string): string | undefined {
  if (
    raw.startsWith("-") ||
    raw.startsWith("/") ||
    raw.endsWith("/") ||
    raw.toLowerCase().endsWith(".lock") ||
    raw.includes("..") ||
    raw.includes("//") ||
    raw.includes("@{") ||
    raw === "@" ||
    /[\s~^:?*[\\]/.test(raw) ||
    !SAFE_GIT_REF_PATTERN.test(raw)
  ) {
    return `${label}格式不合法（支持字母、数字、.、_、- 与 /，且不能包含 .. 或以 - 开头）`;
  }
  return undefined;
}

export function validateBranchCreateDraft(draft: BranchCreateDraft): {
  valid: boolean;
  errors: BranchCreateErrors;
} {
  const errors: BranchCreateErrors = {};
  const branch = draft.branch.trim();
  if (!branch) {
    errors.branch = "请输入要新建并检出的分支名称";
  } else {
    const err = validateGitBranchLike(branch, "分支名称");
    if (err) errors.branch = err;
  }

  const startPoint = draft.startPoint.trim();
  if (startPoint) {
    const startErr = validateGitBranchLike(startPoint, "起始分支或提交");
    if (startErr) errors.startPoint = startErr;
  }

  return {
    valid: Object.keys(errors).length === 0,
    errors,
  };
}

export function buildGitCheckoutCreatePayload(
  draft: BranchCreateDraft,
): DesktopDevGitCheckoutInput {
  const branch = draft.branch.trim();
  const startPoint = draft.startPoint.trim();
  return {
    branch,
    createNew: true,
    startPoint: startPoint || null,
  };
}
