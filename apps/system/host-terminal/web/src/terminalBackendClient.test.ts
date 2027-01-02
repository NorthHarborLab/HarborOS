import { describe, expect, it, vi } from "vitest";
import { createTerminalClient } from "./terminalBackendClient";

const { request, createStreamTicket, opened } = vi.hoisted(() => ({
  request: vi.fn(),
  createStreamTicket: vi.fn(),
  opened: vi.fn(),
}));

vi.mock("@mistyberry/desktop-sdk", () => ({
  createDesktopClient: () => ({
    appBackend: { request, createStreamTicket },
    ready: async () => ({ params: { intent: "open-local-cwd", filePath: "/home/test" } }),
    onWindowOpened: opened,
    intents: { onReceive: () => vi.fn() },
  }),
}));

describe("terminal app backend", () => {
  it("exchanges the app ticket through the stream bridge and retains the app metadata", async () => {
    const client = createTerminalClient();
    const input = { targetKind: "local" } as const;
    const response = { ticket: "app", title: "title", targetKind: "local", expiresAt: "later" };
    request.mockResolvedValueOnce({ status: 200, bodyText: JSON.stringify(response) });
    const wsUrl = "wss://desktop.example/stream/outer";
    createStreamTicket.mockResolvedValueOnce({ ticket: "outer", wsUrl });
    expect(await client.hostTerminal.createTicket(input)).toEqual({
      ...response,
      wsPath: wsUrl,
      wsUrl,
    });
    expect(request).toHaveBeenCalledWith({ method: "POST", path: "/ticket", body: input });
    expect(createStreamTicket).toHaveBeenCalledWith({ path: "/ws", query: { ticket: "app" } });
    expect(client.hostTerminal.createTicket).toBe(client.hostTerminal.createTerminalTicket);
  });

  it("uses direct downloads and keeps remote paths in the stream query", async () => {
    const client = createTerminalClient();
    const directUrl = "https://desktop.example/stream/file";
    createStreamTicket.mockResolvedValueOnce({ ticket: "file", directUrl, expiresAtMs: 1000 });
    const ticket = await client.hostSftp.createDownloadTicket("a/b", "/a b.txt");
    expect(createStreamTicket).toHaveBeenLastCalledWith({
      path: "/sftp/hosts/a%2Fb/download",
      query: { path: "/a b.txt" },
    });
    expect(ticket).toMatchObject({ downloadUrl: directUrl, directUrl, fileName: "a b.txt" });
  });

  it("preserves structured errors for elevation", async () => {
    request.mockResolvedValueOnce({ status: 403, bodyText: '{"code":"sudo_elevation_required"}' });
    await expect(
      createTerminalClient().hostTerminal.createTicket({ targetKind: "local", sudo: true }),
    ).rejects.toMatchObject({ status: 403, code: "sudo_elevation_required" });
  });

  it("normalizes directory handlers at launch and on repeated opens", async () => {
    const client = createTerminalClient();
    expect((await client.ready()).params).toMatchObject({ cwd: "/home/test" });
    const listener = vi.fn();
    client.onWindowOpened(listener);
    opened.mock.calls[0]![0]({ intent: "open-remote-files", filePath: "/home/test/files" });
    expect(listener).toHaveBeenCalledWith(
      expect.objectContaining({ localPath: "/home/test/files" }),
    );
  });
});
