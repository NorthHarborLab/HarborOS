import type { DesktopOpenParams } from "./index";

export interface DesktopOpenWorkspaceIntent {
  intent: "open-workspace";
  rootPath: string;
  filePath?: string;
  line?: number;
  column?: number;
}

export interface DesktopOpenLocalCwdIntent {
  intent: "open-local-cwd";
  cwd: string;
}

export interface DesktopOpenRemoteHostIntent {
  intent: "open-remote-host";
  hostId: string;
}

export interface DesktopOpenProjectPathIntent {
  intent: "open-project-path";
  rootPath: string;
}

export interface DesktopRevealPathIntent {
  intent: "reveal-path";
  path: string;
}

export interface DesktopFocusPortIntent {
  intent: "focus-port";
  port?: number;
  pid?: number;
}

export interface DesktopPreviewPortIntent {
  intent: "preview-port";
  port: number;
  path?: string;
}

export interface DesktopPrefillFirewallPortIntent {
  intent: "prefill-firewall-port";
  port: number;
  protocol: "tcp" | "udp";
}

export interface DesktopOpenSqliteFileIntent {
  intent: "open-sqlite-file";
  filePath: string;
}

export interface DesktopDebugHttpEndpointIntent {
  intent: "debug-http-endpoint";
  baseUrl: string;
}

/** Opens the remote files app, optionally preselecting a host and remote/local directories. */
export interface DesktopOpenRemoteFilesIntent {
  intent: "open-remote-files";
  hostId?: string;
  remotePath?: string;
  localPath?: string;
}

export interface DesktopOpenProxyPortIntent {
  intent: "open-proxy-port";
  upstreamPort: number;
  suggestedDomain?: string;
}
export interface DesktopOpenServiceLogsIntent {
  intent: "open-service-logs";
  unitName?: string;
  search?: string;
}
export type DesktopAppIntent =
  | DesktopOpenProxyPortIntent
  | DesktopOpenServiceLogsIntent
  | DesktopOpenWorkspaceIntent
  | DesktopOpenLocalCwdIntent
  | DesktopOpenRemoteHostIntent
  | DesktopOpenProjectPathIntent
  | DesktopRevealPathIntent
  | DesktopFocusPortIntent
  | DesktopPreviewPortIntent
  | DesktopPrefillFirewallPortIntent
  | DesktopOpenSqliteFileIntent
  | DesktopDebugHttpEndpointIntent
  | DesktopOpenRemoteFilesIntent;

export type DesktopAppIntentKind = DesktopAppIntent["intent"];

const MAX_PARAM_TEXT_LENGTH = 2048;

function invalidIntent(message: string): Error {
  return Object.assign(new Error(message), {
    code: "INVALID_ARGUMENT",
    status: 400,
  });
}

function encodeRequiredText(value: unknown, field: string): string {
  if (
    typeof value !== "string" ||
    !value.trim() ||
    value.length > MAX_PARAM_TEXT_LENGTH ||
    /[\0\r\n]/.test(value)
  ) {
    throw invalidIntent(`应用意图字段 ${field} 无效`);
  }
  return value.trim();
}

function encodeOptionalText(value: unknown, field: string): string | undefined {
  if (value === undefined) return undefined;
  return encodeRequiredText(value, field);
}

function encodePositiveInt(value: unknown, field: string, max = Number.MAX_SAFE_INTEGER): number {
  if (!Number.isSafeInteger(value) || (value as number) < 1 || (value as number) > max) {
    throw invalidIntent(`应用意图数值字段 ${field} 无效`);
  }
  return value as number;
}

function encodeOptionalPositiveInt(
  value: unknown,
  field: string,
  max = Number.MAX_SAFE_INTEGER,
): number | undefined {
  if (value === undefined) return undefined;
  return encodePositiveInt(value, field, max);
}

function parseRequiredText(value: unknown): string | null {
  if (
    typeof value !== "string" ||
    !value.trim() ||
    value.length > MAX_PARAM_TEXT_LENGTH ||
    /[\0\r\n]/.test(value)
  ) {
    return null;
  }
  return value.trim();
}

function parseOptionalText(value: unknown): { ok: true; value?: string } | { ok: false } {
  if (value === undefined || value === null || value === "") {
    return { ok: true };
  }
  const parsed = parseRequiredText(value);
  return parsed === null ? { ok: false } : { ok: true, value: parsed };
}

function parsePositiveInt(value: unknown, max = Number.MAX_SAFE_INTEGER): number | null {
  const num =
    typeof value === "number"
      ? value
      : typeof value === "string" && /^\d+$/.test(value)
        ? Number(value)
        : Number.NaN;
  if (!Number.isSafeInteger(num) || num < 1 || num > max) {
    return null;
  }
  return num;
}

function parseOptionalPositiveInt(
  value: unknown,
  max = Number.MAX_SAFE_INTEGER,
): { ok: true; value?: number } | { ok: false } {
  if (value === undefined || value === null) {
    return { ok: true };
  }
  const parsed = parsePositiveInt(value, max);
  return parsed === null ? { ok: false } : { ok: true, value: parsed };
}

export function encodeAppIntent(intent: DesktopAppIntent): DesktopOpenParams {
  if (!intent || typeof intent !== "object" || Array.isArray(intent)) {
    throw invalidIntent("应用意图必须是对象");
  }
  switch (intent.intent) {
    case "open-proxy-port": {
      const params: DesktopOpenParams = {
        intent: intent.intent,
        upstreamPort: encodePositiveInt(intent.upstreamPort, "upstreamPort", 65535),
      };
      const domain = encodeOptionalText(intent.suggestedDomain, "suggestedDomain");
      if (domain !== undefined) params.suggestedDomain = domain;
      return params;
    }
    case "open-service-logs": {
      const params: DesktopOpenParams = { intent: intent.intent };
      for (const key of ["unitName", "search"] as const) {
        const value = encodeOptionalText(intent[key], key);
        if (value !== undefined) params[key] = value;
      }
      return params;
    }
    case "open-workspace": {
      const params: DesktopOpenParams = {
        intent: "open-workspace",
        rootPath: encodeRequiredText(intent.rootPath, "rootPath"),
      };
      const filePath = encodeOptionalText(intent.filePath, "filePath");
      if (filePath !== undefined) params.filePath = filePath;
      const line = encodeOptionalPositiveInt(intent.line, "line", 10_000_000);
      if (line !== undefined) params.line = line;
      const column = encodeOptionalPositiveInt(intent.column, "column", 1_000_000);
      if (column !== undefined) params.column = column;
      return params;
    }
    case "open-local-cwd":
      return {
        intent: "open-local-cwd",
        cwd: encodeRequiredText(intent.cwd, "cwd"),
      };
    case "open-remote-host":
      return {
        intent: "open-remote-host",
        hostId: encodeRequiredText(intent.hostId, "hostId"),
      };
    case "open-project-path":
      return {
        intent: "open-project-path",
        rootPath: encodeRequiredText(intent.rootPath, "rootPath"),
      };
    case "reveal-path":
      return {
        intent: "reveal-path",
        path: encodeRequiredText(intent.path, "path"),
      };
    case "focus-port": {
      const params: DesktopOpenParams = { intent: "focus-port" };
      const port = encodeOptionalPositiveInt(intent.port, "port", 65_535);
      if (port !== undefined) params.port = port;
      const pid = encodeOptionalPositiveInt(intent.pid, "pid", 2_147_483_647);
      if (pid !== undefined) params.pid = pid;
      return params;
    }
    case "preview-port": {
      const params: DesktopOpenParams = {
        intent: "preview-port",
        port: encodePositiveInt(intent.port, "port", 65_535),
      };
      const path = encodeOptionalText(intent.path, "path");
      if (path !== undefined) params.path = path;
      return params;
    }
    case "prefill-firewall-port": {
      if (intent.protocol !== "tcp" && intent.protocol !== "udp") {
        throw invalidIntent("应用意图字段 protocol 无效");
      }
      return {
        intent: "prefill-firewall-port",
        port: encodePositiveInt(intent.port, "port", 65_535),
        protocol: intent.protocol,
      };
    }
    case "open-sqlite-file":
      return {
        intent: "open-sqlite-file",
        filePath: encodeRequiredText(intent.filePath, "filePath"),
      };
    case "debug-http-endpoint":
      return {
        intent: "debug-http-endpoint",
        baseUrl: encodeRequiredText(intent.baseUrl, "baseUrl"),
      };
    case "open-remote-files": {
      const params: DesktopOpenParams = { intent: "open-remote-files" };
      const hostId = encodeOptionalText(intent.hostId, "hostId");
      if (hostId !== undefined) params.hostId = hostId;
      const remotePath = encodeOptionalText(intent.remotePath, "remotePath");
      if (remotePath !== undefined) params.remotePath = remotePath;
      const localPath = encodeOptionalText(intent.localPath, "localPath");
      if (localPath !== undefined) params.localPath = localPath;
      return params;
    }
    default:
      throw invalidIntent("未知的跨应用意图类型");
  }
}

export function parseAppIntent(params?: DesktopOpenParams | null): DesktopAppIntent | null {
  if (!params || typeof params !== "object" || Array.isArray(params)) {
    return null;
  }
  const source = params as Record<string, unknown>;
  switch (source.intent) {
    case "open-proxy-port": {
      const upstreamPort = parsePositiveInt(source.upstreamPort, 65535);
      const domain = parseOptionalText(source.suggestedDomain);
      if (!upstreamPort || !domain.ok) return null;
      return {
        intent: source.intent,
        upstreamPort,
        ...(domain.value ? { suggestedDomain: domain.value } : {}),
      };
    }
    case "open-service-logs": {
      const unit = parseOptionalText(source.unitName),
        search = parseOptionalText(source.search);
      if (!unit.ok || !search.ok) return null;
      return {
        intent: source.intent,
        ...(unit.value ? { unitName: unit.value } : {}),
        ...(search.value ? { search: search.value } : {}),
      };
    }
    case "open-workspace": {
      const rootPath = parseRequiredText(source.rootPath);
      const filePath = parseOptionalText(source.filePath);
      const line = parseOptionalPositiveInt(source.line, 10_000_000);
      const column = parseOptionalPositiveInt(source.column, 1_000_000);
      if (!rootPath || !filePath.ok || !line.ok || !column.ok) return null;
      return {
        intent: "open-workspace",
        rootPath,
        ...(filePath.value === undefined ? {} : { filePath: filePath.value }),
        ...(line.value === undefined ? {} : { line: line.value }),
        ...(column.value === undefined ? {} : { column: column.value }),
      };
    }
    case "open-local-cwd": {
      const cwd = parseRequiredText(source.cwd);
      return cwd ? { intent: "open-local-cwd", cwd } : null;
    }
    case "open-remote-host": {
      const hostId = parseRequiredText(source.hostId);
      return hostId ? { intent: "open-remote-host", hostId } : null;
    }
    case "open-project-path": {
      const rootPath = parseRequiredText(source.rootPath);
      return rootPath ? { intent: "open-project-path", rootPath } : null;
    }
    case "reveal-path": {
      const path = parseRequiredText(source.path);
      return path ? { intent: "reveal-path", path } : null;
    }
    case "focus-port": {
      const port = parseOptionalPositiveInt(source.port, 65_535);
      const pid = parseOptionalPositiveInt(source.pid, 2_147_483_647);
      if (!port.ok || !pid.ok) return null;
      return {
        intent: "focus-port",
        ...(port.value === undefined ? {} : { port: port.value }),
        ...(pid.value === undefined ? {} : { pid: pid.value }),
      };
    }
    case "preview-port": {
      const port = parsePositiveInt(source.port, 65_535);
      const path = parseOptionalText(source.path);
      if (port === null || !path.ok) return null;
      return {
        intent: "preview-port",
        port,
        ...(path.value === undefined ? {} : { path: path.value }),
      };
    }
    case "prefill-firewall-port": {
      const port = parsePositiveInt(source.port, 65_535);
      const protocol = typeof source.protocol === "string" ? source.protocol.toLowerCase() : null;
      if (port === null || (protocol !== "tcp" && protocol !== "udp")) return null;
      return {
        intent: "prefill-firewall-port",
        port,
        protocol,
      };
    }
    case "open-sqlite-file": {
      const filePath = parseRequiredText(source.filePath);
      return filePath ? { intent: "open-sqlite-file", filePath } : null;
    }
    case "debug-http-endpoint": {
      const baseUrl = parseRequiredText(source.baseUrl);
      return baseUrl ? { intent: "debug-http-endpoint", baseUrl } : null;
    }
    case "open-remote-files": {
      const hostId = parseOptionalText(source.hostId);
      const remotePath = parseOptionalText(source.remotePath);
      const localPath = parseOptionalText(source.localPath);
      if (!hostId.ok || !remotePath.ok || !localPath.ok) return null;
      return {
        intent: "open-remote-files",
        ...(hostId.value === undefined ? {} : { hostId: hostId.value }),
        ...(remotePath.value === undefined ? {} : { remotePath: remotePath.value }),
        ...(localPath.value === undefined ? {} : { localPath: localPath.value }),
      };
    }
    default:
      return null;
  }
}
