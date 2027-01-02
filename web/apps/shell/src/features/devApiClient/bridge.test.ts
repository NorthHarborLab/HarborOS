import { parseCatalog, type AppManifest } from "@desktop/core";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type * as AuthApi from "../auth/api";
import { request } from "../auth/api";
import { canUseDevApiClient, createDevApiClientBridge } from "./bridge";
import { resolveApiStreamWebSocketUrl } from "./json";

vi.mock("../auth/api", async (importOriginal) => ({
  ...(await importOriginal<typeof AuthApi>()),
  request: vi.fn(),
}));

const read = "dev.api/read";
const execute = "dev.api/execute";
const manage = "dev.api/manage";

const app: AppManifest = {
  id: "api-client",
  name: "接口调试台",
  description: "支持环境变量密钥引用与 HTTP/SSE/WebSocket 代发调试的接口工作台",
  icon: "Send",
  version: "1.0.0",
  entryUrl: "http://10.99.0.5:8081/packages/api-client/1.0.0/index.html",
  protocolVersion: 1,
  permissions: [read],
  optionalPermissions: [execute, manage],
  devApiClient: true,
  defaultSize: { width: 1360, height: 840 },
  minSize: { width: 940, height: 580 },
};

beforeEach(() => vi.resetAllMocks());

describe("devApiClient shell bridge and stream WebSocket URL validation", () => {
  it("resolves stream ticket paths safely against http and https desktop origins", () => {
    expect(
      resolveApiStreamWebSocketUrl(
        "/api/dev-agent/api-client/stream?ticket=tok_123",
        "http://10.99.0.5:8080",
      ),
    ).toBe("ws://10.99.0.5:8080/api/dev-agent/api-client/stream?ticket=tok_123");
    expect(
      resolveApiStreamWebSocketUrl(
        "/api/dev-agent/api-client/stream?ticket=tok_456",
        "https://mistyberry.example",
      ),
    ).toBe("wss://mistyberry.example/api/dev-agent/api-client/stream?ticket=tok_456");

    expect(() =>
      resolveApiStreamWebSocketUrl("wss://evil.example/stream?ticket=1", "https://mistyberry.example"),
    ).toThrow(/无效/);
    expect(() =>
      resolveApiStreamWebSocketUrl(
        "/api/dev-agent/api-client/stream/../other?ticket=1",
        "https://mistyberry.example",
      ),
    ).toThrow(/无效/);
    expect(() =>
      resolveApiStreamWebSocketUrl(
        "/api/dev-agent/api-client/stream?foo=1",
        "https://mistyberry.example",
      ),
    ).toThrow(/票据缺失/);
  });

  it("checks the devApiClient capability and app grant across all 16 endpoints", async () => {
    expect(canUseDevApiClient(app, app, [read], read)).toBe(true);
    expect(canUseDevApiClient(app, app, [read], execute)).toBe(true);
    expect(canUseDevApiClient(app, app, [read, execute], execute)).toBe(true);
    expect(canUseDevApiClient(app, { ...app, devApiClient: false }, [read, manage], read)).toBe(
      false,
    );

    const parsedCatalog = parseCatalog(
      { apps: [app] },
      {
        environment: "dev",
        catalogUrl: "http://10.99.0.5:8080/api/identity/auth/desktop-catalog",
        allowedAppOrigins: ["http://10.99.0.5:8081"],
      },
      "http://10.99.0.5:8080",
    );
    expect(parsedCatalog[0]?.devApiClient).toBe(true);

    const granted = new Set<string>([read]);
    const bridge = createDevApiClientBridge({
      signal: new AbortController().signal,
      origin: () => "https://mistyberry.example",
      active: () => true,
      can: (p) => granted.has(p),
    });

    await expect(
      bridge.send({ method: "GET", url: "http://127.0.0.1:8080" }),
    ).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
    await expect(bridge.createCollection({ name: "Core" })).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });

    const colId = "188000000000000101";
    const reqId = "188000000000000201";
    const envId = "188000000000000301";
    const histId = "188000000000000401";

    const sampleRequest = {
      id: reqId,
      collectionId: colId,
      name: "Health",
      method: "GET",
      url: "{{baseUrl}}/health",
      queryParams: [],
      headers: [{ key: "Authorization", value: "Bearer ••••", enabled: true }],
      bodyMode: "none",
      bodyText: null,
      formFields: [],
      authType: "none",
      authToken: null,
      authUsername: null,
      authPassword: null,
      authHeaderName: null,
      followRedirects: true,
      verifyTls: true,
      timeoutSeconds: 30,
      sortOrder: 0,
      version: 1,
    };

    const sampleCollection = {
      id: colId,
      name: "Core",
      description: null,
      sortOrder: 0,
      version: 1,
      requests: [sampleRequest],
    };

    const sampleSend = {
      historyId: histId,
      resolvedUrl: "http://127.0.0.1:8080/health",
      statusCode: 200,
      reasonPhrase: "OK",
      httpVersion: "1.1",
      contentType: "application/json",
      sizeBytes: 11,
      truncated: false,
      isBinary: false,
      bodyText: '{"ok":true}',
      bodyBase64: null,
      headers: [{ key: "content-type", value: "application/json" }],
      timings: { connectMs: 1, ttfbMs: 3, totalMs: 4 },
      curlPreview: "curl -H 'Authorization: Bearer ••••' 'http://127.0.0.1:8080/health'",
    };

    vi.mocked(request).mockImplementation(async (path, options, parser) => {
      const base = "/api/dev-agent/api-client";
      if (path === `${base}/workspace` && options?.method === "GET") {
        return parser!(
          JSON.stringify({
            canExecute: true,
            canManage: true,
            secretReferences: ["secrets/api/token"],
            collections: [sampleCollection],
            environments: [
              {
                id: envId,
                name: "Local",
                variables: [
                  {
                    key: "baseUrl",
                    value: "http://127.0.0.1:8080",
                    secretReference: null,
                    enabled: true,
                  },
                ],
                version: 1,
              },
            ],
            history: [
              {
                id: histId,
                method: "GET",
                resolvedUrl: "http://127.0.0.1:8080/health",
                statusCode: 200,
                durationMs: 4,
                responseSizeBytes: 11,
                occurredAt: "2026-12-20T00:00:00Z",
              },
            ],
          }),
        ) as never;
      }
      if (path === `${base}/history/${histId}` && options?.method === "GET") {
        return parser!(
          JSON.stringify({
            id: histId,
            request: {
              requestId: reqId,
              environmentId: envId,
              method: "GET",
              url: "http://127.0.0.1:8080/health",
              queryParams: [],
              headers: [{ key: "Authorization", value: "Bearer ••••", enabled: true }],
              bodyMode: "none",
              bodyText: null,
              formFields: [],
              authType: "none",
            },
            response: sampleSend,
            occurredAt: "2026-12-20T00:00:00Z",
          }),
        ) as never;
      }
      if (path === `${base}/collections` && options?.method === "POST")
        return parser!(JSON.stringify(sampleCollection)) as never;
      if (path === `${base}/collections/${colId}` && options?.method === "PUT")
        return parser!(JSON.stringify({ ...sampleCollection, version: 2 })) as never;
      if (path === `${base}/collections/${colId}?version=2` && options?.method === "DELETE")
        return parser!(JSON.stringify({ deleted: true })) as never;
      if (path === `${base}/requests` && options?.method === "POST")
        return parser!(JSON.stringify(sampleRequest)) as never;
      if (path === `${base}/requests/${reqId}` && options?.method === "PUT")
        return parser!(JSON.stringify({ ...sampleRequest, version: 2 })) as never;
      if (path === `${base}/requests/${reqId}` && options?.method === "DELETE")
        return parser!(JSON.stringify({ deleted: true })) as never;
      if (path === `${base}/environments` && options?.method === "POST")
        return parser!(
          JSON.stringify({ id: envId, name: "Local", variables: [], version: 1 }),
        ) as never;
      if (path === `${base}/environments/${envId}` && options?.method === "PUT")
        return parser!(
          JSON.stringify({ id: envId, name: "Local", variables: [], version: 2 }),
        ) as never;
      if (path === `${base}/environments/${envId}` && options?.method === "DELETE")
        return parser!(JSON.stringify({ deleted: true })) as never;
      if (path === `${base}/send` && options?.method === "POST")
        return parser!(JSON.stringify(sampleSend)) as never;
      if (path === `${base}/history` && options?.method === "DELETE")
        return parser!(JSON.stringify({ cleared: true })) as never;
      if (path === `${base}/stream-ticket` && options?.method === "POST") {
        return parser!(
          JSON.stringify({
            ticket: "aes_ticket_xyz",
            wsPath: "/api/dev-agent/api-client/stream?ticket=aes_ticket_xyz",
            wsUrl: "ws://untrusted.internal/ignored",
            mode: "sse",
            resolvedUrl: "http://127.0.0.1:8080/events",
            expiresAt: "2026-12-20T00:01:00Z",
          }),
        ) as never;
      }
      if (path === `${base}/import-http` && options?.method === "POST")
        return parser!(JSON.stringify(sampleCollection)) as never;
      if (path === `${base}/export-http` && options?.method === "POST") {
        return parser!(
          JSON.stringify({
            collectionId: colId,
            content: "### Health\nGET {{baseUrl}}/health\n",
            savedFilePath: "/srv/mistyberry/core.http",
          }),
        ) as never;
      }
      throw new Error(`Unexpected request: ${options?.method} ${path}`);
    });

    const ws = await bridge.workspace();
    expect(ws.collections[0]?.requests[0]?.id).toBe(reqId);
    const detail = await bridge.historyDetail(histId);
    expect(detail.response?.statusCode).toBe(200);

    granted.add(manage);
    granted.add(execute);

    expect((await bridge.createCollection({ name: "Core" })).id).toBe(colId);
    expect((await bridge.updateCollection(colId, { name: "Core", version: 1 })).version).toBe(2);
    expect((await bridge.deleteCollection(colId, 2)).deleted).toBe(true);

    expect(
      (
        await bridge.createRequest({
          collectionId: colId,
          name: "Health",
          method: "GET",
          url: "{{baseUrl}}/health",
        })
      ).id,
    ).toBe(reqId);
    expect(
      (
        await bridge.updateRequest(reqId, {
          collectionId: colId,
          name: "Health",
          method: "GET",
          url: "{{baseUrl}}/health",
          version: 1,
        })
      ).version,
    ).toBe(2);
    expect((await bridge.deleteRequest(reqId)).deleted).toBe(true);

    expect((await bridge.createEnvironment({ name: "Local" })).id).toBe(envId);
    expect((await bridge.updateEnvironment(envId, { name: "Local", version: 1 })).version).toBe(2);
    expect((await bridge.deleteEnvironment(envId)).deleted).toBe(true);

    expect((await bridge.send({ method: "GET", url: "{{baseUrl}}/health" })).statusCode).toBe(200);
    expect((await bridge.clearHistory()).cleared).toBe(true);

    const streamTicket = await bridge.createStreamTicket({
      mode: "sse",
      url: "http://127.0.0.1:8080/events",
    });
    expect(streamTicket.wsUrl).toBe(
      "wss://mistyberry.example/api/dev-agent/api-client/stream?ticket=aes_ticket_xyz",
    );

    expect((await bridge.importHttp({ content: "GET http://127.0.0.1/health" })).id).toBe(colId);
    expect((await bridge.exportHttp({ collectionId: colId })).savedFilePath).toBe(
      "/srv/mistyberry/core.http",
    );
  });
});
