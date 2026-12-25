import type {
  DesktopRemoteHostAuthType,
  DesktopRemoteHostItem,
  DesktopRemoteHostList,
  DesktopRemoteHostProbeResult,
  DesktopRemoteHostSecretOption,
  DesktopTerminalTargetKind,
  DesktopTerminalTicket,
} from "@desktop/contracts";

function asRecord(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) {
    throw new Error("终端管理响应格式无效");
  }
  return value as Record<string, unknown>;
}

function asString(value: unknown): string {
  if (typeof value !== "string") throw new Error("终端管理响应字符串字段无效");
  return value;
}

function asIdString(value: unknown): string {
  if (typeof value === "string" && value.length > 0) return value;
  if (typeof value === "number" && Number.isSafeInteger(value)) return String(value);
  throw new Error("终端管理响应标识字段无效");
}

function asNumber(value: unknown): number {
  if (typeof value !== "number" || !Number.isFinite(value)) {
    throw new Error("终端管理响应数值字段无效");
  }
  return value;
}

function asVersionNumber(value: unknown): number {
  if (value === undefined || value === null) return 1;
  if (typeof value === "number" && Number.isSafeInteger(value)) return value;
  if (typeof value === "string" && /^\d+$/.test(value)) return Number(value);
  throw new Error("终端管理响应版本字段无效");
}

function asBool(value: unknown): boolean {
  if (typeof value !== "boolean") throw new Error("终端管理响应布尔字段无效");
  return value;
}

function asNullableString(value: unknown): string | null {
  if (value === null || value === undefined) return null;
  return asString(value);
}

function asNullableNumber(value: unknown): number | null {
  if (value === null || value === undefined) return null;
  return asNumber(value);
}

export function parseRemoteHostItem(value: unknown): DesktopRemoteHostItem {
  const r = asRecord(value);
  const rawAuth = asString(r.authType);
  const authType: DesktopRemoteHostAuthType =
    rawAuth === "private-key" || rawAuth === "password"
      ? rawAuth
      : rawAuth === "privateKey" || rawAuth === "ssh-key"
        ? "private-key"
        : (() => {
            throw new Error("远程主机认证方式无效");
          })();
  return {
    id: asIdString(r.id),
    name: asString(r.name),
    host: asString(r.host),
    port: r.port === undefined ? 22 : asNumber(r.port),
    username: asString(r.username),
    authType,
    secretReference: asString(r.secretReference),
    passphraseSecretReference: asNullableString(r.passphraseSecretReference),
    pinnedFingerprint: asNullableString(r.pinnedFingerprint),
    defaultCwd: asNullableString(r.defaultCwd),
    defaultShell: asNullableString(r.defaultShell),
    tags: Array.isArray(r.tags) ? r.tags.map(asString) : [],
    description: asNullableString(r.description),
    lastProbedAt: asNullableString(r.lastProbedAt),
    lastProbeStatus: asNullableString(r.lastProbeStatus),
    lastOsSummary: asNullableString(r.lastOsSummary),
    version: asVersionNumber(r.version),
    createdAt: r.createdAt === undefined ? "" : asString(r.createdAt),
    updatedAt: r.updatedAt === undefined ? "" : asString(r.updatedAt),
  };
}

export function parseRemoteHostList(value: unknown): DesktopRemoteHostList {
  if (Array.isArray(value)) {
    const items = value.map(parseRemoteHostItem);
    return {
      hostAgentConnected: true,
      canConnect: true,
      canManageRemote: false,
      items,
      total: items.length,
    };
  }
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("远程主机列表无效");
  const items = r.items.map(parseRemoteHostItem);
  return {
    hostAgentConnected: r.hostAgentConnected === undefined ? true : asBool(r.hostAgentConnected),
    canConnect: r.canConnect === undefined ? true : asBool(r.canConnect),
    canManageRemote: r.canManageRemote === undefined ? false : asBool(r.canManageRemote),
    ...(typeof r.allowSudo === "boolean" ? { allowSudo: r.allowSudo } : {}),
    ...(typeof r.sudoElevated === "boolean" ? { sudoElevated: r.sudoElevated } : {}),
    ...(typeof r.localUsername === "string" ? { localUsername: r.localUsername } : {}),
    ...(typeof r.localHomePath === "string" ? { localHomePath: r.localHomePath } : {}),
    items,
    total: r.total === undefined ? items.length : asNumber(r.total),
  };
}

function parseSingleSecretOption(value: unknown): DesktopRemoteHostSecretOption {
  if (typeof value === "string") {
    if (!value.trim()) throw new Error("远程主机密钥引用无效");
    return { reference: value, label: value };
  }
  const r = asRecord(value);
  const reference = asString(r.reference);
  return {
    reference,
    label: typeof r.label === "string" && r.label.trim() ? r.label : reference,
    ...(typeof r.path === "string" ? { path: r.path } : {}),
    ...(typeof r.key === "string" ? { key: r.key } : {}),
  };
}

export function parseRemoteHostSecretOptions(value: unknown): DesktopRemoteHostSecretOption[] {
  if (Array.isArray(value)) {
    return value.map(parseSingleSecretOption);
  }
  const r = asRecord(value);
  const list = Array.isArray(r.items)
    ? r.items
    : Array.isArray(r.secretReferences)
      ? r.secretReferences
      : null;
  if (!list) throw new Error("远程主机密钥选项响应无效");
  return list.map(parseSingleSecretOption);
}

export function parseRemoteHostProbeResult(value: unknown): DesktopRemoteHostProbeResult {
  const r = asRecord(value);
  return {
    reachable: asBool(r.reachable),
    authenticated: r.authenticated === undefined ? false : asBool(r.authenticated),
    trustedHostKey: r.trustedHostKey === undefined ? false : asBool(r.trustedHostKey),
    serverFingerprint: asNullableString(r.serverFingerprint),
    pinnedFingerprint: asNullableString(r.pinnedFingerprint),
    hostKeyAlgorithm: asNullableString(r.hostKeyAlgorithm),
    osPrettyName: asNullableString(r.osPrettyName),
    kernelVersion: asNullableString(r.kernelVersion),
    architecture: asNullableString(r.architecture),
    uptimeSummary: asNullableString(r.uptimeSummary),
    loadAverage: asNullableString(r.loadAverage),
    latencyMs: asNullableNumber(r.latencyMs),
    errorCode: asNullableString(r.errorCode),
    message: asNullableString(r.message),
  };
}

export function parseDeleteRemoteHostResult(value: unknown): { deleted: boolean } {
  if (value === undefined || value === null) return { deleted: true };
  const r = asRecord(value);
  return { deleted: r.deleted === undefined ? true : asBool(r.deleted) };
}

export function resolveHostWebSocketUrl(rawWsPath: string, origin?: string): string {
  if (
    (!rawWsPath.startsWith("/api/host/") && !rawWsPath.startsWith("/api/system/terminal/ws?")) ||
    rawWsPath.length <= "/api/host/".length ||
    rawWsPath.includes("..") ||
    /[\\\s\r\n]/.test(rawWsPath)
  ) {
    throw new Error("终端 WebSocket 票据路径无效");
  }
  const effectiveOrigin =
    origin ??
    (typeof window !== "undefined" && typeof window.location?.origin === "string"
      ? window.location.origin
      : "");
  if (!effectiveOrigin || effectiveOrigin === "null") {
    throw new Error("无法解析当前桌面主源以生成终端 WebSocket 地址");
  }
  let base: URL;
  try {
    base = new URL(effectiveOrigin);
  } catch {
    throw new Error("桌面主源 URL 格式无效");
  }
  if (base.protocol !== "http:" && base.protocol !== "https:") {
    throw new Error("桌面主源协议不支持 WebSocket 升级");
  }
  const resolved = new URL(rawWsPath, base);
  if (
    resolved.origin !== base.origin ||
    (!resolved.pathname.startsWith("/api/host/") && resolved.pathname !== "/api/system/terminal/ws")
  ) {
    throw new Error("终端 WebSocket 票据路径越界");
  }
  resolved.protocol = base.protocol === "https:" ? "wss:" : "ws:";
  return resolved.href;
}

export function parseTerminalTicket(value: unknown, origin?: string): DesktopTerminalTicket {
  const r = asRecord(value);
  const rawWsPath = asString(r.wsPath);
  const wsUrl = resolveHostWebSocketUrl(rawWsPath, origin);
  const targetKind =
    r.targetKind === "local" || r.targetKind === "remote" || r.targetKind === "docker-exec"
      ? (r.targetKind as DesktopTerminalTargetKind)
      : undefined;
  return {
    ...(typeof r.ticket === "string" ? { ticket: r.ticket } : {}),
    wsPath: rawWsPath,
    wsUrl,
    expiresAt: asString(r.expiresAt),
    ...(targetKind ? { targetKind } : {}),
    ...(typeof r.title === "string" ? { title: r.title } : {}),
  };
}
