import type { DesktopDevApiClient } from "@desktop/contracts";
import { describe, expect, it, vi } from "vitest";
import { createDevApiClientClient, dispatchDevApiClient } from "./devApiClient";

function service(): DesktopDevApiClient {
  return {
    workspace: vi.fn(),
    createCollection: vi.fn(),
    updateCollection: vi.fn(),
    deleteCollection: vi.fn(),
    createRequest: vi.fn(),
    updateRequest: vi.fn(),
    deleteRequest: vi.fn(),
    createEnvironment: vi.fn(),
    updateEnvironment: vi.fn(),
    deleteEnvironment: vi.fn(),
    send: vi.fn(),
    historyDetail: vi.fn(),
    clearHistory: vi.fn(),
    createStreamTicket: vi.fn(),
    importHttp: vi.fn(),
    exportHttp: vi.fn(),
  };
}

describe("devApiClient iframe protocol", () => {
  it("forwards all 16 workspace, CRUD, send, stream ticket and .http operations", async () => {
    const capability = service();
    const client = createDevApiClientClient(
      async (method, params) => (await dispatchDevApiClient(method, params, capability)) as never,
    );

    await client.workspace();
    expect(capability.workspace).toHaveBeenCalledOnce();

    await client.createCollection({
      name: "Identity API",
      description: "Auth endpoints",
      sortOrder: 1,
    });
    await client.updateCollection("188000000000000101", { name: "Identity v2", version: 1 });
    await client.deleteCollection("188000000000000101", 2);
    expect(capability.deleteCollection).toHaveBeenCalledWith("188000000000000101", 2);

    await client.createRequest({
      collectionId: "188000000000000101",
      name: "Health",
      method: "get",
      url: "{{baseUrl}}/health",
      headers: [{ key: "X-Trace", value: "1", enabled: true }],
      bodyMode: "none",
      authType: "bearer",
      authToken: "{{$secret:secrets/api/token}}",
      followRedirects: true,
      verifyTls: true,
      timeoutSeconds: 30,
    });
    expect(capability.createRequest).toHaveBeenCalledWith(
      expect.objectContaining({ method: "GET", url: "{{baseUrl}}/health" }),
    );

    await client.updateRequest("188000000000000201", {
      collectionId: "188000000000000101",
      name: "Health",
      method: "POST",
      url: "{{baseUrl}}/health",
      bodyMode: "json",
      bodyText: '{"ping":true}',
      version: 1,
    });
    await client.deleteRequest("188000000000000201");

    await client.createEnvironment({
      name: "Local",
      variables: [
        { key: "baseUrl", value: "http://127.0.0.1:8080", secretReference: null, enabled: true },
      ],
    });
    await client.updateEnvironment("188000000000000301", {
      name: "Staging",
      variables: [],
      version: 3,
    });
    await client.deleteEnvironment("188000000000000301", 4);

    await client.send({
      environmentId: "188000000000000301",
      method: "post",
      url: "{{baseUrl}}/api/echo",
      bodyMode: "json",
      bodyText: '{"ok":true}',
    });
    expect(capability.send).toHaveBeenCalledWith({
      environmentId: "188000000000000301",
      method: "POST",
      url: "{{baseUrl}}/api/echo",
      bodyMode: "json",
      bodyText: '{"ok":true}',
    });

    await client.historyDetail("188000000000000401");
    await client.clearHistory();

    await client.createStreamTicket({
      mode: "websocket",
      url: "ws://127.0.0.1:9000/ws",
      subprotocols: ["graphql-transport-ws"],
      verifyTls: false,
    });
    expect(capability.createStreamTicket).toHaveBeenCalledOnce();

    await client.importHttp({
      collectionName: "Imported",
      content: "### Ping\nGET http://127.0.0.1/ping\n",
    });
    await client.exportHttp({
      collectionId: "188000000000000101",
      filePath: "/srv/mistyberry/api.http",
    });
    expect(capability.exportHttp).toHaveBeenCalledWith({
      collectionId: "188000000000000101",
      filePath: "/srv/mistyberry/api.http",
    });
  });

  it("rejects malformed methods, stream modes and empty .http imports", async () => {
    const capability = service();
    for (const [method, params] of [
      ["devApiClient.send", { input: { method: "BAD METHOD", url: "http://127.0.0.1" } }],
      ["devApiClient.createStreamTicket", { input: { mode: "grpc", url: "http://127.0.0.1" } }],
      ["devApiClient.importHttp", { input: { collectionName: "Empty" } }],
    ] as const) {
      await expect(dispatchDevApiClient(method as never, params, capability)).rejects.toMatchObject(
        {
          code: "INVALID_ARGUMENT",
          status: 400,
        },
      );
    }
  });

  it("fails closed when devApiClient capability is not bound", async () => {
    await expect(
      dispatchDevApiClient("devApiClient.workspace", {}, undefined),
    ).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
  });
});
