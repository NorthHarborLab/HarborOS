import { isEntityId, type DesktopDevContainer, type DesktopDevWorkbench } from "@desktop/contracts";
import { parseTerminalTicket } from "../hostTerminal/json";
import { parseContainerBinding, parseWorkspaceContainer } from "./json";

function changed() {
  return Object.assign(new Error("容器已变更，请重新预览"), { status: 409 });
}

function sameContainer(a: DesktopDevContainer, b: DesktopDevContainer) {
  return (
    a.projectId === b.projectId &&
    a.workspaceId === b.workspaceId &&
    a.root === b.root &&
    (a.transport ?? "local") === (b.transport ?? "local") &&
    a.host === b.host &&
    a.containerId === b.containerId &&
    a.directory === b.directory &&
    a.user === b.user &&
    a.revision === b.revision
  );
}

export function createContainerBridge(options: {
  check: (permission: string) => void;
  origin?: () => string;
  post<T>(
    permission: string,
    path: string,
    parse: (value: unknown) => T,
    body?: object,
  ): Promise<T>;
}): Pick<DesktopDevWorkbench, "workspaceContainer" | "containerTerminal"> {
  // 每个工作区独立处理迟到的预览和签票响应，不复用任何授权结果。
  const pending = new Map<string, symbol>();
  const previews = new Map<string, DesktopDevContainer>();
  async function resolve<T>(
    projectId: string,
    workspaceId: string,
    root: string,
    connect: boolean,
    run: (inspect: () => Promise<DesktopDevContainer>, check: () => void) => Promise<T>,
  ) {
    if (!isEntityId(projectId) || !isEntityId(workspaceId)) throw changed();
    const token = Symbol();
    pending.set(workspaceId, token);
    function check() {
      for (const permission of [
        "dev.project/read",
        "dev.project/container",
        "host.docker/read",
        "host.terminal/read",
        "host.terminal/connect",
        ...(connect ? ["host.docker/manage"] : []),
      ])
        options.check(permission);
      if (pending.get(workspaceId) !== token) throw changed();
    }
    async function inspect() {
      check();
      const binding = await options.post(
        "dev.project/container",
        "/api/dev-agent/workspaces/" + workspaceId + "/container",
        (v) => parseContainerBinding(v, projectId, workspaceId, root),
      );
      check();
      if (binding !== "ssh") return binding;
      const remote = await options.post(
        "host.docker/read",
        "/api/host/docker/workspaces/" + workspaceId + "/inspect",
        (v) => parseWorkspaceContainer(v, projectId, workspaceId, root, "ssh"),
      );
      check();
      return remote;
    }
    try {
      const result = await run(inspect, check);
      check();
      return result;
    } finally {
      if (pending.get(workspaceId) === token) pending.delete(workspaceId);
    }
  }
  return {
    workspaceContainer(projectId, workspaceId, root) {
      return resolve(projectId, workspaceId, root, false, async (inspect, check) => {
        const target = await inspect();
        check();
        previews.set(workspaceId, { ...target });
        return target;
      });
    },
    containerTerminal(projectId, workspaceId, root, revision, cols, rows) {
      return resolve(projectId, workspaceId, root, true, async (inspect, check) => {
        const target = await inspect();
        check();
        const preview = previews.get(workspaceId);
        if (target.revision !== revision || (preview && !sameContainer(preview, target)))
          throw changed();
        const remote = target.transport === "ssh";
        const ticket = await options.post(
          "host.docker/manage",
          remote
            ? "/api/host/docker/workspaces/" + workspaceId + "/exec-ticket"
            : "/api/host/docker/containers/" + target.containerId + "/exec-ticket",
          (raw) => parseTerminalTicket(raw, options.origin?.()),
          remote
            ? { revision: target.revision }
            : {
                cols,
                rows,
                shell: "/bin/sh",
                cwd: target.directory,
                user: target.user,
                workspace: { host: target.host, source: target.root, revision },
              },
        );
        check();
        if (
          ticket.title !== "workspace:" + revision ||
          ticket.targetKind !== "docker-exec" ||
          !/^\/api\/host\/terminal\/ws\/[A-Za-z0-9_-]+$/u.test(ticket.wsPath)
        )
          throw new Error("容器终端票据无效");
        const latest = await inspect();
        if (!sameContainer(target, latest)) throw changed();
        return { wsUrl: ticket.wsUrl };
      });
    },
  };
}
