import {
  parseAppIntent,
  type DesktopOpenParams,
  type DesktopOpenWorkspaceIntent,
} from "@mistyberry/desktop-sdk";

export interface NormalizedWorkspaceTarget {
  rootPath: string;
  relativePath?: string;
  line?: number;
  column?: number;
  rejectedFilePathReason?: string;
}

export function normalizeRootPath(raw: string): string | null {
  if (typeof raw !== "string") return null;
  const trimmed = raw.trim().replace(/\\/g, "/");
  if (!trimmed || !trimmed.startsWith("/") || trimmed.length > 1024 || /[\0\r\n]/.test(trimmed)) {
    return null;
  }
  const segments = trimmed.split("/");
  if (segments.includes("..")) return null;
  if (trimmed === "/") return "/";
  const collapsed = trimmed.replace(/\/+/g, "/").replace(/\/+$/, "");
  return collapsed || "/";
}

export function validateInspectRootInput(raw: string): string | null {
  const trimmed = raw.trim();
  if (!trimmed) return "请输入宿主机目录绝对路径";
  if (!trimmed.startsWith("/")) return "目录路径必须为以 / 开头的宿主机绝对路径";
  if (trimmed === "/") return "禁止直接打开系统根目录 /";
  if (trimmed.length > 1024 || /[\0\r\n]/.test(trimmed)) {
    return "目录路径包含非法字符或超过 1024 字符上限";
  }
  if (trimmed.replace(/\\/g, "/").split("/").includes("..")) {
    return "目录路径不允许包含 .. 相对上级片段";
  }
  return null;
}

export function normalizeRelativeEntryPath(raw: string): {
  ok: boolean;
  value: string;
  error?: string;
} {
  if (typeof raw !== "string") {
    return { ok: false, value: "", error: "请输入有效相对路径" };
  }
  const trimmed = raw.trim().replace(/\\/g, "/");
  if (!trimmed) {
    return { ok: false, value: "", error: "路径不能为空" };
  }
  if (trimmed.length > 1024 || /[\0\r\n]/.test(trimmed)) {
    return { ok: false, value: "", error: "路径包含非法字符或超过长度限制" };
  }
  const withoutDotPrefix = trimmed.replace(/^(?:\.\/)+/, "");
  if (!withoutDotPrefix || withoutDotPrefix.startsWith("/")) {
    return { ok: false, value: "", error: "必须填写工作区内相对路径，不能以 / 开头" };
  }
  const cleaned = withoutDotPrefix.replace(/\/+/g, "/").replace(/\/+$/, "");
  const parts = cleaned.split("/");
  if (!cleaned || parts.some((part) => !part || part === "." || part === "..")) {
    return { ok: false, value: "", error: "相对路径不能包含空段、. 或 .. 上级跳转" };
  }
  if (parts[0]?.toLowerCase() === ".git") {
    return { ok: false, value: "", error: "禁止直接修改或访问 .git 内部元数据目录" };
  }
  return { ok: true, value: cleaned };
}

export function normalizeFilePathWithinRoot(
  rootPath: string,
  rawFilePath: string,
): { ok: boolean; relativePath?: string; error?: string } {
  const normalizedRoot = normalizeRootPath(rootPath);
  if (!normalizedRoot || normalizedRoot === "/") {
    return { ok: false, error: "工作区根目录无效" };
  }
  const candidate = rawFilePath.trim().replace(/\\/g, "/");
  if (!candidate) {
    return { ok: true };
  }
  if (/[\0\r\n]/.test(candidate) || candidate.length > 2048) {
    return { ok: false, error: "目标文件路径格式无效" };
  }

  let relativeCandidate = candidate;
  if (candidate.startsWith("/")) {
    const collapsed = candidate.replace(/\/+/g, "/");
    if (collapsed === normalizedRoot) {
      return { ok: true };
    }
    const prefix = `${normalizedRoot}/`;
    if (!collapsed.startsWith(prefix)) {
      return {
        ok: false,
        error: "目标文件绝对路径不在当前工作区目录下",
      };
    }
    relativeCandidate = collapsed.slice(prefix.length);
  }

  const parsed = normalizeRelativeEntryPath(relativeCandidate);
  if (!parsed.ok) {
    return { ok: false, error: parsed.error ?? "目标文件相对路径无效" };
  }
  return { ok: true, relativePath: parsed.value };
}

export function resolveOpenWorkspaceIntent(
  params?: DesktopOpenParams | null,
): NormalizedWorkspaceTarget | null {
  const parsed = parseAppIntent(params);
  if (!parsed || parsed.intent !== "open-workspace") {
    return null;
  }
  return normalizeOpenWorkspaceTarget(parsed);
}

export function normalizeOpenWorkspaceTarget(
  intent: DesktopOpenWorkspaceIntent,
): NormalizedWorkspaceTarget | null {
  const rootPath = normalizeRootPath(intent.rootPath);
  if (!rootPath || rootPath === "/") {
    return null;
  }
  const target: NormalizedWorkspaceTarget = { rootPath };
  if (intent.filePath !== undefined && intent.filePath.trim().length > 0) {
    const resolved = normalizeFilePathWithinRoot(rootPath, intent.filePath);
    if (resolved.ok && resolved.relativePath) {
      target.relativePath = resolved.relativePath;
    } else if (!resolved.ok) {
      target.rejectedFilePathReason = resolved.error ?? "文件路径无效";
    }
  }
  if (intent.line !== undefined && Number.isSafeInteger(intent.line) && intent.line >= 1) {
    target.line = intent.line;
  }
  if (intent.column !== undefined && Number.isSafeInteger(intent.column) && intent.column >= 1) {
    target.column = intent.column;
  }
  return target;
}

export function parentDirectoryOf(relativePath: string): string {
  const idx = relativePath.lastIndexOf("/");
  return idx <= 0 ? "" : relativePath.slice(0, idx);
}

export function ancestorDirectoriesOf(relativePath: string): string[] {
  const parts = relativePath.split("/").filter(Boolean);
  const dirs: string[] = [];
  for (let i = 1; i < parts.length; i += 1) {
    dirs.push(parts.slice(0, i).join("/"));
  }
  return dirs;
}
