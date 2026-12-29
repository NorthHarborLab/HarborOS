import { describe, expect, it, vi } from "vitest";
import { startTerminal } from "../helpers/workspaceTerminal";

function connect() {
  const socket = {
    close: vi.fn(),
    send: vi.fn(),
    onmessage: null,
    onerror: null,
    onclose: null,
    readyState: 1,
    bufferedAmount: 0,
  };
  const open = vi.fn(() => socket);
  const ticket = Promise.resolve({ wsUrl: "ws://localhost/terminal", socket });
  const terminal = startTerminal(
    { projectId: "project", id: "workspace", root: "/workspace" },
    { workspaceTerminal: () => ticket, containerTerminal: vi.fn() },
    { size: () => ({ cols: 80, rows: 24 }), state: vi.fn(), output: vi.fn() },
    open,
  );
  return { socket, open, ticket, terminal };
}

describe("ticketed workspace terminal", () => {
  it("reuses a socket opened by the host without redeeming the ticket twice", async () => {
    const { socket, open, ticket, terminal } = connect();
    await ticket;
    expect(open).not.toHaveBeenCalled();
    expect(socket.onmessage).toBeTypeOf("function");
    terminal.dispose();
    expect(socket.close).toHaveBeenCalledOnce();
  });

  it("closes a late host socket after the terminal is disposed", async () => {
    const { socket, open, ticket, terminal } = connect();
    terminal.dispose();
    await ticket;
    expect(open).not.toHaveBeenCalled();
    expect(socket.onmessage).toBeNull();
    expect(socket.close).toHaveBeenCalledOnce();
  });
});
