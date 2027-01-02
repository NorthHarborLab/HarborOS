import { t } from "./locale";
import {
  formatUtcToDesktopTime,
  parseAppIntent,
  type DesktopOpenParams,
} from "@mistyberry/desktop-sdk";
import {
  DEFAULT_HTTP_URL,
  DEFAULT_SSE_URL,
  DEFAULT_TIMEOUT_SECONDS,
  DEFAULT_WS_URL,
  MAX_TIMEOUT_SECONDS,
  MIN_TIMEOUT_SECONDS,
} from "./definitions/constants";
import type {
  DesktopApiEnvironment,
  DesktopApiEnvironmentVariable,
  DesktopApiHistoryDetail,
  DesktopApiKeyValue,
  DesktopApiRequest,
  DesktopApiRequestDefinition,
  DesktopApiRequestInput,
  DesktopApiRequestUpdateInput,
  DesktopApiSendInput,
  DesktopApiSendResult,
  DesktopApiStreamClientMessage,
  DesktopApiStreamFrame,
  DesktopApiStreamMode,
  DesktopApiStreamTicketInput,
  HttpWorkspaceTab,
  IncomingDebugEndpointIntent,
  PlaceholderTokenOption,
  SemanticTone,
  StreamMessageFormat,
  StreamTimelineItem,
  StreamWorkspaceTab,
} from "./definitions/types";

const ENV_VAR_KEY_PATTERN = /^[A-Za-z_][A-Za-z0-9_.-]{0,127}$/;
const SUBPROTOCOL_TOKEN_PATTERN = /^[!#$%&'*+.^_`|~0-9A-Za-z-]{1,128}$/;
const PLACEHOLDER_SPLIT_PATTERN = /(\{\{[^{}]*\}\})/g;
const IMAGE_MIME_PATTERN =
  /^image\/(png|jpeg|jpg|gif|webp|svg\+xml|bmp|avif|x-icon|vnd\.microsoft\.icon)$/i;
const HTML_MIME_PATTERN = /^(text\/html|application\/xhtml\+xml)$/i;
const HTML_SNIFF_PATTERN = /^\s*(?:<!doctype\s+html\b|<html\b|<head\b|<body\b)/i;
const JSON_HIGHLIGHT_MAX_LENGTH = 200_000;
const JSON_TOKEN_PATTERN =
  /(\{\{[^{}]*\}\})|("(?:\\u[a-fA-F0-9]{4}|\\[^u]|[^\\"])*")(\s*:)?|\b(true|false)\b|\b(null)\b|(-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)|([{}[\],:])/g;

export type JsonHighlightKind =
  | "plain"
  | "key"
  | "string"
  | "number"
  | "boolean"
  | "null"
  | "punctuation"
  | "placeholder";

export interface JsonHighlightToken {
  kind: JsonHighlightKind;
  text: string;
}

export function stripSingleLineControlChars(value: string): string {
  return value.replace(/[\0\r\n]+/g, " ");
}

export function sanitizeKeyValueRows(rows: readonly DesktopApiKeyValue[]): DesktopApiKeyValue[] {
  const result: DesktopApiKeyValue[] = [];
  for (const row of rows) {
    const key = stripSingleLineControlChars(row.key).trim();
    const value = stripSingleLineControlChars(row.value);
    if (!key && !value.trim()) {
      continue;
    }
    result.push({
      key,
      value,
      enabled: Boolean(row.enabled),
    });
  }
  return result;
}

export function safeDecodeQuerySegment(segment: string): string {
  const normalized = segment.replace(/\+/g, " ");
  try {
    return decodeURIComponent(normalized);
  } catch {
    return normalized;
  }
}

export function encodeQuerySegmentPreservingPlaceholders(text: string): string {
  return text
    .split(PLACEHOLDER_SPLIT_PATTERN)
    .map((part, index) => (index % 2 === 1 ? part : encodeURIComponent(part)))
    .join("");
}

export function parseQueryParamsFromUrl(
  rawUrl: string,
  existingParams: readonly DesktopApiKeyValue[] = [],
): DesktopApiKeyValue[] {
  const preservedDisabled = existingParams.filter(
    (item) => !item.enabled && (item.key.trim() !== "" || item.value.trim() !== ""),
  );
  const hashIndex = rawUrl.indexOf("#");
  const withoutHash = hashIndex >= 0 ? rawUrl.slice(0, hashIndex) : rawUrl;
  const queryIndex = withoutHash.indexOf("?");
  if (queryIndex < 0) {
    return preservedDisabled.map((item) => ({ ...item }));
  }

  const queryString = withoutHash.slice(queryIndex + 1);
  if (!queryString) {
    return preservedDisabled.map((item) => ({ ...item }));
  }

  const parsed: DesktopApiKeyValue[] = [];
  for (const rawPair of queryString.split("&")) {
    if (rawPair === "") continue;
    const eqIndex = rawPair.indexOf("=");
    const rawKey = eqIndex >= 0 ? rawPair.slice(0, eqIndex) : rawPair;
    const rawVal = eqIndex >= 0 ? rawPair.slice(eqIndex + 1) : "";
    parsed.push({
      key: safeDecodeQuerySegment(rawKey),
      value: safeDecodeQuerySegment(rawVal),
      enabled: true,
    });
  }

  return [...parsed, ...preservedDisabled.map((item) => ({ ...item }))];
}

export function buildUrlWithQueryParams(
  rawUrl: string,
  queryParams: readonly DesktopApiKeyValue[],
): string {
  const hashIndex = rawUrl.indexOf("#");
  const hashSuffix = hashIndex >= 0 ? rawUrl.slice(hashIndex) : "";
  const withoutHash = hashIndex >= 0 ? rawUrl.slice(0, hashIndex) : rawUrl;
  const queryIndex = withoutHash.indexOf("?");
  const basePath = queryIndex >= 0 ? withoutHash.slice(0, queryIndex) : withoutHash;

  const activeSegments: string[] = [];
  for (const item of queryParams) {
    if (!item.enabled) continue;
    const cleanKey = stripSingleLineControlChars(item.key).trim();
    const cleanVal = stripSingleLineControlChars(item.value);
    if (!cleanKey && !cleanVal) continue;
    const encodedKey = encodeQuerySegmentPreservingPlaceholders(cleanKey);
    const encodedVal = encodeQuerySegmentPreservingPlaceholders(cleanVal);
    activeSegments.push(cleanVal === "" && !cleanKey ? "" : `${encodedKey}=${encodedVal}`);
  }

  const filtered = activeSegments.filter(Boolean);
  if (filtered.length === 0) {
    return `${basePath}${hashSuffix}`;
  }
  return `${basePath}?${filtered.join("&")}${hashSuffix}`;
}

export function formatEnvPlaceholder(variableKey: string): string {
  return `{{${variableKey.trim()}}}`;
}

export function formatSecretPlaceholder(secretReference: string): string {
  const trimmed = secretReference.trim();
  if (trimmed.startsWith("{{") && trimmed.endsWith("}}")) {
    return trimmed;
  }
  const normalizedPath = trimmed.replace(/^\/+|\/+$/g, "");
  return `{{secret:${normalizedPath}}}`;
}

export function insertPlaceholderAtCursor(
  current: string,
  placeholder: string,
  selectionStart?: number | null,
  selectionEnd?: number | null,
): { nextValue: string; nextCursor: number } {
  const len = current.length;
  const start =
    typeof selectionStart === "number" && Number.isFinite(selectionStart)
      ? Math.max(0, Math.min(len, selectionStart))
      : len;
  const end =
    typeof selectionEnd === "number" && Number.isFinite(selectionEnd)
      ? Math.max(start, Math.min(len, selectionEnd))
      : start;
  const nextValue = `${current.slice(0, start)}${placeholder}${current.slice(end)}`;
  return {
    nextValue,
    nextCursor: start + placeholder.length,
  };
}

export function buildPlaceholderOptions(
  environment: DesktopApiEnvironment | null | undefined,
  secretReferences: readonly string[],
): PlaceholderTokenOption[] {
  const options: PlaceholderTokenOption[] = [];

  if (environment) {
    for (const variable of environment.variables) {
      if (!variable.enabled || !variable.key.trim()) continue;
      const token = formatEnvPlaceholder(variable.key);
      options.push({
        token,
        label: token,
        kind: "env",
        detail: variable.secretReference
          ? t("环境变量 ({0}) -> 绑定密钥 {1}", environment.name, variable.secretReference)
          : t("环境变量 ({0})", environment.name),
      });
    }
  }

  for (const secretRef of secretReferences) {
    const clean = secretRef.trim();
    if (!clean) continue;
    const token = formatSecretPlaceholder(clean);
    options.push({
      token,
      label: token,
      kind: "secret",
      detail: t("密钥库内联引用 ({0})", clean),
    });
  }

  return options;
}

export function resolveIncomingApiClientIntent(
  params?: DesktopOpenParams | null,
): IncomingDebugEndpointIntent | null {
  const parsed = parseAppIntent(params);
  if (!parsed || parsed.intent !== "debug-http-endpoint") {
    return null;
  }
  return {
    kind: "debug-http-endpoint",
    baseUrl: parsed.baseUrl,
  };
}

export function deriveShortEndpointTitle(url: string, method = "GET"): string {
  const trimmed = url.trim();
  if (!trimmed) return t("{0} 请求", method.toUpperCase());
  const withoutQuery = trimmed.split(/[?#]/, 1)[0] ?? trimmed;
  const schemeRemoved = withoutQuery.replace(/^[a-zA-Z][a-zA-Z0-9+.-]*:\/\//, "");
  const slashIdx = schemeRemoved.indexOf("/");
  if (slashIdx >= 0) {
    const pathPart = schemeRemoved.slice(slashIdx);
    if (pathPart && pathPart !== "/") {
      return pathPart.length > 28 ? `${pathPart.slice(0, 27)}…` : pathPart;
    }
  }
  return schemeRemoved.length > 28 ? `${schemeRemoved.slice(0, 27)}…` : schemeRemoved;
}

export function clampTimeoutSeconds(value: number): number {
  if (!Number.isFinite(value)) return DEFAULT_TIMEOUT_SECONDS;
  return Math.max(MIN_TIMEOUT_SECONDS, Math.min(MAX_TIMEOUT_SECONDS, Math.round(value)));
}

export function createBlankHttpTab(
  id: string,
  overrides: Partial<HttpWorkspaceTab> = {},
): HttpWorkspaceTab {
  const initialUrl = overrides.url ?? DEFAULT_HTTP_URL;
  const initialMethod = (overrides.method ?? "GET").toUpperCase();
  const initialQueryParams = overrides.queryParams ?? parseQueryParamsFromUrl(initialUrl);
  return {
    kind: "http",
    id,
    title: overrides.title ?? deriveShortEndpointTitle(initialUrl, initialMethod),
    savedRequestId: null,
    savedCollectionId: null,
    savedSortOrder: 0,
    savedVersion: null,
    dirty: false,
    method: initialMethod,
    url: initialUrl,
    queryParams: initialQueryParams,
    headers: [{ key: "Accept", value: "application/json", enabled: true }],
    bodyMode: "none",
    bodyText: "",
    formFields: [],
    authType: "none",
    authToken: "",
    authUsername: "",
    authPassword: "",
    authHeaderName: "X-API-Key",
    followRedirects: true,
    verifyTls: true,
    timeoutSeconds: DEFAULT_TIMEOUT_SECONDS,
    activeSubTab: "query",
    responseViewTab: "pretty",
    sending: false,
    response: null,
    lastError: null,
    ...overrides,
  };
}

export function createHttpTabFromEndpoint(baseUrl: string, id: string): HttpWorkspaceTab {
  const cleanUrl = stripSingleLineControlChars(baseUrl).trim();
  return createBlankHttpTab(id, {
    method: "GET",
    url: cleanUrl,
    title: deriveShortEndpointTitle(cleanUrl, "GET"),
    queryParams: parseQueryParamsFromUrl(cleanUrl),
  });
}

export function createHttpTabFromSavedRequest(
  request: DesktopApiRequest,
  id: string,
): HttpWorkspaceTab {
  const syncedQuery =
    request.queryParams.length > 0
      ? request.queryParams.map((item) => ({ ...item }))
      : parseQueryParamsFromUrl(request.url);
  const syncedUrl =
    request.queryParams.length > 0
      ? buildUrlWithQueryParams(request.url, request.queryParams)
      : request.url;

  return createBlankHttpTab(id, {
    title: request.name,
    savedRequestId: request.id,
    savedCollectionId: request.collectionId,
    savedSortOrder: request.sortOrder,
    savedVersion: request.version,
    dirty: false,
    method: request.method.toUpperCase(),
    url: syncedUrl,
    queryParams: syncedQuery,
    headers: request.headers.map((item) => ({ ...item })),
    bodyMode: request.bodyMode || "none",
    bodyText: request.bodyText ?? "",
    formFields: request.formFields.map((item) => ({ ...item })),
    authType: request.authType || "none",
    authToken: request.authToken ?? "",
    authUsername: request.authUsername ?? "",
    authPassword: request.authPassword ?? "",
    authHeaderName: request.authHeaderName || "X-API-Key",
    followRedirects: request.followRedirects,
    verifyTls: request.verifyTls,
    timeoutSeconds: clampTimeoutSeconds(request.timeoutSeconds),
  });
}

export function createHttpTabFromHistoryDetail(
  detail: DesktopApiHistoryDetail,
  id: string,
): HttpWorkspaceTab {
  const req = detail.request;
  const method = (req.method || "GET").toUpperCase();
  const queryParams =
    req.queryParams && req.queryParams.length > 0
      ? req.queryParams.map((item) => ({ ...item }))
      : parseQueryParamsFromUrl(req.url);
  const response = detail.response;
  const hasImage = resolveImageDataUri(response) !== null;

  return createBlankHttpTab(id, {
    title: t("历史 · {0}", deriveShortEndpointTitle(req.url, method)),
    method,
    url: req.url,
    queryParams,
    headers: (req.headers ?? []).map((item) => ({ ...item })),
    bodyMode: req.bodyMode || "none",
    bodyText: req.bodyText ?? "",
    formFields: (req.formFields ?? []).map((item) => ({ ...item })),
    authType: req.authType || "none",
    authToken: req.authToken ?? "",
    authUsername: req.authUsername ?? "",
    authPassword: req.authPassword ?? "",
    authHeaderName: req.authHeaderName || "X-API-Key",
    followRedirects: req.followRedirects ?? true,
    verifyTls: req.verifyTls ?? true,
    timeoutSeconds: clampTimeoutSeconds(req.timeoutSeconds ?? DEFAULT_TIMEOUT_SECONDS),
    response,
    responseViewTab: hasImage ? "preview" : "pretty",
  });
}

export function createBlankStreamTab(
  id: string,
  streamMode: DesktopApiStreamMode = "sse",
  customUrl?: string,
): StreamWorkspaceTab {
  const url = customUrl ?? (streamMode === "websocket" ? DEFAULT_WS_URL : DEFAULT_SSE_URL);
  return {
    kind: "stream",
    id,
    title: `${streamMode === "websocket" ? "WS" : "SSE"} · ${deriveShortEndpointTitle(url, streamMode)}`,
    streamMode,
    url,
    headers: [],
    subprotocolsText: "",
    verifyTls: true,
    connectionState: "disconnected",
    resolvedUrl: null,
    frames: [],
    messageDraft: "",
    messageFormat: "json",
    lastError: null,
  };
}

export function buildRequestDefinitionFromTab(tab: HttpWorkspaceTab): DesktopApiRequestDefinition {
  const cleanUrl = stripSingleLineControlChars(tab.url).trim();
  const queryParams =
    tab.queryParams.length > 0
      ? sanitizeKeyValueRows(tab.queryParams)
      : sanitizeKeyValueRows(parseQueryParamsFromUrl(cleanUrl));
  const baseUrlWithoutDuplicateQuery = cleanUrl.replace(/\?[^#]*/, "");

  return {
    method: tab.method.trim().toUpperCase(),
    url: queryParams.length > 0 ? baseUrlWithoutDuplicateQuery : cleanUrl,
    queryParams,
    headers: sanitizeKeyValueRows(tab.headers),
    bodyMode: tab.bodyMode || "none",
    bodyText:
      tab.bodyMode === "none" || tab.bodyMode === "form-urlencoded" || tab.bodyMode === "multipart"
        ? null
        : tab.bodyText,
    formFields: sanitizeKeyValueRows(tab.formFields),
    authType: tab.authType || "none",
    authToken:
      tab.authType === "bearer" || tab.authType === "api-key"
        ? stripSingleLineControlChars(tab.authToken).trim() || null
        : null,
    authUsername:
      tab.authType === "basic"
        ? stripSingleLineControlChars(tab.authUsername).trim() || null
        : null,
    authPassword:
      tab.authType === "basic" ? stripSingleLineControlChars(tab.authPassword) || null : null,
    authHeaderName:
      tab.authType === "api-key"
        ? stripSingleLineControlChars(tab.authHeaderName).trim() || "X-API-Key"
        : null,
    followRedirects: Boolean(tab.followRedirects),
    verifyTls: Boolean(tab.verifyTls),
    timeoutSeconds: clampTimeoutSeconds(tab.timeoutSeconds),
  };
}

export function buildSendInputFromTab(
  tab: HttpWorkspaceTab,
  environmentId: string | null,
): DesktopApiSendInput {
  return {
    ...buildRequestDefinitionFromTab(tab),
    requestId: tab.savedRequestId || null,
    environmentId: environmentId || null,
  };
}

export function buildRequestCreateInputFromTab(
  tab: HttpWorkspaceTab,
  collectionId: string,
  name: string,
  sortOrder = 0,
): DesktopApiRequestInput {
  return {
    ...buildRequestDefinitionFromTab(tab),
    collectionId,
    name: stripSingleLineControlChars(name).trim(),
    sortOrder: Math.max(0, Math.round(sortOrder)),
  };
}

export function buildRequestUpdateInputFromTab(
  tab: HttpWorkspaceTab,
  collectionId: string,
  name: string,
  version: number,
  sortOrder = 0,
): DesktopApiRequestUpdateInput {
  return {
    ...buildRequestCreateInputFromTab(tab, collectionId, name, sortOrder),
    version,
  };
}

export function parseSubprotocolsInput(
  raw: string,
): { ok: true; subprotocols: string[] } | { ok: false; error: string } {
  const trimmed = raw.trim();
  if (!trimmed) {
    return { ok: true, subprotocols: [] };
  }
  const tokens = trimmed
    .split(",")
    .map((item) => item.trim())
    .filter(Boolean);
  if (tokens.length > 16) {
    return { ok: false, error: t("WebSocket 子协议数量不能超过 16 个") };
  }
  const invalidToken = tokens.find((token) => !SUBPROTOCOL_TOKEN_PATTERN.test(token));
  if (invalidToken) {
    return { ok: false, error: t("WebSocket 子协议名称不合法: {0}", invalidToken) };
  }
  return { ok: true, subprotocols: tokens };
}

export function buildStreamTicketInputFromTab(
  tab: StreamWorkspaceTab,
  environmentId: string | null,
): { ok: true; input: DesktopApiStreamTicketInput } | { ok: false; error: string } {
  const cleanUrl = stripSingleLineControlChars(tab.url).trim();
  if (!cleanUrl) {
    return { ok: false, error: t("请输入流式调试目标地址") };
  }
  const subResult =
    tab.streamMode === "websocket"
      ? parseSubprotocolsInput(tab.subprotocolsText)
      : { ok: true as const, subprotocols: [] };
  if (!subResult.ok) {
    return subResult;
  }
  const input: DesktopApiStreamTicketInput = {
    mode: tab.streamMode,
    environmentId: environmentId || null,
    url: cleanUrl,
    headers: sanitizeKeyValueRows(tab.headers),
    verifyTls: Boolean(tab.verifyTls),
  };
  if (subResult.subprotocols.length > 0) {
    input.subprotocols = subResult.subprotocols;
  }
  return { ok: true, input };
}

export function formatAndValidateJson(
  raw: string,
): { ok: true; formatted: string } | { ok: false; error: string } {
  const trimmed = raw.trim();
  if (!trimmed) {
    return { ok: false, error: t("JSON 内容为空") };
  }
  try {
    const parsed: unknown = JSON.parse(trimmed);
    return {
      ok: true,
      formatted: JSON.stringify(parsed, null, 2),
    };
  } catch (error) {
    return {
      ok: false,
      error: error instanceof Error ? t("JSON 语法无效: {0}", error.message) : t("JSON 语法无效"),
    };
  }
}

export function minifyAndValidateJson(
  raw: string,
): { ok: true; minified: string } | { ok: false; error: string } {
  const trimmed = raw.trim();
  if (!trimmed) {
    return { ok: false, error: t("JSON 内容为空") };
  }
  try {
    const parsed: unknown = JSON.parse(trimmed);
    return {
      ok: true,
      minified: JSON.stringify(parsed),
    };
  } catch (error) {
    return {
      ok: false,
      error: error instanceof Error ? t("JSON 语法无效: {0}", error.message) : t("JSON 语法无效"),
    };
  }
}

export function tokenizeJsonForHighlight(text: string): JsonHighlightToken[] {
  if (!text) return [];
  if (text.length > JSON_HIGHLIGHT_MAX_LENGTH) {
    return [{ kind: "plain", text }];
  }

  const tokens: JsonHighlightToken[] = [];
  const pushToken = (kind: JsonHighlightKind, value: string): void => {
    if (!value) return;
    const prev = tokens[tokens.length - 1];
    if (prev && prev.kind === kind) {
      prev.text += value;
    } else {
      tokens.push({ kind, text: value });
    }
  };

  JSON_TOKEN_PATTERN.lastIndex = 0;
  let lastIndex = 0;
  let match: RegExpExecArray | null = JSON_TOKEN_PATTERN.exec(text);

  while (match !== null) {
    if (match.index > lastIndex) {
      pushToken("plain", text.slice(lastIndex, match.index));
    }

    const [
      fullMatch,
      placeholderMatch,
      stringMatch,
      colonSuffix,
      booleanMatch,
      nullMatch,
      numberMatch,
      punctMatch,
    ] = match;

    if (placeholderMatch) {
      pushToken("placeholder", placeholderMatch);
    } else if (stringMatch) {
      if (colonSuffix) {
        pushToken("key", stringMatch);
        const ws = colonSuffix.slice(0, -1);
        if (ws) pushToken("plain", ws);
        pushToken("punctuation", ":");
      } else {
        pushToken("string", stringMatch);
      }
    } else if (booleanMatch) {
      pushToken("boolean", booleanMatch);
    } else if (nullMatch) {
      pushToken("null", nullMatch);
    } else if (numberMatch) {
      pushToken("number", numberMatch);
    } else if (punctMatch) {
      pushToken("punctuation", punctMatch);
    } else {
      pushToken("plain", fullMatch);
    }

    lastIndex = JSON_TOKEN_PATTERN.lastIndex;
    match = JSON_TOKEN_PATTERN.exec(text);
  }

  if (lastIndex < text.length) {
    pushToken("plain", text.slice(lastIndex));
  }

  return tokens;
}

export function classifyHttpMethodTone(method: string): SemanticTone {
  switch (method.trim().toUpperCase()) {
    case "GET":
      return "info";
    case "POST":
      return "success";
    case "PUT":
    case "PATCH":
      return "warning";
    case "DELETE":
      return "danger";
    case "HEAD":
    case "OPTIONS":
      return "neutral";
    default:
      return "accent";
  }
}

export function classifyHttpStatus(statusCode: number | null | undefined): {
  category: "2xx" | "3xx" | "4xx" | "5xx" | "unknown";
  tone: SemanticTone;
  label: string;
} {
  if (typeof statusCode !== "number" || !Number.isFinite(statusCode) || statusCode <= 0) {
    return { category: "unknown", tone: "neutral", label: t("未响应") };
  }
  if (statusCode >= 200 && statusCode < 300) {
    return { category: "2xx", tone: "success", label: `${statusCode}` };
  }
  if (statusCode >= 300 && statusCode < 400) {
    return { category: "3xx", tone: "info", label: `${statusCode}` };
  }
  if (statusCode >= 400 && statusCode < 500) {
    return { category: "4xx", tone: "warning", label: `${statusCode}` };
  }
  if (statusCode >= 500) {
    return { category: "5xx", tone: "danger", label: `${statusCode}` };
  }
  return { category: "unknown", tone: "neutral", label: `${statusCode}` };
}

export function formatBytes(bytes: number | null | undefined): string {
  if (typeof bytes !== "number" || !Number.isFinite(bytes) || bytes < 0) {
    return "—";
  }
  if (bytes < 1024) {
    return `${bytes} B`;
  }
  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(1)} KB`;
  }
  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
}

export function formatDurationMs(ms: number | null | undefined): string {
  if (typeof ms !== "number" || !Number.isFinite(ms) || ms < 0) {
    return "—";
  }
  return `${Math.round(ms)} ms`;
}

export function formatClockTime(isoTimestamp: string): string {
  return formatUtcToDesktopTime(isoTimestamp, { includeMilliseconds: true });
}

export function extractBaseMimeType(contentType: string | null | undefined): string {
  if (!contentType) return "";
  return (contentType.split(";", 1)[0] ?? "").trim().toLowerCase();
}

function sniffImageMimeFromBase64(cleanBase64: string): string | null {
  if (cleanBase64.startsWith("iVBORw0KGgo")) return "image/png";
  if (cleanBase64.startsWith("/9j/")) return "image/jpeg";
  if (cleanBase64.startsWith("R0lGOD")) return "image/gif";
  if (cleanBase64.startsWith("UklGR")) return "image/webp";
  if (cleanBase64.startsWith("Qk")) return "image/bmp";
  if (cleanBase64.startsWith("AAABAA")) return "image/x-icon";
  return null;
}

export function resolveImageDataUri(
  response:
    | (Pick<DesktopApiSendResult, "isBinary" | "contentType" | "bodyBase64"> & {
        bodyText?: string | null;
      })
    | null
    | undefined,
): string | null {
  if (!response) {
    return null;
  }
  const mime = extractBaseMimeType(response.contentType);

  if (response.bodyBase64) {
    const cleanBase64 = response.bodyBase64.trim();
    if (!cleanBase64) {
      return null;
    }
    if (IMAGE_MIME_PATTERN.test(mime)) {
      return `data:${mime};base64,${cleanBase64}`;
    }
    if (!mime || mime === "application/octet-stream") {
      const sniffed = sniffImageMimeFromBase64(cleanBase64);
      if (sniffed) {
        return `data:${sniffed};base64,${cleanBase64}`;
      }
    }
  }

  if (
    mime === "image/svg+xml" &&
    typeof response.bodyText === "string" &&
    response.bodyText.trim() !== "" &&
    response.bodyText.trim() !== "••••"
  ) {
    return `data:image/svg+xml;charset=utf-8,${encodeURIComponent(response.bodyText)}`;
  }

  return null;
}

export function resolveHtmlPreviewDocument(
  response: Pick<DesktopApiSendResult, "isBinary" | "contentType" | "bodyText"> | null | undefined,
): string | null {
  if (!response || response.isBinary || typeof response.bodyText !== "string") {
    return null;
  }
  const trimmed = response.bodyText.trim();
  if (!trimmed || trimmed === "••••") {
    return null;
  }
  const mime = extractBaseMimeType(response.contentType);
  if (HTML_MIME_PATTERN.test(mime) || HTML_SNIFF_PATTERN.test(trimmed)) {
    return response.bodyText;
  }
  return null;
}

export function isJsonResponse(
  response: Pick<DesktopApiSendResult, "bodyText" | "contentType"> | null | undefined,
): boolean {
  if (!response || typeof response.bodyText !== "string") {
    return false;
  }
  const trimmed = response.bodyText.trim();
  if (!trimmed || trimmed === "••••") {
    return false;
  }
  const mime = extractBaseMimeType(response.contentType);
  if (mime.includes("json")) {
    return true;
  }
  if (trimmed.startsWith("{") || trimmed.startsWith("[")) {
    try {
      JSON.parse(trimmed);
      return true;
    } catch {
      return false;
    }
  }
  return false;
}

export function formatResponseBody(
  response:
    | Pick<DesktopApiSendResult, "bodyText" | "contentType" | "isBinary" | "sizeBytes">
    | null
    | undefined,
  pretty: boolean,
): string {
  if (!response) return "";
  if (typeof response.bodyText === "string") {
    if (!pretty) {
      return response.bodyText;
    }
    const mime = extractBaseMimeType(response.contentType);
    const trimmed = response.bodyText.trim();
    const looksLikeJson =
      mime.includes("json") || trimmed.startsWith("{") || trimmed.startsWith("[");
    if (looksLikeJson && trimmed.length > 0) {
      try {
        return JSON.stringify(JSON.parse(trimmed), null, 2);
      } catch {
        return response.bodyText;
      }
    }
    return response.bodyText;
  }
  if (response.isBinary) {
    const mimeNote = response.contentType ? ` (${response.contentType})` : "";
    return t("[二进制响应体 · {0}{1}]", formatBytes(response.sizeBytes), mimeNote);
  }
  return "";
}

export function parseStreamServerFrame(rawMessage: string): DesktopApiStreamFrame | null {
  if (!rawMessage || typeof rawMessage !== "string") return null;
  try {
    const parsed = JSON.parse(rawMessage) as Record<string, unknown>;
    const type = parsed.type;
    if (
      type !== "connected" &&
      type !== "sse-event" &&
      type !== "ws-message" &&
      type !== "error" &&
      type !== "closed"
    ) {
      return null;
    }
    const frame: DesktopApiStreamFrame = {
      type,
      timestamp:
        typeof parsed.timestamp === "string" && parsed.timestamp
          ? parsed.timestamp
          : new Date().toISOString(),
    };
    if (typeof parsed.eventName === "string") frame.eventName = parsed.eventName;
    if (typeof parsed.eventId === "string") frame.eventId = parsed.eventId;
    if (typeof parsed.data === "string") frame.data = parsed.data;
    if (typeof parsed.isBinary === "boolean") frame.isBinary = parsed.isBinary;
    if (typeof parsed.statusCode === "number") frame.statusCode = parsed.statusCode;
    return frame;
  } catch {
    return null;
  }
}

export function formatStreamServerFrame(
  frame: DesktopApiStreamFrame,
  id: string,
): StreamTimelineItem {
  switch (frame.type) {
    case "connected":
      return {
        id,
        direction: "server",
        frameType: "connected",
        timestamp: frame.timestamp,
        statusCode: frame.statusCode,
        data: frame.data,
        badgeLabel: frame.statusCode ? t("已连接 ({0})", frame.statusCode) : t("已连接"),
        tone: "success",
      };
    case "sse-event":
      return {
        id,
        direction: "server",
        frameType: "sse-event",
        timestamp: frame.timestamp,
        eventName: frame.eventName,
        eventId: frame.eventId,
        data: frame.data,
        badgeLabel: frame.eventName ? `SSE · ${frame.eventName}` : t("SSE 事件"),
        tone: "info",
      };
    case "ws-message":
      return {
        id,
        direction: "server",
        frameType: "ws-message",
        timestamp: frame.timestamp,
        data: frame.data,
        isBinary: frame.isBinary,
        badgeLabel: frame.isBinary ? t("WS 接收 (二进制)") : t("WS 接收"),
        tone: "accent",
      };
    case "error":
      return {
        id,
        direction: "server",
        frameType: "error",
        timestamp: frame.timestamp,
        statusCode: frame.statusCode,
        data: frame.data,
        badgeLabel: frame.statusCode ? t("错误 ({0})", frame.statusCode) : t("错误"),
        tone: "danger",
      };
    case "closed":
      return {
        id,
        direction: "server",
        frameType: "closed",
        timestamp: frame.timestamp,
        statusCode: frame.statusCode,
        data: frame.data,
        badgeLabel: t("连接已关闭"),
        tone: "neutral",
      };
  }
}

export function createClientStreamTimelineItem(
  data: string,
  id: string,
  timestamp = new Date().toISOString(),
): StreamTimelineItem {
  return {
    id,
    direction: "client",
    frameType: "client-send",
    timestamp,
    data,
    badgeLabel: t("WS 发送"),
    tone: "warning",
  };
}

export function buildWsClientSendMessage(
  draft: string,
  format: StreamMessageFormat,
): { ok: true; wirePayload: string; displayData: string } | { ok: false; error: string } {
  if (!draft.length) {
    return { ok: false, error: t("发送内容不能为空") };
  }
  let normalized = draft;
  if (format === "json") {
    const validated = formatAndValidateJson(draft);
    if (!validated.ok) {
      return validated;
    }
    normalized = JSON.stringify(JSON.parse(draft.trim()));
  }
  const message: DesktopApiStreamClientMessage = {
    type: "send",
    data: normalized,
    isBinary: false,
  };
  return {
    ok: true,
    wirePayload: JSON.stringify(message),
    displayData: format === "json" ? JSON.stringify(JSON.parse(normalized), null, 2) : normalized,
  };
}

export function buildWsClientCloseMessage(): string {
  const message: DesktopApiStreamClientMessage = { type: "close" };
  return JSON.stringify(message);
}

export function validateAndSanitizeEnvironmentVariables(
  rows: readonly DesktopApiEnvironmentVariable[],
): { ok: true; variables: DesktopApiEnvironmentVariable[] } | { ok: false; error: string } {
  const sanitized: DesktopApiEnvironmentVariable[] = [];
  const seenKeys = new Set<string>();

  for (const row of rows) {
    const key = stripSingleLineControlChars(row.key).trim();
    const rawValue =
      row.value === null || row.value === undefined ? "" : stripSingleLineControlChars(row.value);
    const rawSecret =
      row.secretReference === null || row.secretReference === undefined
        ? ""
        : stripSingleLineControlChars(row.secretReference).trim();

    if (!key && !rawValue.trim() && !rawSecret) {
      continue;
    }
    if (!ENV_VAR_KEY_PATTERN.test(key)) {
      return {
        ok: false,
        error: t(
          '环境变量名 "{0}" 无效，需以字母或下划线开头并仅含字母、数字、_、.、-',
          key || "(空)",
        ),
      };
    }
    if (seenKeys.has(key)) {
      return {
        ok: false,
        error: t('环境变量名 "{0}" 重复，请合并后再保存', key),
      };
    }
    seenKeys.add(key);

    if (
      rawSecret &&
      (rawSecret.length > 512 ||
        !/^[A-Za-z0-9\u4e00-\u9fff][A-Za-z0-9\u4e00-\u9fff._-]*(?:\/[A-Za-z0-9\u4e00-\u9fff._-]+)*$/u.test(
          rawSecret,
        ) ||
        rawSecret.split("/").some((segment) => segment === "." || segment === ".."))
    ) {
      return {
        ok: false,
        error: t('变量 "{0}" 绑定的密钥库路径格式无效', key),
      };
    }

    sanitized.push({
      key,
      value: rawSecret ? "" : rawValue,
      secretReference: rawSecret || null,
      enabled: Boolean(row.enabled),
    });
  }

  return { ok: true, variables: sanitized };
}

export function isConflictError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  const candidate = error as { status?: unknown; code?: unknown; message?: unknown };
  if (candidate.status === 409) return true;
  if (typeof candidate.code === "string" && candidate.code.toLowerCase().includes("conflict")) {
    return true;
  }
  return false;
}

export function errorMessage(error: unknown, fallback: string): string {
  if (isConflictError(error)) {
    const raw =
      error instanceof Error && error.message.trim()
        ? error.message.trim()
        : t("资源并发版本冲突 (409)");
    return t("{0}（已提示并发冲突，请刷新工作区获取最新版本后重试）", raw);
  }
  if (error instanceof Error && error.message.trim()) {
    return error.message.trim();
  }
  if (error && typeof error === "object" && "message" in error) {
    const msg = (error as { message?: unknown }).message;
    if (typeof msg === "string" && msg.trim()) {
      return msg.trim();
    }
  }
  return fallback;
}
