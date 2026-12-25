import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { agentClient as client } from "./agentBackendClient";

const api = vi.hoisted(() => ({
  request: vi.fn(),
  openEventStream: vi.fn(),
  openWebSocket: vi.fn(),
}));
vi.mock("@harbor/desktop-sdk", () => ({
  createDesktopClient: () => ({ appBackend: api, permissions: {} }),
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
