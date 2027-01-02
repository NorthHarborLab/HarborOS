import { afterEach, describe, expect, it, vi } from "vitest";
import type { DesktopDevContainer } from "@mistyberry/desktop-sdk";
import { matchesContainer, startTerminal } from "./helpers/workspaceTerminal";

function setup() {
  const target = { id: "2", projectId: "1", root: "/repo" };
  const api = {
    containerTerminal: vi.fn(async () => ({ wsUrl: "ws://localhost/container" })),
    workspaceTerminal: vi.fn(async () => ({ wsUrl: "ws://localhost/terminal" })),
  };
  const screen = { size: () => ({ cols: 100, rows: 25 }), output: vi.fn(), state: vi.fn() };
  const socket = {
    readyState: 1,
    bufferedAmount: 0,
    close: vi.fn(),
    send: vi.fn<(data: string) => void>(),
    onmessage: null as ((e: MessageEvent<string>) => void) | null,
    onclose: null,
    onerror: null,
  };
  const open = vi.fn(() => socket);
  const start = () => startTerminal(target, api, screen, open);
  const receive = (body: object) =>
    socket.onmessage?.(new MessageEvent("message", { data: JSON.stringify(body) }));
  return { api, screen, socket, open, start, receive };
}
afterEach(() => vi.useRealTimers());
describe("工作区终端", () => {
  it("容器票据绑定当前工作树和预览，失败后不回落到本机", async () => {
    const f = setup();
    const container = {
      workspaceId: "2",
      projectId: "1",
      host: "test",
      root: "/repo",
      directory: "/src",
      user: "1000:1000",
      containerId: "b".repeat(64),
      revision: "A".repeat(64),
    };
    const start = (id: string) =>
      startTerminal({ id, projectId: "1", root: "/repo", container }, f.api, f.screen, f.open);
    start("3");
    expect(f.api.containerTerminal).not.toHaveBeenCalled();
    f.api.containerTerminal.mockRejectedValueOnce({ status: 409 });
    start("2");
    await Promise.resolve();
    expect(f.open).not.toHaveBeenCalled();
    expect(f.api.containerTerminal).toHaveBeenCalledWith(
      "1",
      "2",
      "/repo",
      container.revision,
      100,
      25,
    );
    const port = start("2");
    await Promise.resolve();
    expect(f.open).toHaveBeenCalledWith("ws://localhost/container");
    expect(f.api.workspaceTerminal).not.toHaveBeenCalled();
    port.dispose();
    expect(f.socket.close).toHaveBeenCalled();
  });

  const preview: DesktopDevContainer = {
    workspaceId: "2",
    projectId: "1",
    host: "build-2",
    root: "/repo",
    directory: "/work/tree",
    user: "1000:1000",
    containerId: "c".repeat(64),
    revision: "F".repeat(64),
    transport: "ssh",
  };
  const scope = { id: "2", projectId: "1", root: "/repo" };
  it("只接受当前工作区的本机或远程 SSH 预览", () => {
    expect(matchesContainer(scope, preview)).toBe(true);
    expect(matchesContainer(scope, { ...preview, transport: "local" })).toBe(true);
    expect(matchesContainer(scope, { ...preview, transport: JSON.parse('"other"') })).toBe(false);
    expect(matchesContainer(scope, { ...preview, projectId: "3" })).toBe(false);
    expect(matchesContainer(scope, { ...preview, root: "/other" })).toBe(false);
  });

  it("远程终端只提交工作区和预览版本，不接受浏览器指定的 SSH 目标", async () => {
    const f = setup();
    const port = startTerminal({ ...scope, container: preview }, f.api, f.screen, f.open);
    await Promise.resolve();
    expect(f.api.containerTerminal.mock.calls).toEqual([
      ["1", "2", "/repo", preview.revision, 100, 25],
    ]);
    expect(f.open).toHaveBeenCalledWith("ws://localhost/container");
    expect(f.api.workspaceTerminal).not.toHaveBeenCalled();
    port.dispose();
  });
  it.each([
    { transport: "local" as const },
    { host: "build-3" },
    { user: "1001:1001" },
    { directory: "/other" },
    { revision: "D".repeat(64) },
    { containerId: "a".repeat(64) },
  ])("等待票据时容器目标变化，丢弃迟到票据 %o", async (changes) => {
    const f = setup();
    const target = { ...scope, container: { ...preview } };
    startTerminal(target, f.api, f.screen, f.open);
    Object.assign(target.container, changes);
    await Promise.resolve();
    expect(f.open).not.toHaveBeenCalled();
    expect(f.api.workspaceTerminal).not.toHaveBeenCalled();
    expect(f.screen.state).toHaveBeenLastCalledWith("closed", expect.stringContaining("重新预览"));
  });
  it("撤权关闭后不再接收远程票据", async () => {
    const f = setup();
    const port = startTerminal({ ...scope, container: preview }, f.api, f.screen, f.open);
    port.dispose();
    await Promise.resolve();
    expect(f.open).not.toHaveBeenCalled();
    expect(port.input("test")).toBe(false);
  });
  it("远程服务离线不向本地重发，不回显服务端消息", async () => {
    const f = setup();
    f.api.containerTerminal.mockRejectedValueOnce({ status: 503, message: "private" });
    startTerminal({ ...scope, container: preview }, f.api, f.screen, f.open);
    await Promise.resolve();
    expect(f.screen.state).toHaveBeenLastCalledWith(
      "closed",
      "远程容器连接失败，请核对宿主和 SSH 授权",
    );
    expect(f.open).not.toHaveBeenCalled();
    expect(f.api.workspaceTerminal).not.toHaveBeenCalled();
  });
  it("关闭后丢弃迟到的票据，不把旧输入带入新会话", async () => {
    const f = setup();
    const term = f.start();
    term.dispose();
    await Promise.resolve();
    expect(f.open).not.toHaveBeenCalled();
    expect(f.api.workspaceTerminal).toHaveBeenCalledWith("1", "2", "/repo", 100, 25);
  });
  it("只在就绪后收发数据、同步窗口尺寸，退出后停止输入和心跳", async () => {
    vi.useFakeTimers();
    const f = setup(),
      term = f.start();
    await Promise.resolve();
    expect(term.input("before")).toBe(false);
    expect(f.socket.send).not.toHaveBeenCalled();
    f.receive({ type: "ready" });
    f.receive({ type: "output", data: "hello" });
    expect(f.screen.output).toHaveBeenCalledWith("hello");
    expect(f.socket.send).toHaveBeenCalledWith('{"type":"resize","cols":100,"rows":25}');
    expect(term.input("pwd\r")).toBe(true);
    expect(f.socket.send).toHaveBeenCalledWith(JSON.stringify({ type: "input", data: "pwd\r" }));
    vi.advanceTimersByTime(20000);
    expect(f.socket.send).toHaveBeenCalledTimes(3);
    f.receive({ type: "exit", exitCode: 0 });
    expect(term.input("after")).toBe(false);
    expect(f.screen.state).toHaveBeenLastCalledWith("closed", "已退出 · 0");
    expect(f.socket.send).toHaveBeenCalledTimes(3);
    expect(f.socket.close).toHaveBeenCalledOnce();
    expect(vi.getTimerCount()).toBe(0);
  });
  it("保持 UTF-16 代理对完整，发送拥堵时终止连接", async () => {
    const f = setup(),
      term = f.start();
    await Promise.resolve();
    f.receive({ type: "ready" });
    const input = "a".repeat(31999) + "🍃" + "中".repeat(22000);
    expect(term.input(input)).toBe(true);
    const parts = f.socket.send.mock.calls.slice(1).map(([data]) => String(JSON.parse(data).data));
    expect(parts[0]?.length).toBe(31999);
    expect(parts.join("")).toBe(input);
    f.socket.bufferedAmount = 2000000;
    term.resize();
    expect(f.socket.close).toHaveBeenCalledOnce();
  });
  it("未连接、发送失败和分片中断都不能标记为已发送", async () => {
    const f = setup();
    const port = f.start();
    await Promise.resolve();
    f.receive({ type: "ready" });
    f.socket.readyState = 2;
    expect(port.input("break 8\r")).toBe(false);
    f.socket.readyState = 1;
    f.socket.send
      .mockImplementationOnce(() => {})
      .mockImplementationOnce(() => {
        throw Error("closed");
      });
    expect(port.input("a".repeat(32001))).toBe(false);
    expect(f.socket.close).toHaveBeenCalledOnce();
    expect(f.screen.state).toHaveBeenLastCalledWith("closed", "终端发送失败");
  });
  it("忽略票据错误中的敏感正文，协议异常和心跳超时都释放连接", async () => {
    vi.useFakeTimers();
    const f = setup();
    f.api.workspaceTerminal.mockRejectedValueOnce({ status: 403, message: "private" });
    f.start();
    await Promise.resolve();
    expect(f.screen.state).toHaveBeenCalledWith("closed", "没有工作区终端权限");
    f.start();
    await Promise.resolve();
    f.receive({ type: "bad" });
    expect(f.socket.close).toHaveBeenCalledOnce();
    f.start();
    await Promise.resolve();
    f.receive({ type: "ready" });
    vi.advanceTimersByTime(80000);
    expect(f.socket.close).toHaveBeenCalledTimes(2);
    expect(vi.getTimerCount()).toBe(0);
  });
});
