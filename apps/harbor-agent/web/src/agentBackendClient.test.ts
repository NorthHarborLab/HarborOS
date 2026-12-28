import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { agentClient as client, openPhotoResults } from "./agentBackendClient";

const api = vi.hoisted(() => ({
  request: vi.fn(),
  list: vi.fn(),
  send: vi.fn(),
  openEventStream: vi.fn(),
  openWebSocket: vi.fn(),
}));
vi.mock("@harbor/desktop-sdk", () => ({
  createDesktopClient: () => ({ appBackend: api, permissions: {}, intents: api }),
}));

describe("package transport", () => {
  beforeEach(() => {
    vi.stubGlobal("document", { documentElement: { lang: "zh-CN" } });
    api.request.mockResolvedValue({ status: 200, bodyText: "{}" });
  });
  afterEach(() => {
    vi.clearAllMocks();
    vi.unstubAllGlobals();
  });
  it("routes workspace, editor and repository calls through the package", async () => {
    await expect(client.permissions.can("dev.project", "read")).resolves.toBe(true);
    await client.devWorkbench.createSession("w", { engine: "custom", initialPrompt: "inspect" });
    await client.devEditor.readFile("/repo", "a.txt");
    await client.devWorkbench.gitStage("w", { paths: ["a.txt"] });
    await client.devWorkbench.taskCenter({
      scope: "active",
      page: 1,
      pageSize: 5,
      custom: true,
      goals: false,
    });
    expect(api.request.mock.calls.map(([request]) => request.path)).toEqual([
      "/sessions",
      "/editor/readFile",
      "/git/stage",
      "/workbench/taskCenter",
    ]);
    expect(api.request.mock.calls[0]![0].body.workspaceId).toBe("w");
    expect(api.request.mock.calls[1]![0].body.relativePath).toBe("a.txt");
  });
  it("preserves version conflict details", async () => {
    api.request.mockResolvedValueOnce({
      status: 409,
      bodyText: '{"code":"state_changed","message":"refresh"}',
    });
    await expect(client.devWorkbench.turnQueue("s", { action: "snapshot" })).rejects.toMatchObject({
      status: 409,
      code: "state_changed",
      message: "refresh",
    });
  });
  it("dispatches only events from the active stream and closes the ticket", async () => {
    const source = { close: vi.fn(), addEventListener: vi.fn(), onmessage: vi.fn() };
    api.openEventStream.mockResolvedValue(source);
    const receive = vi.fn();
    const off = client.devWorkbench.onSessionStream(receive);
    await client.devWorkbench.streamSession("s", 4, "key");
    expect(api.openEventStream).toHaveBeenCalledWith("/sessions/s/stream", {
      query: { afterSeq: 4 },
    });
    source.onmessage({ data: '{"sequence":5}' });
    expect(receive).toHaveBeenCalledWith({
      streamId: "key",
      sessionId: "s",
      type: "event",
      event: { sequence: 5 },
    });
    await client.devWorkbench.stopSessionStream("key");
    source.onmessage({ data: '{"sequence":6}' });
    expect(receive).toHaveBeenCalledTimes(1);
    expect(source.close).toHaveBeenCalledOnce();
    off();
  });
  it("sends only a one-use reference to Photos after explicit lookup", async () => {
    const reference = "a".repeat(32);
    api.list.mockResolvedValueOnce([{ appId: "harbor-photos" }]);
    api.request.mockResolvedValueOnce({
      status: 200,
      bodyText: JSON.stringify({ reference, unexpected: "private" }),
    });
    await openPhotoResults(client, " 旅行 ", new AbortController().signal);
    expect(api.list).toHaveBeenCalledWith("open-results");
    expect(api.request).toHaveBeenCalledOnce();
    expect(api.request).toHaveBeenCalledWith(
      expect.objectContaining({
        method: "POST",
        path: "/photos/search",
        body: { query: "旅行" },
      }),
    );
    expect(api.send).toHaveBeenCalledOnce();
    expect(api.send).toHaveBeenCalledWith({
      appId: "harbor-photos",
      intent: "open-results",
      payload: { reference },
    });
  });
  it("never forwards rejected, malformed or abandoned photo searches", async () => {
    const controller = new AbortController();
    const search = (q = "test") => openPhotoResults(client, q, controller.signal);
    await expect(search(" ")).rejects.toThrow("invalid_query");
    await expect(search("a".repeat(121))).rejects.toThrow("invalid_query");
    api.list.mockResolvedValueOnce([{ appId: "other" }]);
    await expect(search()).rejects.toThrow("photos_unavailable");
    expect(api.request).not.toHaveBeenCalled();
    api.list.mockResolvedValue([{ appId: "harbor-photos" }]);
    api.request.mockResolvedValueOnce({ status: 403, bodyText: "{}" });
    await expect(search()).rejects.toMatchObject({ status: 403 });
    api.request.mockResolvedValueOnce({ status: 200, bodyText: '{"reference":"path.jpg"}' });
    await expect(search()).rejects.toThrow("invalid_reference");
    controller.abort();
    await expect(search()).rejects.toMatchObject({ name: "AbortError" });
    expect(api.send).not.toHaveBeenCalled();
  });
  it("uses the SDK WebSocket directly", async () => {
    const socket = { url: "ws://desktop/stream" };
    api.openWebSocket.mockResolvedValue(socket);
    const ticket = await client.devWorkbench.workspaceTerminal("p", "w", "/repo", 100, 30);
    expect(ticket).toMatchObject({ socket });
    expect(api.openWebSocket).toHaveBeenCalledWith("/pty/w/ws", {
      query: { projectId: "p", expectedRoot: "/repo", cols: 100, rows: 30 },
    });
  });
});
