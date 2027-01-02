import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  agentClient as client,
  openPhotoResults,
  pinProject,
  archivedHistory,
  archiveHistory,
} from "./agentBackendClient";

const api = vi.hoisted(() => ({
  request: vi.fn(),
  list: vi.fn(),
  send: vi.fn(),
  openEventStream: vi.fn(),
  openWebSocket: vi.fn(),
}));
vi.mock("@mistyberry/desktop-sdk", () => ({
  createDesktopClient: () => ({ appBackend: api, permissions: {}, intents: api }),
}));

describe("package transport", () => {
  beforeEach(() => {
    vi.stubGlobal("document", { documentElement: { lang: "zh-CN" } });
    api.request.mockResolvedValue({ status: 200, bodyText: "{}" });
  });
  afterEach(() => {
    vi.useRealTimers();
    vi.clearAllMocks();
    vi.unstubAllGlobals();
  });
  it("executes each accepted model turn in an authenticated POST without resending text", async () => {
    const row = { status: "running", engine: "custom", id: "s", turnKey: "2" };
    const response = { status: 200, bodyText: JSON.stringify(row) };
    const input = {
      engine: "custom",
      apiMode: "direct",
      model: "route",
      initialPrompt: "  first ",
    } as const;
    api.request.mockResolvedValueOnce(response);
    await client.devWorkbench.createSession("w", input);
    api.request.mockResolvedValueOnce(response);
    await client.devWorkbench.sendTurn("s", { prompt: "next" });
    api.request.mockResolvedValueOnce(response);
    await client.devWorkbench.dispatchQueuedTurn("s", "q", 1, 1);
    api.request.mockResolvedValueOnce(response);
    await client.devWorkbench.advanceGoal("s", "step", 3, 7, true, 4);
    expect(api.request.mock.calls[6]![0].body).toEqual({ args: ["s", "step", 3, 7, true, 4] });
    expect(api.request.mock.calls[0]![0].body).toEqual({ ...input, workspaceId: "w" });
    expect(api.request.mock.calls.map(([req]) => req.path)).toEqual([
      "/sessions",
      "/sessions/s/run",
      "/sessions/s/turns",
      "/sessions/s/run",
      "/sessions/s/dispatch",
      "/sessions/s/run",
      "/workbench/advanceGoal",
      "/sessions/s/run",
    ]);
    for (const index of [1, 3, 5, 7])
      expect(api.request.mock.calls[index]![0]).toMatchObject({
        method: "POST",
        body: { turnKey: "2" },
      });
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
  it("keeps native history, project pins and live control scoped to their targets", async () => {
    await pinProject("w", 2, true);
    await archivedHistory("w", "next");
    await archiveHistory("w", "thread", "version", false);
    await client.devWorkbench.steerTurn("s", "4", "request", "note");
    await client.devWorkbench.answerInput("s", "question", [["answer"]]);
    await client.devWorkbench.approveAction("s", "a", false);
    expect(api.request.mock.calls.map(([r]) => [r.path, r.body.args])).toEqual([
      ["/workbench/pinProject", ["w", 2, true]],
      ["/workbench/archivedHistory", ["w", "next"]],
      [
        "/workbench/archiveHistory",
        ["w", { externalId: "thread", revision: "version", archived: false }],
      ],
      ["/workbench/steerTurn", ["s", "4", "request", "note"]],
      ["/workbench/answerInput", ["s", "question", [["answer"]]]],
      ["/workbench/approveAction", ["s", "a", false]],
    ]);
  });
  it("passes only the issued review ID to the second MCP change request", async () => {
    api.request
      .mockResolvedValueOnce({ status: 200, bodyText: '{"reviewId":"once"}' })
      .mockResolvedValueOnce({ status: 200, bodyText: '{"reviewId":null}' });
    const review = await client.devWorkbench.changeExtension(
      "w",
      "codex",
      "mcp",
      "docs",
      true,
      null,
    );
    expect(review).toBe("once");
    expect(
      await client.devWorkbench.changeExtension("w", "codex", "mcp", "docs", true, review),
    ).toBeNull();
    expect(api.request.mock.calls[1]![0].body.args).toEqual([
      "w",
      "codex",
      "mcp",
      "docs",
      true,
      "once",
    ]);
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
    api.list.mockResolvedValueOnce([{ appId: "mistyberry-photos" }]);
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
        body: { query: "旅行", requestId: expect.stringMatching(/^[0-9a-f]{32}$/) },
      }),
    );
    expect(api.send).toHaveBeenCalledOnce();
    expect(api.send).toHaveBeenCalledWith({
      appId: "mistyberry-photos",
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
    api.list.mockResolvedValue([{ appId: "mistyberry-photos" }]);
    api.request.mockResolvedValueOnce({ status: 403, bodyText: "{}" });
    await expect(search()).rejects.toMatchObject({ status: 403 });
    api.request.mockResolvedValueOnce({ status: 200, bodyText: '{"reference":"path.jpg"}' });
    await expect(search()).rejects.toThrow("invalid_reference");
    controller.abort();
    await expect(search()).rejects.toMatchObject({ name: "AbortError" });
    expect(api.send).not.toHaveBeenCalled();
  });
  it("recovers a missing reply using the same request id and never replays the search", async () => {
    vi.useFakeTimers();
    vi.stubGlobal("crypto", undefined);
    const reference = "b".repeat(32);
    api.list.mockResolvedValueOnce([{ appId: "mistyberry-photos" }]);
    api.request
      .mockRejectedValueOnce(new TypeError("network"))
      .mockImplementationOnce(({ path }) => ({
        status: 200,
        bodyText: JSON.stringify({
          id: path.split("/").pop(),
          tool: "media.search",
          status: "running",
        }),
      }))
      .mockImplementationOnce(({ path }) => ({
        status: 200,
        bodyText: JSON.stringify({
          id: path.split("/").pop(),
          tool: "media.search",
          status: "succeeded",
          expiresAtMs: Date.now() + 5000,
          reference,
        }),
      }));
    const lookup = openPhotoResults(client, "trip", new AbortController().signal);
    await vi.advanceTimersByTimeAsync(250);
    await lookup;
    const id = api.request.mock.calls[0]![0].body.requestId;
    expect(id).toMatch(/^[0-9a-f]{32}$/);
    expect(
      api.request.mock.calls.slice(1).map(([{ method, path, body }]) => [method, path, body]),
    ).toEqual([
      ["GET", "/receipts/" + id, undefined],
      ["GET", "/receipts/" + id, undefined],
    ]);
    expect(api.send).toHaveBeenCalledExactlyOnceWith({
      appId: "mistyberry-photos",
      intent: "open-results",
      payload: { reference },
    });
    expect(vi.getTimerCount()).toBe(0);
  });
  it("ignores a late POST response after a successful receipt lookup", async () => {
    vi.useFakeTimers();
    let finish!: (result: unknown) => void;
    api.list.mockResolvedValueOnce([{ appId: "mistyberry-photos" }]);
    api.request
      .mockReturnValueOnce(
        new Promise((resolve) => {
          finish = resolve;
        }),
      )
      .mockImplementationOnce(({ path }) => ({
        status: 200,
        bodyText: JSON.stringify({
          id: path.split("/").pop(),
          tool: "media.search",
          status: "succeeded",
          expiresAtMs: Date.now() + 3000,
          reference: "c".repeat(32),
        }),
      }));
    const lookup = openPhotoResults(client, "trip", new AbortController().signal);
    await vi.advanceTimersByTimeAsync(8000);
    await lookup;
    finish({ status: 200, bodyText: JSON.stringify({ reference: "d".repeat(32) }) });
    await vi.runAllTimersAsync();
    expect(api.request).toHaveBeenCalledTimes(2);
    expect(api.send).toHaveBeenCalledExactlyOnceWith({
      appId: "mistyberry-photos",
      intent: "open-results",
      payload: { reference: "c".repeat(32) },
    });
  });
  it.each([
    { status: "failed" },
    { status: "cancelled" },
    { id: "wrong" },
    { tool: "file.locate" },
    { expiresAtMs: 1 },
    { expiresAtMs: undefined },
    { reference: undefined },
    { reference: "invalid" },
  ])("rejects an unusable receipt %j", async (patch) => {
    api.list.mockResolvedValueOnce([{ appId: "mistyberry-photos" }]);
    api.request
      .mockResolvedValueOnce({ status: 504, bodyText: "" })
      .mockImplementationOnce(({ path }) => ({
        status: 200,
        bodyText: JSON.stringify({
          id: path.split("/").pop(),
          tool: "media.search",
          status: "succeeded",
          expiresAtMs: Date.now() + 5000,
          reference: "c".repeat(32),
          ...patch,
        }),
      }));
    await expect(openPhotoResults(client, "trip", new AbortController().signal)).rejects.toThrow();
    expect(api.request).toHaveBeenCalledTimes(2);
    expect(api.send).not.toHaveBeenCalled();
  });
  it("aborts polling on window close without opening Photos", async () => {
    vi.useFakeTimers();
    const controller = new AbortController();
    api.list.mockResolvedValueOnce([{ appId: "mistyberry-photos" }]);
    api.request
      .mockResolvedValueOnce({ status: 200, bodyText: "" })
      .mockImplementationOnce(({ path }) => ({
        status: 200,
        bodyText: JSON.stringify({
          id: path.split("/").pop(),
          tool: "media.search",
          status: "running",
        }),
      }));
    const lookup = openPhotoResults(client, "trip", controller.signal);
    await vi.advanceTimersByTimeAsync(1);
    controller.abort();
    await expect(lookup).rejects.toMatchObject({ name: "AbortError" });
    await vi.runAllTimersAsync();
    expect(api.request).toHaveBeenCalledTimes(2);
    expect(api.send).not.toHaveBeenCalled();
    expect(vi.getTimerCount()).toBe(0);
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
