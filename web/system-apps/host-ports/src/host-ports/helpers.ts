import {
  parseAppIntent,
  type DesktopDebugHttpEndpointIntent,
  type DesktopOpenParams,
} from "@mistyberry/desktop-sdk";
import { VIEWPORT_PRESET_OPTIONS } from "./definitions/constants";
import type {
  DesktopHostPortExposure,
  DesktopHostPortItem,
  DesktopHostPortProtocol,
  DesktopHostPortsQuery,
  DesktopSudoStatus,
  HostPortsResolvedIntent,
  PortFilterState,
  PreviewPathValidationResult,
  PreviewViewportPreset,
  QuickPortParseResult,
  SemanticTone,
  ViewportPresetOption,
} from "./definitions/types";

export interface VxeSortDescriptor {
  field?: string | null;
  order?: string | null;
}

export interface VxeSortQueryInput {
  sort?: VxeSortDescriptor;
  sorts?: readonly VxeSortDescriptor[];
}

export function validateAndNormalizePreviewPath(
  rawPath: string | null | undefined,
): PreviewPathValidationResult {
  if (rawPath === null || rawPath === undefined) {
    return { ok: true, path: "/" };
  }
  const trimmed = rawPath.trim();
  if (!trimmed) {
    return { ok: true, path: "/" };
  }
  if (/[\0\r\n]/.test(trimmed)) {
    return { ok: false, reason: "预览路径不能包含换行或控制字符" };
  }
  if (trimmed.length > 1024) {
    return { ok: false, reason: "预览路径长度不能超过 1024 个字符" };
  }
  if (/^[a-zA-Z][a-zA-Z0-9+.-]*:/.test(trimmed)) {
    return { ok: false, reason: "预览路径必须是站内相对路径，不支持完整外部协议地址" };
  }
  const withLeadingSlash = trimmed.startsWith("/") ? trimmed : `/${trimmed}`;
  if (withLeadingSlash.startsWith("//")) {
    return { ok: false, reason: "预览路径必须以单斜杠 '/' 开头且禁止以 '//' 开头" };
  }
  return { ok: true, path: withLeadingSlash };
}

export function normalizePreviewTargetPath(rawPath: string | null | undefined): string {
  const validated = validateAndNormalizePreviewPath(rawPath);
  return validated.ok ? validated.path : "/";
}

export function parseQuickPortInput(rawInput: string | null | undefined): QuickPortParseResult {
  const trimmed = (rawInput ?? "").trim();
  if (!trimmed) {
    return { ok: false, reason: "请输入要预览的本地监听端口号（1–65535）" };
  }

  let candidate = trimmed;
  if (/^https?:\/\//i.test(candidate)) {
    try {
      const url = new URL(candidate);
      const host = url.hostname.toLowerCase();
      if (
        host !== "127.0.0.1" &&
        host !== "localhost" &&
        host !== "::1" &&
        host !== "[::1]" &&
        host !== "0.0.0.0"
      ) {
        return { ok: false, reason: "快速预览仅支持本机监听端口（localhost / 127.0.0.1）" };
      }
      if (!url.port) {
        return { ok: false, reason: "请在地址中显式指定本机端口号（如 3000 或 5173）" };
      }
      const pathAndQuery = `${url.pathname || "/"}${url.search}${url.hash}`;
      candidate = `${url.port}${pathAndQuery}`;
    } catch {
      return { ok: false, reason: "快速预览端口或本地地址格式无效" };
    }
  } else {
    candidate = candidate.replace(/^(?:localhost|127\.0\.0\.1|0\.0\.0\.0|\[::1\]):/i, "");
    if (candidate.startsWith(":")) {
      candidate = candidate.slice(1);
    }
  }

  const slashIndex = candidate.indexOf("/");
  const portSegment = (slashIndex >= 0 ? candidate.slice(0, slashIndex) : candidate).trim();
  const rawSubPath = slashIndex >= 0 ? candidate.slice(slashIndex) : "/";

  if (!/^\d+$/.test(portSegment)) {
    return { ok: false, reason: "端口号必须为 1–65535 之间的正整数" };
  }
  const port = Number(portSegment);
  if (!Number.isSafeInteger(port) || port < 1 || port > 65_535) {
    return { ok: false, reason: "端口号超出有效范围（1–65535）" };
  }

  const pathCheck = validateAndNormalizePreviewPath(rawSubPath);
  if (!pathCheck.ok) {
    return { ok: false, reason: pathCheck.reason };
  }

  return { ok: true, port, path: pathCheck.path };
}

export function resolveIncomingHostPortsIntent(
  params?: DesktopOpenParams | null,
): HostPortsResolvedIntent | null {
  const parsed = parseAppIntent(params);
  if (!parsed) return null;

  if (parsed.intent === "focus-port") {
    return {
      kind: "focus-port",
      ...(parsed.port === undefined ? {} : { port: parsed.port }),
      ...(parsed.pid === undefined ? {} : { pid: parsed.pid }),
    };
  }

  if (parsed.intent === "preview-port") {
    return {
      kind: "preview-port",
      port: parsed.port,
      path: normalizePreviewTargetPath(parsed.path),
    };
  }

  return null;
}

export function buildHostPortsQuery(filter: PortFilterState): DesktopHostPortsQuery | undefined {
  const query: DesktopHostPortsQuery = {};
  const trimmedSearch = filter.search.trim();
  if (trimmedSearch) {
    query.search = trimmedSearch;
  }
  if (filter.protocol !== "all") {
    query.protocol = filter.protocol;
  }
  if (filter.exposure !== "all") {
    query.exposure = filter.exposure;
  }
  if (filter.pid !== null && Number.isSafeInteger(filter.pid) && filter.pid > 0) {
    query.pid = filter.pid;
  }
  return Object.keys(query).length > 0 ? query : undefined;
}

export function hasActivePortFilters(filter: PortFilterState): boolean {
  return Boolean(
    filter.search.trim() ||
    filter.protocol !== "all" ||
    filter.exposure !== "all" ||
    filter.pid !== null,
  );
}

export function resolveViewportPresetMeta(preset: PreviewViewportPreset): ViewportPresetOption {
  return VIEWPORT_PRESET_OPTIONS.find((item) => item.key === preset) ?? VIEWPORT_PRESET_OPTIONS[0]!;
}

export function resolveViewportFrameStyle(preset: PreviewViewportPreset): Record<string, string> {
  const meta = resolveViewportPresetMeta(preset);
  if (meta.widthPx === null) {
    return { width: "100%", maxWidth: "100%" };
  }
  return {
    width: `${meta.widthPx}px`,
    maxWidth: "100%",
  };
}

export function classifyPortExposure(exposure: DesktopHostPortExposure): {
  label: string;
  tone: SemanticTone;
  description: string;
} {
  switch (exposure) {
    case "loopback":
      return {
        label: "仅本机回环",
        tone: "success",
        description: "仅绑定本机回环网卡（127.0.0.1 / ::1），外部网络无法直接访问",
      };
    case "private":
      return {
        label: "局域网·专网",
        tone: "info",
        description: "绑定内网或 VPN 专网网卡地址，同网段可达",
      };
    case "public":
      return {
        label: "全网卡公网",
        tone: "warning",
        description: "监听全网卡（0.0.0.0 / ::）或公网接口，请确认防火墙规则与认证策略",
      };
  }
}

export function isValidTcpPort(row: Pick<DesktopHostPortItem, "protocol" | "port">): boolean {
  return (
    row.protocol === "tcp" && Number.isSafeInteger(row.port) && row.port >= 1 && row.port <= 65_535
  );
}

export function buildDebugHttpEndpointBaseUrl(port: number): string {
  return `http://127.0.0.1:${port}`;
}

export function buildDebugHttpEndpointIntent(port: number): DesktopDebugHttpEndpointIntent {
  return {
    intent: "debug-http-endpoint",
    baseUrl: buildDebugHttpEndpointBaseUrl(port),
  };
}

export function classifyProtocolMeta(protocol: DesktopHostPortProtocol): {
  label: string;
  tone: SemanticTone;
} {
  return protocol === "tcp" ? { label: "TCP", tone: "accent" } : { label: "UDP", tone: "neutral" };
}

export function describePreviewDisabledReason(
  row: Pick<DesktopHostPortItem, "protocol" | "isMistyBerryPort" | "canPreviewPort">,
  canPreviewPermission: boolean,
): string {
  if (row.canPreviewPort) {
    return "签发 60 秒短期票据并在 :8082 独立跨源网关预览该端口";
  }
  if (!canPreviewPermission) {
    return "当前账号缺少本地端口预览权限 (host.ports/preview)";
  }
  if (row.isMistyBerryPort) {
    return "MistyBerry 自身核心服务端口受隔离保护，禁止通过 :8082 预览代理";
  }
  if (row.protocol !== "tcp") {
    return "仅 TCP 监听服务支持 HTTP Web 预览";
  }
  return "该端口当前不可开启 Web 预览";
}

export function describeTerminateDisabledReason(
  row: Pick<DesktopHostPortItem, "pid" | "isProtected" | "isMistyBerryPort" | "canTerminate">,
  canManagePermission: boolean,
): string {
  if (row.canTerminate) {
    return "向端口归属进程发送 SIGTERM 或 SIGKILL 终止信号";
  }
  if (!canManagePermission) {
    return "当前账号缺少终止端口进程权限 (host.ports/manage)";
  }
  if (row.isMistyBerryPort) {
    return "承载 MistyBerry 自身核心服务的进程受防自杀保护，禁止终止";
  }
  if (row.isProtected) {
    return "核心系统守护进程受保护黑名单限制，禁止终止";
  }
  if (row.pid === null) {
    return "未识别到归属进程 PID（需连接 mistyberry-host-agent 获取跨用户进程归属）";
  }
  return "当前端口归属进程不可终止";
}

const EXPOSURE_RANK: Record<DesktopHostPortExposure, number> = {
  public: 3,
  private: 2,
  loopback: 1,
};

export function sortHostPortItems(
  items: readonly DesktopHostPortItem[],
  sortInput: VxeSortQueryInput = {},
): DesktopHostPortItem[] {
  const descriptor = sortInput.sorts?.[0] ?? sortInput.sort;
  const field = descriptor?.field?.trim();
  const order = descriptor?.order?.trim().toLowerCase();
  if (!field || (order !== "asc" && order !== "desc")) {
    return [...items];
  }
  const factor = order === "desc" ? -1 : 1;
  return [...items].sort((left, right) => {
    let cmp = 0;
    switch (field) {
      case "port":
        cmp = left.port - right.port;
        break;
      case "protocol":
        cmp = left.protocol.localeCompare(right.protocol, undefined, { sensitivity: "base" });
        break;
      case "localAddress":
        cmp =
          EXPOSURE_RANK[left.exposure] - EXPOSURE_RANK[right.exposure] ||
          left.localAddress.localeCompare(right.localAddress, undefined, { sensitivity: "base" });
        break;
      case "processName":
        cmp =
          (left.processName ?? "").localeCompare(right.processName ?? "", undefined, {
            sensitivity: "base",
          }) || (left.pid ?? 0) - (right.pid ?? 0);
        break;
      case "username":
        cmp = (left.username ?? "").localeCompare(right.username ?? "", undefined, {
          sensitivity: "base",
        });
        break;
      default:
        cmp = left.port - right.port;
        break;
    }
    if (cmp !== 0) return cmp * factor;
    return left.port - right.port || left.key.localeCompare(right.key);
  });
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
  const code = (error as { code?: unknown }).code;
  return code === "USER_CANCELLED";
}

export function isSudoElevationRequiredError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  const record = error as { code?: unknown; status?: unknown; message?: unknown };
  const code = typeof record.code === "string" ? record.code.toLowerCase() : "";
  if (code === "sudo_elevation_required" || code === "sudo-elevation-required") {
    return true;
  }
  if (code === "sudo_not_permitted" || code === "sudo-not-permitted") {
    return false;
  }
  const message = typeof record.message === "string" ? record.message.toLowerCase() : "";
  if (
    record.status === 403 &&
    (message.includes("sudo_elevation_required") ||
      message.includes("sudo-elevation-required") ||
      message.includes("完成 sudo 提权") ||
      message.includes("需要 sudo 提权"))
  ) {
    return true;
  }
  return false;
}

export function errorMessage(error: unknown, fallback: string): string {
  if (error instanceof Error && error.message.trim()) return error.message;
  return fallback;
}

export interface TerminateAutoSudoOptions<T> {
  requestElevation: (reason: string) => Promise<DesktopSudoStatus>;
  onElevated?: (status: DesktopSudoStatus) => void;
  reason: string;
  operation: () => Promise<T>;
}

export async function executeTerminateWithAutoSudo<T>(
  options: TerminateAutoSudoOptions<T>,
): Promise<T> {
  try {
    return await options.operation();
  } catch (error) {
    if (isSudoElevationRequiredError(error)) {
      const status = await options.requestElevation(options.reason);
      options.onElevated?.(status);
      return await options.operation();
    }
    throw error;
  }
}
