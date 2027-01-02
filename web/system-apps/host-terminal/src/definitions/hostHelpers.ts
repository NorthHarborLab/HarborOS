import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import {
  parseAppIntent,
  type DesktopCreateRemoteHostInput,
  type DesktopCreateTerminalTicketInput,
  type DesktopOpenLocalCwdIntent,
  type DesktopOpenParams,
  type DesktopOpenRemoteFilesIntent,
  type DesktopOpenRemoteHostIntent,
  type DesktopRemoteHostAuthType,
  type DesktopRemoteHostItem,
  type DesktopSudoStatus,
  type DesktopUpdateRemoteHostInput,
} from "@mistyberry/desktop-sdk";
import { ALL_HOST_GROUPS, DEFAULT_HOST_GROUP, DEFAULT_SSH_PORT } from "./constants";
import type {
  RemoteHostFormDraft,
  RemoteHostGroupBucket,
  SemanticTone,
  TerminalConnectionStatus,
  TerminalTabDescriptor,
} from "./types";

export const SAFE_HOST_ADDRESS_PATTERN = /^[A-Za-z0-9][A-Za-z0-9._:-]{0,254}$/;
export const SAFE_LINUX_USERNAME_PATTERN = /^[a-z_][a-z0-9_-]{0,62}\$?$/i;

function hasControlChar(value: string): boolean {
  for (let index = 0; index < value.length; index += 1) {
    const code = value.charCodeAt(index);
    if (code < 32 || code === 127) return true;
  }
  return false;
}

function normalizeSingleTag(raw: string): string | null {
  const trimmed = raw.trim();
  if (!trimmed || trimmed.length > 32 || hasControlChar(trimmed)) return null;
  return trimmed;
}

export function resolveHostGroup(host: Pick<DesktopRemoteHostItem, "tags">): string {
  const first = host.tags[0]?.trim();
  if (!first) return DEFAULT_HOST_GROUP;
  if (first.toLowerCase().startsWith("group:")) {
    const stripped = first.slice(6).trim();
    return stripped || DEFAULT_HOST_GROUP;
  }
  return first;
}

export function extractExtraTags(tags: readonly string[]): string[] {
  if (tags.length <= 1) return [];
  const seen = new Set<string>();
  const result: string[] = [];
  for (const item of tags.slice(1)) {
    const normalized = normalizeSingleTag(item);
    if (!normalized) continue;
    const lower = normalized.toLowerCase();
    if (seen.has(lower)) continue;
    seen.add(lower);
    result.push(normalized);
  }
  return result;
}

export function buildTagsFromGroupAndExtra(group: string, extraTagsText: string): string[] {
  const cleanGroup = normalizeSingleTag(group);
  const rawExtras = extraTagsText
    .split(/[,，;；]+/)
    .map((part) => normalizeSingleTag(part))
    .filter((item): item is string => item !== null);

  if (!cleanGroup && rawExtras.length === 0) {
    return [];
  }

  const head = cleanGroup ?? DEFAULT_HOST_GROUP;
  const seen = new Set<string>([head.toLowerCase()]);
  const tags: string[] = [head];

  for (const tag of rawExtras) {
    const lower = tag.toLowerCase();
    if (seen.has(lower)) continue;
    seen.add(lower);
    tags.push(tag);
    if (tags.length >= 16) break;
  }

  if (tags.length === 1 && tags[0] === DEFAULT_HOST_GROUP) {
    return [];
  }
  return tags;
}

export function extractHostGroups(hosts: readonly DesktopRemoteHostItem[]): string[] {
  const seen = new Set<string>();
  const groups: string[] = [];
  for (const item of hosts) {
    const group = resolveHostGroup(item);
    if (!seen.has(group)) {
      seen.add(group);
      groups.push(group);
    }
  }
  return groups.sort((left, right) => {
    if (left === DEFAULT_HOST_GROUP) return 1;
    if (right === DEFAULT_HOST_GROUP) return -1;
    return left.localeCompare(right, "zh-CN");
  });
}

export function formatHostEndpoint(
  host: Pick<DesktopRemoteHostItem, "username" | "host" | "port">,
): string {
  return `${host.username}@${host.host}:${host.port}`;
}

export function filterRemoteHosts(
  hosts: readonly DesktopRemoteHostItem[],
  options: { group?: string; search?: string },
): DesktopRemoteHostItem[] {
  const activeGroup = options.group && options.group !== ALL_HOST_GROUPS ? options.group : "";
  const query = (options.search ?? "").trim().toLowerCase();

  return hosts.filter((item) => {
    const itemGroup = resolveHostGroup(item);
    if (activeGroup && itemGroup !== activeGroup) {
      return false;
    }
    if (!query) return true;
    const endpoint = formatHostEndpoint(item).toLowerCase();
    return (
      item.name.toLowerCase().includes(query) ||
      item.host.toLowerCase().includes(query) ||
      item.username.toLowerCase().includes(query) ||
      endpoint.includes(query) ||
      itemGroup.toLowerCase().includes(query) ||
      item.tags.some((tag) => tag.toLowerCase().includes(query)) ||
      (item.lastOsSummary ?? "").toLowerCase().includes(query) ||
      (item.description ?? "").toLowerCase().includes(query)
    );
  });
}

export function groupRemoteHosts(hosts: readonly DesktopRemoteHostItem[]): RemoteHostGroupBucket[] {
  const buckets = new Map<string, DesktopRemoteHostItem[]>();
  for (const item of hosts) {
    const group = resolveHostGroup(item);
    const list = buckets.get(group);
    if (list) {
      list.push(item);
    } else {
      buckets.set(group, [item]);
    }
  }
  const orderedGroups = Array.from(buckets.keys()).sort((left, right) => {
    if (left === DEFAULT_HOST_GROUP) return 1;
    if (right === DEFAULT_HOST_GROUP) return -1;
    return left.localeCompare(right, "zh-CN");
  });

  return orderedGroups.map((group) => ({
    group,
    items: buckets.get(group) ?? [],
  }));
}

export function createEmptyRemoteHostDraft(defaultSecretReference = ""): RemoteHostFormDraft {
  return {
    name: "",
    group: "",
    extraTagsText: "",
    host: "",
    port: String(DEFAULT_SSH_PORT),
    username: "root",
    authType: "private-key",
    secretReference: defaultSecretReference,
    passphraseSecretReference: "",
    defaultCwd: "",
    defaultShell: "",
    description: "",
  };
}

export function draftFromRemoteHost(item: DesktopRemoteHostItem): RemoteHostFormDraft {
  const group = resolveHostGroup(item);
  return {
    id: item.id,
    version: item.version,
    name: item.name,
    group: group === DEFAULT_HOST_GROUP ? "" : group,
    extraTagsText: extractExtraTags(item.tags).join(", "),
    host: item.host,
    port: String(item.port),
    username: item.username,
    authType: item.authType,
    secretReference: item.secretReference,
    passphraseSecretReference: item.passphraseSecretReference ?? "",
    defaultCwd: item.defaultCwd ?? "",
    defaultShell: item.defaultShell ?? "",
    description: item.description ?? "",
  };
}

export function isRemoteHostDraftEqual(
  left: RemoteHostFormDraft,
  right: RemoteHostFormDraft,
): boolean {
  return (
    left.name === right.name &&
    left.group === right.group &&
    left.extraTagsText === right.extraTagsText &&
    left.host === right.host &&
    left.port === right.port &&
    left.username === right.username &&
    left.authType === right.authType &&
    left.secretReference === right.secretReference &&
    left.passphraseSecretReference === right.passphraseSecretReference &&
    left.defaultCwd === right.defaultCwd &&
    left.defaultShell === right.defaultShell &&
    left.description === right.description
  );
}

const SECRET_RECORD_PATH_PATTERN =
  /^[A-Za-z0-9\u4e00-\u9fff][A-Za-z0-9\u4e00-\u9fff._-]*(?:\/[A-Za-z0-9\u4e00-\u9fff._-]+)*$/u;
const SCOPED_SECRET_REFERENCE_PREFIX = /^(?:personal|service):/;

export function isValidSecretReferenceValue(reference: string): boolean {
  const trimmed = reference.trim();
  if (!trimmed || trimmed.length > 512) return false;
  if (hasControlChar(trimmed) || /\s/.test(trimmed)) return false;
  if (trimmed.includes("-----BEGIN")) return false;
  if (trimmed.startsWith("vault:")) return true;
  const path = trimmed.replace(SCOPED_SECRET_REFERENCE_PREFIX, "");
  if (!path) return false;
  return (
    SECRET_RECORD_PATH_PATTERN.test(path) &&
    !path.split("/").some((segment) => segment === "." || segment === "..")
  );
}

export function validateRemoteHostDraft(
  draft: RemoteHostFormDraft,
  isEditing = false,
): Record<string, string> {
  const errors: Record<string, string> = {};

  const name = draft.name.trim();
  if (!name) {
    errors.name = "请输入远程主机名称";
  } else if (name.length > 128 || hasControlChar(name)) {
    errors.name = "主机名称不能超过 128 个字符且不能包含控制字符";
  }

  const group = draft.group.trim();
  if (group && (group.length > 32 || hasControlChar(group))) {
    errors.group = "资产分组名称不能超过 32 个字符";
  }

  const host = draft.host.trim();
  if (!host) {
    errors.host = "请输入远程主机 IP 地址或域名";
  } else if (!SAFE_HOST_ADDRESS_PATTERN.test(host)) {
    errors.host = "主机地址格式无效（禁止空白字符与前导连字符）";
  }

  const portText = String(draft.port ?? "").trim();
  const portNumber = Number(portText);
  if (!portText || !/^\d+$/.test(portText) || portNumber < 1 || portNumber > 65535) {
    errors.port = "SSH 端口必须是 1 至 65535 之间的整数";
  }

  const username = draft.username.trim();
  if (!username) {
    errors.username = "请输入 Linux 登录用户名";
  } else if (!SAFE_LINUX_USERNAME_PATTERN.test(username)) {
    errors.username = "用户名需符合 Linux 账户命名规范（字母或下划线开头）";
  }

  if (draft.authType !== "private-key" && draft.authType !== "password") {
    errors.authType = "请选择有效的 SSH 认证方式";
  }

  const secretRef = draft.secretReference.trim();
  if (!secretRef && !isEditing) {
    errors.secretReference = "请选择密钥库中的加密凭据引用";
  } else if (secretRef && !isValidSecretReferenceValue(secretRef)) {
    errors.secretReference = "必须选择合法的密钥库引用路径";
  }

  const passphraseRef = draft.passphraseSecretReference.trim();
  if (draft.authType === "private-key" && passphraseRef) {
    if (!isValidSecretReferenceValue(passphraseRef)) {
      errors.passphraseSecretReference = "私钥口令引用必须是合法的密钥库路径";
    }
  }

  const cwd = draft.defaultCwd.trim();
  if (cwd && (hasControlChar(cwd) || (!cwd.startsWith("/") && !cwd.startsWith("~")))) {
    errors.defaultCwd = "默认工作目录需以 / 或 ~ 开头且不含控制字符";
  }

  const shell = draft.defaultShell.trim();
  if (shell && (hasControlChar(shell) || shell.startsWith("-"))) {
    errors.defaultShell = "默认 Shell 格式无效";
  }

  const desc = draft.description.trim();
  if (desc && (desc.length > 500 || /[\0\r\n]/.test(desc))) {
    errors.description = "备注说明需为单行文本且不超过 500 个字符";
  }

  return errors;
}

export function toCreateRemoteHostInput(draft: RemoteHostFormDraft): DesktopCreateRemoteHostInput {
  const cwd = draft.defaultCwd.trim();
  const shell = draft.defaultShell.trim();
  const desc = draft.description.trim();
  const passphraseRef =
    draft.authType === "private-key" ? draft.passphraseSecretReference.trim() : "";

  return {
    name: draft.name.trim(),
    host: draft.host.trim(),
    port: Number(String(draft.port ?? "").trim()) || DEFAULT_SSH_PORT,
    username: draft.username.trim(),
    authType: draft.authType,
    secretReference: draft.secretReference.trim(),
    passphraseSecretReference: passphraseRef || null,
    defaultCwd: cwd || null,
    defaultShell: shell || null,
    tags: buildTagsFromGroupAndExtra(draft.group, draft.extraTagsText),
    description: desc || null,
  };
}

export function toUpdateRemoteHostInput(draft: RemoteHostFormDraft): DesktopUpdateRemoteHostInput {
  const base = toCreateRemoteHostInput(draft);
  return {
    ...base,
    ...(draft.version !== undefined ? { version: draft.version } : {}),
  };
}

export function classifyProbeStatusTone(status: string | null | undefined): SemanticTone {
  const normalized = (status ?? "").trim().toLowerCase();
  if (normalized === "healthy") return "success";
  if (normalized === "untrusted_key" || normalized === "ssh_host_key_untrusted") return "warning";
  if (
    normalized === "unreachable" ||
    normalized === "auth_failed" ||
    normalized === "ssh_host_key_mismatch"
  ) {
    return "danger";
  }
  return "neutral";
}

export function formatProbeStatusLabel(status: string | null | undefined): string {
  const normalized = (status ?? "").trim().toLowerCase();
  if (normalized === "healthy") return "连通正常";
  if (normalized === "untrusted_key") return "待确认指纹";
  if (normalized === "unreachable") return "网络不可达";
  if (normalized === "auth_failed") return "认证失败";
  if (!normalized) return "未探测";
  return status ?? "未探测";
}

export function formatTerminalStatusLabel(
  status: TerminalConnectionStatus,
  exitCode?: number | null,
): string {
  switch (status) {
    case "connecting":
      return "连接中";
    case "connected":
      return "已连接";
    case "untrusted-key":
      return "指纹待核验";
    case "error":
      return "连接异常";
    case "exited":
      return exitCode !== null && exitCode !== undefined ? `已退出 (${exitCode})` : "已退出";
  }
}

export function classifyTerminalStatusTone(status: TerminalConnectionStatus): SemanticTone {
  switch (status) {
    case "connected":
      return "success";
    case "connecting":
      return "info";
    case "untrusted-key":
      return "warning";
    case "error":
      return "danger";
    case "exited":
      return "neutral";
  }
}

export function formatAuthTypeLabel(authType: DesktopRemoteHostAuthType): string {
  return authType === "private-key" ? "SSH 私钥引用" : "密码密钥库引用";
}

export function formatShortFingerprint(fingerprint: string | null | undefined): string {
  if (!fingerprint) return "未绑定 (TOFU)";
  if (fingerprint.length <= 26) return fingerprint;
  return `${fingerprint.slice(0, 16)}…${fingerprint.slice(-8)}`;
}

export function formatDateTime(iso: string | null | undefined): string {
  if (!iso) return "—";
  const parsed = Date.parse(iso);
  if (!Number.isFinite(parsed)) return iso;
  return formatDesktopDateTime(parsed, { includeZoneLabel: false });
}

export function computeSudoRemainingSeconds(
  status: DesktopSudoStatus | undefined,
  nowMs = Date.now(),
): number {
  if (!status || !status.elevated) return 0;
  if (status.elevatedUntil) {
    const parsed = Date.parse(status.elevatedUntil);
    if (Number.isFinite(parsed)) {
      return Math.max(0, Math.ceil((parsed - nowMs) / 1_000));
    }
  }
  return Math.max(0, Math.trunc(status.remainingSeconds));
}

export function formatCountdownMmSs(totalSeconds: number): string {
  const safe = Math.max(0, Math.trunc(totalSeconds));
  const minutes = Math.floor(safe / 60);
  const seconds = safe % 60;
  return `${String(minutes).padStart(2, "0")}:${String(seconds).padStart(2, "0")}`;
}

export function isUserCancelledError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  return (error as { code?: unknown }).code === "USER_CANCELLED";
}

export function isSudoElevationRequiredError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  const record = error as { code?: unknown; status?: unknown; message?: unknown };
  const code = typeof record.code === "string" ? record.code.toLowerCase() : "";
  if (code === "sudo_elevation_required" || code === "sudo-elevation-required") {
    return true;
  }
  const message = typeof record.message === "string" ? record.message.toLowerCase() : "";
  return Boolean(
    record.status === 403 &&
    (message.includes("sudo_elevation_required") ||
      message.includes("sudo-elevation-required") ||
      message.includes("sudo 提权")),
  );
}

export function isConcurrencyConflictError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  const record = error as { status?: unknown; code?: unknown };
  const code = typeof record.code === "string" ? record.code.toLowerCase() : "";
  return record.status === 409 || code.includes("conflict");
}

export function formatTerminalError(error: unknown, fallback: string): string {
  if (error && typeof error === "object") {
    const record = error as { status?: unknown; code?: unknown; message?: unknown };
    const code = typeof record.code === "string" ? record.code : "";
    const msg = typeof record.message === "string" ? record.message.trim() : "";
    if (record.status === 409 || code === "remote_host_version_conflict") {
      return msg || "远程主机档案已被其他会话并发修改（409），请刷新后重试";
    }
    if (msg) return msg;
  }
  if (error instanceof Error && error.message.trim()) return error.message;
  return fallback;
}

export interface SudoAutoElevateOptions<T> {
  isCurrentlyElevated: () => boolean;
  requestElevation: (reason: string) => Promise<DesktopSudoStatus>;
  onElevated?: (status: DesktopSudoStatus) => void;
  reason: string;
  operation: () => Promise<T>;
}

export async function executeWithSudoAutoElevation<T>(
  options: SudoAutoElevateOptions<T>,
): Promise<T> {
  let elevatedInTurn = false;
  if (!options.isCurrentlyElevated()) {
    const nextStatus = await options.requestElevation(options.reason);
    options.onElevated?.(nextStatus);
    elevatedInTurn = true;
  }
  try {
    return await options.operation();
  } catch (error) {
    if (!elevatedInTurn && isSudoElevationRequiredError(error)) {
      const nextStatus = await options.requestElevation(options.reason);
      options.onElevated?.(nextStatus);
      return await options.operation();
    }
    throw error;
  }
}

export type HostTerminalInboundIntent =
  | DesktopOpenLocalCwdIntent
  | DesktopOpenRemoteHostIntent
  | DesktopOpenRemoteFilesIntent;

export function parseHostTerminalIntent(
  params?: DesktopOpenParams | null,
): HostTerminalInboundIntent | null {
  const parsed = parseAppIntent(params);
  if (!parsed) return null;
  if (
    parsed.intent === "open-local-cwd" ||
    parsed.intent === "open-remote-host" ||
    parsed.intent === "open-remote-files"
  ) {
    return parsed;
  }
  return null;
}

export function findRemoteHostById(
  hosts: readonly DesktopRemoteHostItem[],
  hostId: string,
): DesktopRemoteHostItem | undefined {
  const cleanId = hostId.trim();
  if (!cleanId) return undefined;
  return hosts.find((item) => item.id === cleanId);
}

export function buildOpenRemoteFilesIntent(host: {
  id: string | number;
  defaultCwd?: string | null;
}): DesktopOpenRemoteFilesIntent {
  const remotePath = typeof host.defaultCwd === "string" ? host.defaultCwd.trim() : "";
  return {
    intent: "open-remote-files",
    hostId: String(host.id).trim(),
    ...(remotePath ? { remotePath } : {}),
  };
}

export function resolveRemoteFilesTargetFromTab(
  tab: Pick<TerminalTabDescriptor, "kind" | "remoteHostId" | "cwd">,
  hosts: readonly DesktopRemoteHostItem[],
): { id: string; defaultCwd?: string | null } | null {
  if (tab.kind !== "remote-ssh" || !tab.remoteHostId) return null;
  const matched = findRemoteHostById(hosts, tab.remoteHostId);
  if (matched) {
    return {
      id: matched.id,
      defaultCwd: matched.defaultCwd,
    };
  }
  return {
    id: tab.remoteHostId,
    defaultCwd: tab.cwd ?? null,
  };
}

export function normalizeTerminalCwd(rawCwd?: string | null): string | undefined {
  const trimmed = (rawCwd ?? "").trim();
  if (!trimmed || /[\0\r\n]/.test(trimmed)) return undefined;
  if (trimmed === "/") return "/";
  return trimmed.replace(/\/+$/, "") || "/";
}

export function extractCwdDisplayName(cwd: string): string {
  const normalized = normalizeTerminalCwd(cwd);
  if (!normalized) return "";
  if (normalized === "/" || normalized === "~") return normalized;
  const slashIdx = normalized.lastIndexOf("/");
  return slashIdx >= 0 ? normalized.slice(slashIdx + 1) || "/" : normalized;
}

export interface LocalUserTabPresentation {
  title: string;
  subtitle: string;
  tooltip: string;
  cwd?: string;
}

export function buildLocalUserTabPresentation(options: {
  customCwd?: string | null;
  localUsername?: string;
  localHomePath?: string;
}): LocalUserTabPresentation {
  const explicitCwd = normalizeTerminalCwd(options.customCwd);
  if (explicitCwd) {
    const dirName = extractCwdDisplayName(explicitCwd);
    const title = `本地 · ${dirName}`;
    return {
      title,
      subtitle: explicitCwd,
      tooltip: `${title} (${explicitCwd})`,
      cwd: explicitCwd,
    };
  }

  const userLabel = (options.localUsername ?? "").trim() || "local";
  const homeCwd = normalizeTerminalCwd(options.localHomePath);
  if (homeCwd) {
    const homeDirName = extractCwdDisplayName(homeCwd);
    return {
      title: `${userLabel}@localhost`,
      subtitle: homeCwd,
      tooltip: `本地 · ${homeDirName} (${userLabel}@localhost · ${homeCwd})`,
      cwd: homeCwd,
    };
  }

  return {
    title: `${userLabel}@localhost`,
    subtitle: "本机用户伪终端",
    tooltip: `${userLabel}@localhost (本机用户伪终端)`,
    cwd: undefined,
  };
}

export function buildTerminalTicketInput(
  tab: Pick<TerminalTabDescriptor, "kind" | "remoteHostId" | "cwd" | "shell" | "trustFingerprint">,
  size: { cols: number; rows: number },
): DesktopCreateTerminalTicketInput {
  if (tab.kind === "remote-ssh") {
    return {
      targetKind: "remote",
      remoteHostId: tab.remoteHostId,
      cwd: tab.cwd,
      shell: tab.shell,
      cols: size.cols,
      rows: size.rows,
      ...(tab.trustFingerprint ? { trustFingerprint: tab.trustFingerprint } : {}),
    };
  }

  return {
    targetKind: "local",
    sudo: tab.kind === "local-sudo",
    cwd: tab.cwd,
    shell: tab.shell,
    cols: size.cols,
    rows: size.rows,
  };
}
