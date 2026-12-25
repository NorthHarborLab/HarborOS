export const HTTP_METHODS = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"] as const;

export type HttpMethodKind = (typeof HTTP_METHODS)[number];

export const BODY_MODES = [
  { value: "none", label: "无 Body" },
  { value: "json", label: "JSON" },
  { value: "text", label: "Text" },
  { value: "xml", label: "XML" },
  { value: "form-urlencoded", label: "Form URL-Encoded" },
  { value: "multipart", label: "Multipart Form" },
] as const;

export type KnownBodyMode = (typeof BODY_MODES)[number]["value"];

export const AUTH_TYPES = [
  { value: "none", label: "无认证 (None)" },
  { value: "bearer", label: "Bearer Token" },
  { value: "basic", label: "Basic Auth" },
  { value: "api-key", label: "API Key Header" },
] as const;

export type KnownAuthType = (typeof AUTH_TYPES)[number]["value"];

export const REQUEST_SUB_TABS = [
  { value: "query", label: "Query 参数" },
  { value: "headers", label: "Headers" },
  { value: "body", label: "Body" },
  { value: "auth", label: "认证 Auth" },
  { value: "options", label: "选项" },
] as const;

export type RequestSubTab = (typeof REQUEST_SUB_TABS)[number]["value"];

export const RESPONSE_VIEW_TABS = [
  { value: "pretty", label: "格式化" },
  { value: "raw", label: "原文" },
  { value: "headers", label: "响应 Headers" },
  { value: "preview", label: "二进制 / 图片预览" },
  { value: "curl", label: "cURL 预览" },
] as const;

export type ResponseViewTab = (typeof RESPONSE_VIEW_TABS)[number]["value"];

export const COMMON_HEADER_PRESETS = [
  { key: "Accept", value: "application/json" },
  { key: "Content-Type", value: "application/json" },
  { key: "Cache-Control", value: "no-cache" },
  { key: "X-Request-Id", value: "harbor-debug" },
] as const;

export const DEFAULT_TIMEOUT_SECONDS = 30;
export const MIN_TIMEOUT_SECONDS = 1;
export const MAX_TIMEOUT_SECONDS = 300;
export const MAX_STREAM_FRAMES = 500;
export const DEFAULT_HTTP_URL = "";
export const DEFAULT_SSE_URL = "";
export const DEFAULT_WS_URL = "";
