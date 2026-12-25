import type {
  DesktopApiClearHistoryResult,
  DesktopApiCollection,
  DesktopApiDeleteResult,
  DesktopApiEnvironment,
  DesktopApiEnvironmentVariable,
  DesktopApiExportHttpResult,
  DesktopApiHeader,
  DesktopApiHistoryDetail,
  DesktopApiHistoryRequest,
  DesktopApiHistorySummary,
  DesktopApiKeyValue,
  DesktopApiRequest,
  DesktopApiSendResult,
  DesktopApiStreamMode,
  DesktopApiStreamTicket,
  DesktopApiWorkspace,
} from "@desktop/contracts";

const streamPathPrefix = "/api/dev-agent/api-client/stream";

function asRecord(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) {
    throw new Error("接口调试台响应格式无效");
  }
  return value as Record<string, unknown>;
}

function asString(value: unknown): string {
  if (typeof value !== "string") throw new Error("接口调试台响应字符串字段无效");
  return value;
}

function asNullableString(value: unknown): string | null {
  if (value === null || value === undefined) return null;
  return asString(value);
}

function asIdString(value: unknown): string {
  if (typeof value === "string" && value.length > 0) return value;
  if (typeof value === "number" && Number.isSafeInteger(value)) return String(value);
  throw new Error("接口调试台响应标识字段无效");
}

function asNullableIdString(value: unknown): string | null {
  if (value === null || value === undefined) return null;
  return asIdString(value);
}

function asNumber(value: unknown): number {
  if (typeof value === "number" && Number.isFinite(value)) return value;
  if (typeof value === "string" && /^-?\d+(?:\.\d+)?$/.test(value)) return Number(value);
  throw new Error("接口调试台响应数值字段无效");
}

function asNullableNumber(value: unknown): number | null {
  if (value === null || value === undefined) return null;
  return asNumber(value);
}

function asBool(value: unknown): boolean {
  if (typeof value !== "boolean") throw new Error("接口调试台响应布尔字段无效");
  return value;
}

function parseKeyValue(value: unknown): DesktopApiKeyValue {
  const r = asRecord(value);
  return {
    key: asString(r.key),
    value: r.value === undefined || r.value === null ? "" : asString(r.value),
    enabled: r.enabled === undefined ? true : asBool(r.enabled),
  };
}

function parseHeader(value: unknown): DesktopApiHeader {
  const r = asRecord(value);
  return {
    key: asString(r.key),
    value: r.value === undefined || r.value === null ? "" : asString(r.value),
  };
}

export function parseApiRequest(value: unknown): DesktopApiRequest {
  const r = asRecord(value);
  return {
    id: asIdString(r.id),
    collectionId: asIdString(r.collectionId),
    name: asString(r.name),
    method: asString(r.method).toUpperCase(),
    url: asString(r.url),
    queryParams: Array.isArray(r.queryParams) ? r.queryParams.map(parseKeyValue) : [],
    headers: Array.isArray(r.headers) ? r.headers.map(parseKeyValue) : [],
    bodyMode: typeof r.bodyMode === "string" && r.bodyMode ? r.bodyMode : "none",
    bodyText: asNullableString(r.bodyText),
    formFields: Array.isArray(r.formFields) ? r.formFields.map(parseKeyValue) : [],
    authType: typeof r.authType === "string" && r.authType ? r.authType : "none",
    authToken: asNullableString(r.authToken),
    authUsername: asNullableString(r.authUsername),
    authPassword: asNullableString(r.authPassword),
    authHeaderName: asNullableString(r.authHeaderName),
    followRedirects: r.followRedirects === undefined ? true : asBool(r.followRedirects),
    verifyTls: r.verifyTls === undefined ? true : asBool(r.verifyTls),
    timeoutSeconds: r.timeoutSeconds === undefined ? 30 : asNumber(r.timeoutSeconds),
    sortOrder: r.sortOrder === undefined ? 0 : asNumber(r.sortOrder),
    version: r.version === undefined || r.version === null ? 1 : asNumber(r.version),
  };
}

export function parseApiCollection(value: unknown): DesktopApiCollection {
  const r = asRecord(value);
  return {
    id: asIdString(r.id),
    name: asString(r.name),
    description: asNullableString(r.description),
    sortOrder: r.sortOrder === undefined ? 0 : asNumber(r.sortOrder),
    version: r.version === undefined || r.version === null ? 1 : asNumber(r.version),
    requests: Array.isArray(r.requests) ? r.requests.map(parseApiRequest) : [],
  };
}

function parseEnvironmentVariable(value: unknown): DesktopApiEnvironmentVariable {
  const r = asRecord(value);
  return {
    key: asString(r.key),
    value: asNullableString(r.value),
    secretReference: asNullableString(r.secretReference),
    enabled: r.enabled === undefined ? true : asBool(r.enabled),
  };
}

export function parseApiEnvironment(value: unknown): DesktopApiEnvironment {
  const r = asRecord(value);
  return {
    id: asIdString(r.id),
    name: asString(r.name),
    variables: Array.isArray(r.variables) ? r.variables.map(parseEnvironmentVariable) : [],
    version: r.version === undefined || r.version === null ? 1 : asNumber(r.version),
  };
}

function parseHistorySummary(value: unknown): DesktopApiHistorySummary {
  const r = asRecord(value);
  return {
    id: asIdString(r.id),
    method: asString(r.method).toUpperCase(),
    resolvedUrl: asString(r.resolvedUrl),
    statusCode: asNullableNumber(r.statusCode),
    durationMs: asNullableNumber(r.durationMs),
    responseSizeBytes: asNullableNumber(r.responseSizeBytes),
    occurredAt: asString(r.occurredAt),
  };
}

export function parseApiWorkspace(value: unknown): DesktopApiWorkspace {
  const r = asRecord(value);
  return {
    canExecute: r.canExecute === undefined ? false : asBool(r.canExecute),
    canManage: r.canManage === undefined ? false : asBool(r.canManage),
    secretReferences: Array.isArray(r.secretReferences) ? r.secretReferences.map(asString) : [],
    collections: Array.isArray(r.collections) ? r.collections.map(parseApiCollection) : [],
    environments: Array.isArray(r.environments) ? r.environments.map(parseApiEnvironment) : [],
    history: Array.isArray(r.history) ? r.history.map(parseHistorySummary) : [],
  };
}

export function parseApiDeleteResult(value: unknown): DesktopApiDeleteResult {
  if (value === undefined || value === null) return { deleted: true };
  const r = asRecord(value);
  return { deleted: r.deleted === undefined ? true : asBool(r.deleted) };
}

export function parseApiSendResult(value: unknown): DesktopApiSendResult {
  const r = asRecord(value);
  const timings =
    r.timings && typeof r.timings === "object" && !Array.isArray(r.timings)
      ? (r.timings as Record<string, unknown>)
      : {};
  return {
    historyId: asNullableIdString(r.historyId),
    resolvedUrl: asString(r.resolvedUrl),
    statusCode: asNumber(r.statusCode),
    reasonPhrase: asNullableString(r.reasonPhrase),
    httpVersion: asNullableString(r.httpVersion),
    contentType: asNullableString(r.contentType),
    sizeBytes: r.sizeBytes === undefined ? 0 : asNumber(r.sizeBytes),
    truncated: r.truncated === undefined ? false : asBool(r.truncated),
    isBinary: r.isBinary === undefined ? false : asBool(r.isBinary),
    bodyText: asNullableString(r.bodyText),
    bodyBase64: asNullableString(r.bodyBase64),
    headers: Array.isArray(r.headers) ? r.headers.map(parseHeader) : [],
    timings: {
      connectMs: asNullableNumber(timings.connectMs),
      ttfbMs: asNullableNumber(timings.ttfbMs),
      totalMs:
        timings.totalMs === undefined || timings.totalMs === null ? 0 : asNumber(timings.totalMs),
    },
    curlPreview:
      r.curlPreview === undefined || r.curlPreview === null ? "" : asString(r.curlPreview),
  };
}

function parseHistoryRequest(value: unknown): DesktopApiHistoryRequest {
  const r = asRecord(value);
  return {
    requestId: asNullableIdString(r.requestId),
    environmentId: asNullableIdString(r.environmentId),
    method: asString(r.method).toUpperCase(),
    url: asString(r.url),
    queryParams: Array.isArray(r.queryParams) ? r.queryParams.map(parseKeyValue) : [],
    headers: Array.isArray(r.headers) ? r.headers.map(parseKeyValue) : [],
    bodyMode: typeof r.bodyMode === "string" && r.bodyMode ? r.bodyMode : "none",
    bodyText: asNullableString(r.bodyText),
    formFields: Array.isArray(r.formFields) ? r.formFields.map(parseKeyValue) : [],
    authType: typeof r.authType === "string" && r.authType ? r.authType : "none",
    authToken: asNullableString(r.authToken),
    authUsername: asNullableString(r.authUsername),
    authPassword: asNullableString(r.authPassword),
    authHeaderName: asNullableString(r.authHeaderName),
    ...(typeof r.followRedirects === "boolean" ? { followRedirects: r.followRedirects } : {}),
    ...(typeof r.verifyTls === "boolean" ? { verifyTls: r.verifyTls } : {}),
    ...(r.timeoutSeconds !== undefined && r.timeoutSeconds !== null
      ? { timeoutSeconds: asNumber(r.timeoutSeconds) }
      : {}),
  };
}

export function parseApiHistoryDetail(value: unknown): DesktopApiHistoryDetail {
  const r = asRecord(value);
  return {
    id: asIdString(r.id),
    request: parseHistoryRequest(r.request),
    response:
      r.response === null || r.response === undefined ? null : parseApiSendResult(r.response),
    occurredAt: asString(r.occurredAt),
  };
}

export function parseApiClearHistoryResult(value: unknown): DesktopApiClearHistoryResult {
  if (value === undefined || value === null) return { cleared: true };
  const r = asRecord(value);
  return { cleared: r.cleared === undefined ? true : asBool(r.cleared) };
}

export function resolveApiStreamWebSocketUrl(rawWsPath: string, origin?: string): string {
  if (
    !rawWsPath.startsWith(`${streamPathPrefix}?`) ||
    rawWsPath.includes("..") ||
    /[\\\s\r\n]/.test(rawWsPath)
  ) {
    throw new Error("接口调试流式 WebSocket 票据路径无效");
  }
  const effectiveOrigin =
    origin ??
    (typeof window !== "undefined" && typeof window.location?.origin === "string"
      ? window.location.origin
      : "");
  if (!effectiveOrigin || effectiveOrigin === "null") {
    throw new Error("无法解析当前桌面主源以生成流式调试 WebSocket 地址");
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
  if (resolved.origin !== base.origin || resolved.pathname !== streamPathPrefix) {
    throw new Error("接口调试流式 WebSocket 票据路径越界");
  }
  if (!resolved.searchParams.get("ticket")) {
    throw new Error("接口调试流式 WebSocket 票据缺失");
  }
  resolved.protocol = base.protocol === "https:" ? "wss:" : "ws:";
  return resolved.href;
}

export function parseApiStreamTicket(value: unknown, origin?: string): DesktopApiStreamTicket {
  const r = asRecord(value);
  const rawWsPath = asString(r.wsPath);
  const wsUrl = resolveApiStreamWebSocketUrl(rawWsPath, origin);
  const rawMode = asString(r.mode).toLowerCase();
  if (rawMode !== "sse" && rawMode !== "websocket") {
    throw new Error(`未知的流式调试模式: ${rawMode}`);
  }
  return {
    ticket: asString(r.ticket),
    wsPath: rawWsPath,
    wsUrl,
    mode: rawMode as DesktopApiStreamMode,
    resolvedUrl: asString(r.resolvedUrl),
    expiresAt: asString(r.expiresAt),
  };
}

export function parseApiExportHttpResult(value: unknown): DesktopApiExportHttpResult {
  const r = asRecord(value);
  return {
    collectionId: asIdString(r.collectionId),
    content: asString(r.content),
    savedFilePath: asNullableString(r.savedFilePath),
  };
}
