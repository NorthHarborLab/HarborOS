export const OUTSIDE_HOME_SUDO_NOTICE =
  "当前仅限访问个人主目录，访问系统路径请先开启右侧 Sudo 管理员模式";

export const OUTSIDE_HOME_FORBIDDEN_NOTICE =
  "当前账号仅限访问个人主目录，无权访问主目录以外的系统路径";

/**
 * Normalizes a POSIX path by resolving `.` / `..` segments on absolute paths
 * and stripping trailing slashes (`"/"` normalizes to `""` so root is never
 * treated as a user `$HOME` prefix).
 */
export function normalizeHomeBoundPath(rawPath: string): string {
  const trimmed = rawPath.trim();
  if (!trimmed) return "";

  if (!trimmed.startsWith("/")) {
    return trimmed.replace(/\/+$/, "");
  }

  const parts = trimmed.split("/");
  const resolved: string[] = [];
  for (const part of parts) {
    if (!part || part === ".") continue;
    if (part === "..") {
      resolved.pop();
    } else {
      resolved.push(part);
    }
  }

  return resolved.length > 0 ? `/${resolved.join("/")}` : "";
}

/**
 * Expands `~` or `~/...` against `home` when `home` is a valid non-root directory.
 */
export function expandHomeAlias(rawPath: string, home: string): string {
  const trimmed = rawPath.trim();
  const normalizedHome = normalizeHomeBoundPath(home);
  if (!normalizedHome) return trimmed;
  if (trimmed === "~") return normalizedHome;
  if (trimmed.startsWith("~/")) {
    const suffix = trimmed.slice(2).replace(/^\/+/, "");
    return suffix ? `${normalizedHome}/${suffix}` : normalizedHome;
  }
  return trimmed;
}

/**
 * Returns `true` iff `home` is non-empty (and not `"/"`) and `targetPath`
 * normalizes to `home` itself or a descendant inside `home + "/"`.
 */
export function isWithinHome(targetPath: string, home: string): boolean {
  const normalizedHome = normalizeHomeBoundPath(home);
  if (!normalizedHome) return false;

  const trimmedTarget = targetPath.trim();
  if (!trimmedTarget.startsWith("/")) return false;

  const normalizedTarget = normalizeHomeBoundPath(trimmedTarget);
  if (!normalizedTarget) return false;

  return normalizedTarget === normalizedHome || normalizedTarget.startsWith(`${normalizedHome}/`);
}

/**
 * Resolves the default directory path for destination or SQLite index modals,
 * clamping paths outside `$HOME` back to `homePath` whenever `sudoMode` is off.
 */
export function resolveDefaultScopedPath(
  candidatePath: string,
  homePath: string,
  sudoMode: boolean,
): string {
  const cleanCandidate = candidatePath.trim();
  const cleanHome = normalizeHomeBoundPath(homePath);
  if (sudoMode) {
    return cleanCandidate || cleanHome || "/";
  }
  if (cleanHome) {
    return cleanCandidate && isWithinHome(cleanCandidate, cleanHome) ? cleanCandidate : cleanHome;
  }
  return cleanCandidate || "/";
}

export interface SudoExitNavigationInput {
  currentPath: string;
  homePath: string;
  historyBack: readonly string[];
  historyForward: readonly string[];
}

export interface SudoExitNavigationResult {
  currentPath: string;
  pathDraft: string;
  snappedToHome: boolean;
  historyBack: string[];
  historyForward: string[];
}

/**
 * Prunes navigation history outside `$HOME` and snaps `currentPath` / `pathDraft`
 * back to `$HOME` before reloading when exiting Sudo mode from a system path.
 */
export function resolveSudoExitState(input: SudoExitNavigationInput): SudoExitNavigationResult {
  const cleanHome = normalizeHomeBoundPath(input.homePath);
  if (!cleanHome) {
    return {
      currentPath: input.currentPath,
      pathDraft: input.currentPath,
      snappedToHome: false,
      historyBack: [...input.historyBack],
      historyForward: [...input.historyForward],
    };
  }

  const prunedBack = input.historyBack.filter((entry) => isWithinHome(entry, cleanHome));
  const prunedForward = input.historyForward.filter((entry) => isWithinHome(entry, cleanHome));
  const withinHome = isWithinHome(input.currentPath, cleanHome);
  const nextPath = withinHome ? input.currentPath : cleanHome;

  return {
    currentPath: nextPath,
    pathDraft: nextPath,
    snappedToHome: !withinHome,
    historyBack: prunedBack,
    historyForward: prunedForward,
  };
}

export interface AddressBarGuardInput {
  draftPath: string;
  currentPath: string;
  homePath: string;
  sudoMode: boolean;
  allowSudo: boolean;
}

export type AddressBarGuardResult =
  | {
      allowed: true;
      noop: boolean;
      targetPath: string;
    }
  | {
      allowed: false;
      restoredDraft: string;
      message: string;
    };

/**
 * Validates an address-bar path submission against the `$HOME` sandbox when Sudo mode is off.
 */
export function resolveAddressBarNavigation(input: AddressBarGuardInput): AddressBarGuardResult {
  const expanded = expandHomeAlias(input.draftPath, input.homePath);
  if (!expanded) {
    return {
      allowed: true,
      noop: true,
      targetPath: input.currentPath,
    };
  }

  const cleanHome = normalizeHomeBoundPath(input.homePath);
  if (!input.sudoMode && cleanHome && !isWithinHome(expanded, cleanHome)) {
    return {
      allowed: false,
      restoredDraft: input.currentPath,
      message: input.allowSudo ? OUTSIDE_HOME_SUDO_NOTICE : OUTSIDE_HOME_FORBIDDEN_NOTICE,
    };
  }

  return {
    allowed: true,
    noop: expanded === input.currentPath,
    targetPath: expanded,
  };
}

export interface CommandBarStatusInput {
  isMountsView?: boolean;
  mountCount?: number;
  isSearchingIndex: boolean;
  searchQuery: string;
  selectedCount: number;
  sudoMode: boolean;
  sudoCountdownLabel: string;
  currentWritable: boolean;
  currentBlockedReason: string | null;
  homePath: string;
}

export type CommandBarStatusPill =
  | { kind: "mounts"; label: string }
  | { kind: "index-search"; label: string }
  | { kind: "selection"; label: string }
  | { kind: "sudo"; label: string }
  | { kind: "readonly"; label: string; reason: string }
  | { kind: "home"; label: string };

/**
 * Computes the right-hand contextual status pill in the permanent 40px Win11 Command Bar.
 */
export function resolveCommandBarStatus(input: CommandBarStatusInput): CommandBarStatusPill {
  if (input.isMountsView) {
    const count = input.mountCount ?? 0;
    return {
      kind: "mounts",
      label: count > 0 ? `磁盘与挂载 · ${count} 个卷` : "磁盘与挂载",
    };
  }
  if (input.isSearchingIndex) {
    return {
      kind: "index-search",
      label: `索引检索: ${input.searchQuery.trim()}`,
    };
  }
  if (input.selectedCount > 0) {
    return {
      kind: "selection",
      label: `已选中 ${input.selectedCount} 项`,
    };
  }
  if (input.sudoMode) {
    return {
      kind: "sudo",
      label: `Sudo 全盘模式 · ${input.sudoCountdownLabel}`,
    };
  }
  if (!input.currentWritable && input.currentBlockedReason) {
    return {
      kind: "readonly",
      label: "只读目录",
      reason: input.currentBlockedReason,
    };
  }
  const displayHome = normalizeHomeBoundPath(input.homePath) || input.homePath.trim() || "~";
  return {
    kind: "home",
    label: `主目录: ${displayHome}`,
  };
}

export function formatPasteCommandLabel(clipboardCount: number | null | undefined): string {
  return clipboardCount && clipboardCount > 0 ? `粘贴 (${clipboardCount})` : "粘贴";
}
