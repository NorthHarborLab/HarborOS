import type {
  DesktopDevContainer,
  DesktopDevWorkbench,
  DesktopTerminalClientFrame,
} from "@mistyberry/desktop-sdk";

export interface TerminalTarget {
  container?: DesktopDevContainer;
  projectId: string;
  id: string;
  root: string;
}
export type TerminalPhase = "connecting" | "ready" | "closed";
export function matchesContainer(target: TerminalTarget, row: DesktopDevContainer) {
  return (
    (row.transport === undefined || row.transport === "local" || row.transport === "ssh") &&
    target.id === row.workspaceId &&
    target.projectId === row.projectId &&
    target.root === row.root
  );
}

function sameContainer(target: TerminalTarget, preview: DesktopDevContainer) {
  const current = target.container;
  return (
    !!current &&
    matchesContainer(target, current) &&
    matchesContainer(target, preview) &&
    (current.transport ?? "local") === (preview.transport ?? "local") &&
    current.host === preview.host &&
    current.directory === preview.directory &&
    current.user === preview.user &&
    current.containerId === preview.containerId &&
    current.revision === preview.revision
  );
}

interface Screen {
  size(): { cols: number; rows: number };
  output(text: string): void;
  state(phase: TerminalPhase, notice: string): void;
  error?(message: string): void;
}
type Port = Pick<
  WebSocket,
  "readyState" | "close" | "send" | "onmessage" | "onerror" | "onclose" | "bufferedAmount"
>;

export function startTerminal(
  target: TerminalTarget,
  api: Pick<DesktopDevWorkbench, "workspaceTerminal" | "containerTerminal">,
  screen: Screen,
  open: (url: string) => Port = (url) => new WebSocket(url),
) {
  let socket: Port | undefined;
  let phase: TerminalPhase = "connecting";
  let ping: ReturnType<typeof setInterval> | undefined;
  let lastReply = 0;
  function shutdown(reason: string, failed = true) {
    if (phase === "closed") return;
    phase = "closed";
    clearTimeout(timeout);
    clearInterval(ping);
    if (socket) {
      socket.onmessage = null;
      socket.onerror = null;
      socket.onclose = null;
      socket.close();
      socket = undefined;
    }
    screen.state(phase, reason);
    if (failed) screen.error?.(reason);
  }
  const timeout = setTimeout(() => shutdown("连接超时"), 45000);
  function send(frame: DesktopTerminalClientFrame): boolean {
    if (phase !== "ready" || !socket || socket.readyState !== 1) return false;
    if (socket.bufferedAmount > 1024 * 1024) {
      shutdown("发送队列过长，已断开");
      return false;
    }
    try {
      socket.send(JSON.stringify(frame));
      return phase === "ready" && socket.readyState === 1;
    } catch {
      shutdown("终端发送失败");
      return false;
    }
  }
  function resize() {
    const { cols, rows } = screen.size();
    send({ type: "resize", cols, rows });
  }
  function receive(raw: unknown) {
    if (phase === "closed") return;
    if (typeof raw !== "string") return shutdown("终端帧无效");
    let value: unknown;
    try {
      value = JSON.parse(raw);
    } catch {
      return shutdown("终端帧无效");
    }
    if (!value || typeof value !== "object" || !("type" in value)) return shutdown("终端帧无效");
    if (value.type === "error") return shutdown("终端启动或运行失败");
    if (value.type === "exit") {
      const code =
        "exitCode" in value && typeof value.exitCode === "number" ? value.exitCode : null;
      return shutdown(code === null ? "终端已退出" : "已退出 · " + code, false);
    }
    if (value.type === "ready" && phase === "connecting") {
      clearTimeout(timeout);
      phase = "ready";
      lastReply = Date.now();
      ping = setInterval(() => {
        if (Date.now() - lastReply > 75000) shutdown("终端心跳超时");
        else send({ type: "ping", timestamp: Date.now() });
      }, 20000);
      screen.state(phase, "已连接");
      resize();
      return;
    }
    if (phase === "ready") {
      if (value.type === "pong") {
        lastReply = Date.now();
        return;
      }
      if (value.type === "output" && "data" in value && typeof value.data === "string") {
        screen.output(value.data);
        return;
      }
    }
    shutdown("终端协议异常");
  }
  async function connect() {
    const { cols, rows } = screen.size();
    try {
      const container = target.container ? { ...target.container } : undefined;
      if (container && !matchesContainer(target, container)) return shutdown("容器工作区已变化");
      // Agent 已经通过宿主打开单次票据对应的连接，Code 仅返回待连接的地址。
      const ticket: { wsUrl: string; socket?: Port } = container
        ? await api.containerTerminal(
            target.projectId,
            target.id,
            target.root,
            container.revision,
            cols,
            rows,
          )
        : await api.workspaceTerminal(target.projectId, target.id, target.root, cols, rows);
      if (phase === "closed" || (container && !sameContainer(target, container))) {
        ticket.socket?.close();
        return shutdown("容器目标已变化，请关闭后重新预览");
      }
      socket = ticket.socket ?? open(ticket.wsUrl);
      socket.onmessage = (e) => receive(e.data);
      socket.onclose = () => shutdown("连接已断开");
      socket.onerror = () => shutdown("终端连接失败");
    } catch (error) {
      const status = error && typeof error === "object" && "status" in error ? error.status : 0;
      shutdown(
        status === 403
          ? "没有工作区终端权限"
          : status === 409
            ? target.container
              ? "容器或挂载已变化，请关闭后重新预览"
              : "工作区已变化，请刷新项目"
            : target.container?.transport === "ssh"
              ? "远程容器连接失败，请核对宿主和 SSH 授权"
              : "无法连接，请检查宿主机和终端权限",
      );
    }
  }
  void connect();
  return {
    dispose: () => shutdown("已断开", false),
    resize,
    // 仅说明所有帧交给了当前连接, 不代表调试器接受命令。
    input(data: string): boolean {
      if (phase !== "ready" || !data) return false;
      // 控制 JSON 转义后的帧大小, 不拆开 UTF-16 代理对
      for (let start = 0; start < data.length && phase === "ready";) {
        let end = Math.min(start + 32000, data.length);
        if (end < data.length && /[\ud800-\udbff]/u.test(data[end - 1]!)) end--;
        if (!send({ type: "input", data: data.slice(start, end) })) return false;
        start = end;
      }
      return true;
    },
  };
}
