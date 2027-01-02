import { readFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { encodeAppIntent } from "@mistyberry/desktop-sdk";
import { describe, expect, it, vi } from "vitest";
import { createApiClientModuleApi } from "./api-client/api";
import type {
  ApiClientDesktopClient,
  DesktopApiEnvironment,
  DesktopApiHistoryDetail,
} from "./api-client/definitions/types";
import {
  buildPlaceholderOptions,
  buildSendInputFromTab,
  buildStreamTicketInputFromTab,
  buildUrlWithQueryParams,
  buildWsClientCloseMessage,
  buildWsClientSendMessage,
  classifyHttpMethodTone,
  classifyHttpStatus,
  createHttpTabFromEndpoint,
  createHttpTabFromHistoryDetail,
  errorMessage,
  formatAndValidateJson,
  formatBytes,
  formatResponseBody,
  formatSecretPlaceholder,
  formatStreamServerFrame,
  insertPlaceholderAtCursor,
  isJsonResponse,
  minifyAndValidateJson,
  parseQueryParamsFromUrl,
  parseStreamServerFrame,
  resolveHtmlPreviewDocument,
  resolveImageDataUri,
  resolveIncomingApiClientIntent,
  tokenizeJsonForHighlight,
  validateAndSanitizeEnvironmentVariables,
} from "./api-client/helpers";

describe("api-client cross-app intent handling", () => {
  it("parses debug-http-endpoint intent and creates a prefilled HTTP tab", () => {
    const rawParams = encodeAppIntent({
      intent: "debug-http-endpoint",
      baseUrl: "http://api.example.test:5173/api/v1/users?page=1&limit=20",
    });
    const resolved = resolveIncomingApiClientIntent(rawParams);
    expect(resolved).toEqual({
      kind: "debug-http-endpoint",
      baseUrl: "http://api.example.test:5173/api/v1/users?page=1&limit=20",
    });

    const tab = createHttpTabFromEndpoint(resolved!.baseUrl, "intent-1");
    expect(tab.kind).toBe("http");
    expect(tab.method).toBe("GET");
    expect(tab.url).toBe("http://api.example.test:5173/api/v1/users?page=1&limit=20");
    expect(tab.queryParams).toEqual([
      { key: "page", value: "1", enabled: true },
      { key: "limit", value: "20", enabled: true },
    ]);
  });

  it("ignores unrelated or malformed app intents", () => {
    const unrelated = encodeAppIntent({
      intent: "reveal-path",
      path: "/srv/workspace/project",
    });
    expect(resolveIncomingApiClientIntent(unrelated)).toBeNull();
    expect(resolveIncomingApiClientIntent(null)).toBeNull();
    expect(
      resolveIncomingApiClientIntent({ intent: "debug-http-endpoint", baseUrl: "   " }),
    ).toBeNull();
  });
});

describe("api-client bidirectional URL and Query synchronization", () => {
  it("parses query params while preserving disabled rows and template placeholders", () => {
    const existing = [
      { key: "old", value: "1", enabled: true },
      { key: "debug", value: "false", enabled: false },
    ];
    const parsed = parseQueryParamsFromUrl(
      "{{baseUrl}}/items?filter=active%20user&token={{secret:secrets/dev/key}}#top",
      existing,
    );
    expect(parsed).toEqual([
      { key: "filter", value: "active user", enabled: true },
      { key: "token", value: "{{secret:secrets/dev/key}}", enabled: true },
      { key: "debug", value: "false", enabled: false },
    ]);
  });

  it("rebuilds URL from query rows without percent-escaping {{var}} or {{secret:...}}", () => {
    const url = buildUrlWithQueryParams("{{baseUrl}}/search?stale=1#results", [
      { key: "q", value: "mistyberry workbench", enabled: true },
      { key: "apiKey", value: "{{secret:secrets/dev/search-key}}", enabled: true },
      { key: "disabledParam", value: "skip", enabled: false },
    ]);
    expect(url).toBe(
      "{{baseUrl}}/search?q=mistyberry%20workbench&apiKey={{secret:secrets/dev/search-key}}#results",
    );
  });

  it("deduplicates base URL query string when constructing send input DTO", () => {
    const tab = createHttpTabFromEndpoint(
      "http://api.example.test:8080/api/orders?status=open",
      "t-1",
    );
    const sendInput = buildSendInputFromTab(tab, "3001");
    expect(sendInput.url).toBe("http://api.example.test:8080/api/orders");
    expect(sendInput.environmentId).toBe("3001");
    expect(sendInput.queryParams).toEqual([{ key: "status", value: "open", enabled: true }]);
  });
});

describe("api-client secret & environment placeholder helpers", () => {
  it("formats secret references and inserts placeholders accurately at cursor range", () => {
    expect(formatSecretPlaceholder("secrets/prod/jwt")).toBe("{{secret:secrets/prod/jwt}}");
    expect(formatSecretPlaceholder("dev/token")).toBe("{{secret:dev/token}}");

    const inserted = insertPlaceholderAtCursor(
      "Bearer <replace>",
      formatSecretPlaceholder("secrets/dev/token"),
      7,
      16,
    );
    expect(inserted.nextValue).toBe("Bearer {{secret:secrets/dev/token}}");
    expect(inserted.nextCursor).toBe("Bearer {{secret:secrets/dev/token}}".length);
  });

  it("builds combined placeholder options and validates environment variable definitions", () => {
    const env: DesktopApiEnvironment = {
      id: "10",
      name: "本地联调",
      version: 2,
      variables: [
        {
          key: "baseUrl",
          value: "http://api.example.test:8080",
          secretReference: null,
          enabled: true,
        },
        { key: "inactiveVar", value: "noop", secretReference: null, enabled: false },
      ],
    };
    const options = buildPlaceholderOptions(env, ["secrets/dev/api-key"]);
    expect(options.map((item) => item.token)).toEqual([
      "{{baseUrl}}",
      "{{secret:secrets/dev/api-key}}",
    ]);

    const invalidKey = validateAndSanitizeEnvironmentVariables([
      { key: "123-bad", value: "x", secretReference: null, enabled: true },
    ]);
    expect(invalidKey.ok).toBe(false);

    const validSecret = validateAndSanitizeEnvironmentVariables([
      {
        key: "service_secret",
        value: "should-be-cleared",
        secretReference: "dev/api-key",
        enabled: true,
      },
    ]);
    expect(validSecret).toEqual({
      ok: true,
      variables: [
        {
          key: "service_secret",
          value: "",
          secretReference: "dev/api-key",
          enabled: true,
        },
      ],
    });

    const traversalSecret = validateAndSanitizeEnvironmentVariables([
      {
        key: "bad_secret",
        value: "",
        secretReference: "dev/../escape",
        enabled: true,
      },
    ]);
    expect(traversalSecret.ok).toBe(false);
  });
});

describe("api-client response classification, JSON formatting & binary image preview", () => {
  it("classifies HTTP status codes and method semantic tones", () => {
    expect(classifyHttpStatus(200)).toEqual({ category: "2xx", tone: "success", label: "200" });
    expect(classifyHttpStatus(302)).toEqual({ category: "3xx", tone: "info", label: "302" });
    expect(classifyHttpStatus(404)).toEqual({ category: "4xx", tone: "warning", label: "404" });
    expect(classifyHttpStatus(503)).toEqual({ category: "5xx", tone: "danger", label: "503" });
    expect(classifyHttpStatus(null)).toEqual({
      category: "unknown",
      tone: "neutral",
      label: "未响应",
    });

    expect(classifyHttpMethodTone("GET")).toBe("info");
    expect(classifyHttpMethodTone("POST")).toBe("success");
    expect(classifyHttpMethodTone("PATCH")).toBe("warning");
    expect(classifyHttpMethodTone("DELETE")).toBe("danger");
  });

  it("validates & formats JSON payloads and response bodies", () => {
    const valid = formatAndValidateJson('{"ok":true,"items":[1,2]}');
    expect(valid.ok).toBe(true);
    if (valid.ok) {
      expect(valid.formatted).toContain('\n  "ok": true');
    }
    expect(formatAndValidateJson("{broken").ok).toBe(false);

    const prettyBody = formatResponseBody(
      {
        bodyText: '{"hello":"mistyberry"}',
        contentType: "application/json; charset=utf-8",
        isBinary: false,
        sizeBytes: 18,
      },
      true,
    );
    expect(prettyBody).toBe('{\n  "hello": "mistyberry"\n}');
    expect(formatBytes(2048)).toBe("2.0 KB");
  });

  it("resolves Base64 image data URI for image responses and restores history snapshot", () => {
    const pngDataUri = resolveImageDataUri({
      isBinary: true,
      contentType: "image/png; charset=binary",
      bodyBase64: "iVBORw0KGgoAAAANSUhEUgAAAAEAAAAB",
    });
    expect(pngDataUri).toBe("data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAAB");

    expect(
      resolveImageDataUri({
        isBinary: true,
        contentType: "application/octet-stream",
        bodyBase64: "AAAA",
      }),
    ).toBeNull();

    const detail: DesktopApiHistoryDetail = {
      id: "9001",
      occurredAt: "2026-12-20T09:30:00Z",
      request: {
        method: "GET",
        url: "http://api.example.test:8080/logo.png",
        queryParams: [],
        headers: [],
        formFields: [],
      },
      response: {
        historyId: "9001",
        resolvedUrl: "http://api.example.test:8080/logo.png",
        statusCode: 200,
        reasonPhrase: "OK",
        httpVersion: "1.1",
        contentType: "image/png",
        sizeBytes: 24,
        truncated: false,
        isBinary: true,
        bodyText: null,
        bodyBase64: "iVBORw0KGgoAAAANSUhEUgAAAAEAAAAB",
        headers: [],
        timings: { connectMs: 1, ttfbMs: 3, totalMs: 4 },
        curlPreview: "curl 'http://api.example.test:8080/logo.png'",
      },
    };
    const restoredTab = createHttpTabFromHistoryDetail(detail, "hist-tab");
    expect(restoredTab.responseViewTab).toBe("preview");
    expect(restoredTab.response?.statusCode).toBe(200);
  });
});

describe("api-client SSE & WebSocket stream frame protocol", () => {
  it("parses and formats connected, sse-event, ws-message, error and closed frames", () => {
    const rawSse = JSON.stringify({
      type: "sse-event",
      timestamp: "2026-12-20T10:00:00.000Z",
      eventName: "task.updated",
      eventId: "evt-42",
      data: '{"progress":80}',
    });
    const parsed = parseStreamServerFrame(rawSse);
    expect(parsed).not.toBeNull();
    const item = formatStreamServerFrame(parsed!, "f-1");
    expect(item.badgeLabel).toBe("SSE · task.updated");
    expect(item.tone).toBe("info");
    expect(item.eventId).toBe("evt-42");
    expect(item.data).toBe('{"progress":80}');

    expect(parseStreamServerFrame('{"type":"unknown"}')).toBeNull();
    expect(parseStreamServerFrame("not-json")).toBeNull();
  });

  it("validates WebSocket outbound JSON messages, subprotocols, and close control frames", () => {
    const badJson = buildWsClientSendMessage("{invalid", "json");
    expect(badJson.ok).toBe(false);

    const goodJson = buildWsClientSendMessage('{ "ping": 1 }', "json");
    expect(goodJson.ok).toBe(true);
    if (goodJson.ok) {
      expect(JSON.parse(goodJson.wirePayload)).toEqual({
        type: "send",
        data: '{"ping":1}',
        isBinary: false,
      });
    }

    expect(JSON.parse(buildWsClientCloseMessage())).toEqual({ type: "close" });

    const ticketCheck = buildStreamTicketInputFromTab(
      {
        kind: "stream",
        id: "s-1",
        title: "WS",
        streamMode: "websocket",
        url: "ws://api.example.test:8080/ws",
        headers: [
          { key: "Authorization", value: "Bearer {{secret:secrets/dev/ws}}", enabled: true },
        ],
        subprotocolsText: "graphql-ws, json",
        verifyTls: true,
        connectionState: "disconnected",
        resolvedUrl: null,
        frames: [],
        messageDraft: "",
        messageFormat: "json",
        lastError: null,
      },
      "3001",
    );
    expect(ticketCheck.ok).toBe(true);
    if (ticketCheck.ok) {
      expect(ticketCheck.input.subprotocols).toEqual(["graphql-ws", "json"]);
      expect(ticketCheck.input.environmentId).toBe("3001");
    }
  });
});

describe("ApiMan desktop bridge", () => {
  it("uses the package backend, preserves versions and reports conflicts", async () => {
    const request = vi
      .fn()
      .mockResolvedValueOnce({ status: 200, bodyText: '{"collections":[]}' })
      .mockResolvedValueOnce({
        status: 409,
        bodyText: '{"code":"version_conflict","message":"冲突"}',
      });
    const appBackend: ApiClientDesktopClient["appBackend"] = {
      request,
      openEventStream: vi.fn(),
      openWebSocket: vi.fn(),
    };
    const api = createApiClientModuleApi({ appBackend });
    expect(await api.workspace()).toEqual({ collections: [] });
    expect(request).toHaveBeenCalledWith(
      expect.objectContaining({ path: "/workspace", method: "GET" }),
    );
    const conflict = await api.deleteCollection("12", 3).catch((e) => e);
    expect(request).toHaveBeenLastCalledWith(
      expect.objectContaining({ path: "/collections/12", method: "DELETE", query: { version: 3 } }),
    );
    expect(errorMessage(conflict, "保存失败")).toContain("并发冲突");
  });

  it("uses a single-use stream handle for each protocol", async () => {
    const appBackend = {
      request: vi
        .fn()
        .mockResolvedValue({ status: 200, bodyText: '{"token":"test","resolvedUrl":"example"}' }),
      openEventStream: vi.fn(),
      openWebSocket: vi.fn(),
    };
    const api = createApiClientModuleApi({ appBackend });
    await api.openStream({ mode: "sse", url: "https://example.com/events" });
    await api.openStream({ mode: "websocket", url: "wss://example.com/ws" });
    expect(appBackend.openEventStream).toHaveBeenCalledWith("/streams/sse/test");
    expect(appBackend.openWebSocket).toHaveBeenCalledWith("/streams/websocket/test");
  });
});

it("keeps desktop and web package versions in sync", () => {
  const appRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
  const manifest = JSON.parse(readFileSync(path.join(appRoot, "../manifest.json"), "utf8"));
  const pkg = JSON.parse(readFileSync(path.join(appRoot, "package.json"), "utf8"));
  expect(manifest.id).toBe("mistyberry-apiman");
  expect(manifest.name).toBe("MistyBerry ApiMan");
  expect(manifest.version).toMatch(/^\d+\.\d+\.\d+$/);
  expect(pkg.version).toBe(manifest.version);
  const sdk = JSON.parse(
    readFileSync(path.join(appRoot, "node_modules/@mistyberry/desktop-sdk/package.json"), "utf8"),
  );
  expect(pkg.dependencies["@mistyberry/desktop-sdk"]).toBe(
    `file:vendor/mistyberry-desktop-sdk-${sdk.version}.tgz`,
  );
  expect(readFileSync(path.join(appRoot, "index.html"), "utf8")).toContain(
    "<title>MistyBerry ApiMan</title>",
  );
});

it("tokenizes JSON for syntax highlighting and supports minifying JSON", () => {
  const sample = '{\n  "ok": true,\n  "count": 42,\n  "empty": null,\n  "token": "{{apiToken}}"\n}';
  const tokens = tokenizeJsonForHighlight(sample);
  expect(tokens.some((tok) => tok.kind === "key" && tok.text === '"ok"')).toBe(true);
  expect(tokens.some((tok) => tok.kind === "boolean" && tok.text === "true")).toBe(true);
  expect(tokens.some((tok) => tok.kind === "number" && tok.text === "42")).toBe(true);
  expect(tokens.some((tok) => tok.kind === "null" && tok.text === "null")).toBe(true);
  expect(tokens.some((tok) => tok.kind === "string" && tok.text === '"{{apiToken}}"')).toBe(true);
  expect(tokens.map((tok) => tok.text).join("")).toBe(sample);

  const minified = minifyAndValidateJson(sample);
  expect(minified).toEqual({
    ok: true,
    minified: '{"ok":true,"count":42,"empty":null,"token":"{{apiToken}}"}',
  });

  expect(
    isJsonResponse({
      contentType: "application/json; charset=utf-8",
      bodyText: '{"a":1}',
    }),
  ).toBe(true);
  expect(
    isJsonResponse({
      contentType: "text/plain",
      bodyText: "hello world",
    }),
  ).toBe(false);
});

it("resolves HTML, SVG text, and magic-byte image previews safely", () => {
  expect(
    resolveHtmlPreviewDocument({
      isBinary: false,
      contentType: "text/html; charset=utf-8",
      bodyText: "<!DOCTYPE html><html><body><h1>Hello</h1></body></html>",
    }),
  ).toContain("<h1>Hello</h1>");

  expect(
    resolveHtmlPreviewDocument({
      isBinary: false,
      contentType: "text/plain",
      bodyText: "<html><body>Sniffed</body></html>",
    }),
  ).toContain("Sniffed");

  expect(
    resolveHtmlPreviewDocument({
      isBinary: false,
      contentType: "application/json",
      bodyText: '{"html":true}',
    }),
  ).toBeNull();

  const svgUri = resolveImageDataUri({
    isBinary: false,
    contentType: "image/svg+xml; charset=utf-8",
    bodyBase64: null,
    bodyText: '<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16"></svg>',
  });
  expect(svgUri).toMatch(/^data:image\/svg\+xml;charset=utf-8,/);

  const sniffedPngUri = resolveImageDataUri({
    isBinary: true,
    contentType: "application/octet-stream",
    bodyBase64: "iVBORw0KGgoAAAANSUhEUgAAAAEAAAAB",
    bodyText: null,
  });
  expect(sniffedPngUri).toBe("data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAAB");
});

it("defines complete FormModal geometry and layout styles for all dialogs", () => {
  const srcRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)));
  const css = readFileSync(path.join(srcRoot, "api-client/api-client.css"), "utf8");
  for (const selector of [
    ".form-modal {",
    ".form-modal[open] {",
    ".form-modal.expanded {",
    ".form-modal-form {",
    ".modal-title {",
    ".form-modal .modal-title-content h2 {",
    ".modal-body {",
    ".modal-footer {",
    ".modal-footer .spacer {",
    ".form-modal.ac-env-modal {",
    ".form-modal.ac-script-modal {",
    ".form-modal.ac-compact-modal {",
  ]) {
    expect(css).toContain(selector);
  }
});

it("integrates SDK 1.2.0 feedback, loading, collapsible layout, and host notifications", async () => {
  const { useAppFeedback, useAppLayout, useAppLoading } = await import("@mistyberry/desktop-sdk");
  const tipError = vi.fn().mockResolvedValue(undefined);
  const tipSuccess = vi.fn().mockResolvedValue(undefined);
  const feedback = useAppFeedback({
    tip: {
      show: vi.fn().mockResolvedValue(undefined),
      info: vi.fn().mockResolvedValue(undefined),
      success: tipSuccess,
      warning: vi.fn().mockResolvedValue(undefined),
      error: tipError,
      failed: vi.fn().mockResolvedValue(undefined),
    },
    message: {
      show: vi.fn(),
      info: vi.fn(),
      success: vi.fn(),
      warning: vi.fn(),
      error: vi.fn(),
      failed: vi.fn(),
      question: vi.fn(),
      confirm: vi.fn(),
    },
  });

  await feedback.tip.success("Saved");
  await feedback.notifyError(new Error("Invalid endpoint"), "Fallback");
  expect(tipSuccess).toHaveBeenCalledWith("Saved");
  expect(tipError).toHaveBeenCalledWith("Invalid endpoint");

  const loading = useAppLoading({ delayMs: 100 });
  const result = await loading.withLoading(async () => "workspace-ready");
  expect(result).toBe("workspace-ready");
  expect(loading.isLoading.value).toBe(false);

  const layout = useAppLayout({
    items: [
      { id: "collections", label: "Collections", icon: "lucide:folder-kanban" },
      { id: "history", label: "History", icon: "lucide:history" },
    ],
    defaultActiveId: "collections",
    autoCollapseWidth: 640,
    initialContainerWidth: 1180,
  });
  expect(layout.isCollapsed.value).toBe(false);
  layout.updateContainerWidth(520);
  expect(layout.isCollapsed.value).toBe(true);
  layout.updateContainerWidth(1180);
  expect(layout.isCollapsed.value).toBe(false);
  layout.navigateByKey("ArrowDown", "vertical", "collections");
  expect(layout.activeId.value).toBe("history");

  const srcRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)));
  const appVue = readFileSync(path.join(srcRoot, "api-client/ApiClientApp.vue"), "utf8");
  const sidebarVue = readFileSync(
    path.join(srcRoot, "api-client/components/ApiSidebar.vue"),
    "utf8",
  );
  expect(appVue).toContain("useAppFeedback");
  expect(appVue).toContain("useAppLoading");
  expect(appVue).toContain("AppLoadingOverlay");
  expect(appVue).toContain("AppPageTransition");
  expect(sidebarVue).toContain("lucide:folder-kanban");
  expect(sidebarVue).toContain("lucide:history");
  expect(sidebarVue).toContain("lucide:sliders-horizontal");
});

it("switches the generated request title with the desktop locale", async () => {
  const { locale } = await import("./api-client/locale");
  const { createBlankHttpTab } = await import("./api-client/helpers");
  try {
    locale.value = "en-US";
    expect(createBlankHttpTab("test").title).toBe("GET request");
  } finally {
    locale.value = "zh-CN";
  }
});
