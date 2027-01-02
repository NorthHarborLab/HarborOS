import { t } from "./i18n";
import type {
  createDesktopClient,
  DesktopHostDockerContainerActionInput,
  DesktopHostDockerContainerQuery,
  DesktopHostDockerExecTicketInput,
  DesktopHostDockerLogsQuery,
  DesktopHostDockerPruneTarget,
  DesktopHostDockerPullImageInput,
  DesktopHostDockerSaveStackInput,
  DesktopHostDockerStackSummary,
  DesktopHostDockerStartStackJobInput,
  DesktopSudoStatus,
  DesktopAppBackendRequest,
  DesktopHostDocker,
} from "@mistyberry/desktop-sdk";
import { executeWithSudoAutoElevation } from "./helpers";

export type DesktopClientInstance = ReturnType<typeof createDesktopClient>;

export interface HostDockerModuleApiOptions {
  client: DesktopClientInstance;
  isCurrentlyElevated: () => boolean;
  onSudoStatus: (status: DesktopSudoStatus) => void;
}

export function createHostDockerModuleApi(options: HostDockerModuleApiOptions) {
  const { client } = options;

  function withSudo<T>(reason: string, operation: () => Promise<T>): Promise<T> {
    return executeWithSudoAutoElevation({
      isCurrentlyElevated: options.isCurrentlyElevated,
      requestElevation: (msg) => client.sudo.requestElevation(msg),
      onElevated: options.onSudoStatus,
      reason,
      operation,
    });
  }

  async function request<T>(
    path: string,
    options: Omit<DesktopAppBackendRequest, "path"> = {},
  ): Promise<T> {
    const response = await client.appBackend.request({
      path,
      ...options,
      headers: { "Accept-Language": globalThis.document?.documentElement.lang || "zh-CN" },
    });
    if (response.status < 200 || response.status >= 300) {
      let detail: { code?: string; message?: string } = {};
      try {
        detail = JSON.parse(response.bodyText);
      } catch {
        /* Plain gateway error */
      }
      throw Object.assign(new Error(detail.message || `HTTP ${response.status}`), {
        status: response.status,
        code: detail.code,
      });
    }
    return response.json<T>();
  }

  const segment = encodeURIComponent;
  const docker: Omit<DesktopHostDocker, "createExecTicket"> = {
    overview: () => request("/overview"),
    containers: (query) => request("/containers", { query: { ...query } }),
    containerLogs: (id, query) =>
      request(`/containers/${segment(id)}/logs`, { query: { ...query } }),
    containerAction: (id, body) =>
      request(`/containers/${segment(id)}/action`, { method: "POST", body }),
    stacks: () => request("/stacks"),
    readStack: (name) => request(`/stacks/${segment(name)}`),
    saveStack: (name, body) => request(`/stacks/${segment(name)}`, { method: "PUT", body }),
    startStackJob: (name, body) =>
      request(`/stacks/${segment(name)}/jobs`, { method: "POST", body }),
    getStackJob: (id, afterSeq) => request(`/jobs/${segment(id)}`, { query: { afterSeq } }),
    images: () => request("/images"),
    pullImage: (body) => request("/images/pull", { method: "POST", body }),
    getImageJob: (id, afterSeq) => request(`/jobs/${segment(id)}`, { query: { afterSeq } }),
    removeImage: (id, force) =>
      request(`/images/${segment(id)}`, { method: "DELETE", query: { force } }),
    prune: (target) => request(`/prune/${segment(target)}`, { method: "POST" }),
    networks: () => request("/networks"),
    volumes: () => request("/volumes"),
  };

  return {
    followLogs: (id: string, query: DesktopHostDockerLogsQuery) =>
      client.appBackend.openEventStream(`/containers/${segment(id)}/logs/stream`, {
        query: { ...query },
      }),
    importCompose: (token: string) =>
      request<{ content: string }>("/compose/import", { method: "POST", body: { token } }),
    overview: () => docker.overview(),
    containers: (query?: DesktopHostDockerContainerQuery) => docker.containers(query),
    containerLogs: (id: string, query?: DesktopHostDockerLogsQuery) =>
      docker.containerLogs(id, query),
    containerAction: (id: string, label: string, input: DesktopHostDockerContainerActionInput) =>
      withSudo(t("执行 Docker 容器操作：{0} ({1})", label, id), () =>
        docker.containerAction(id, input),
      ),
    openTerminal: (id: string, name: string, input?: DesktopHostDockerExecTicketInput) =>
      withSudo(t("打开容器交互式终端：{0} ({1})", name, input?.shell ?? "/bin/sh"), () =>
        client.appBackend.openWebSocket(`/containers/${segment(id)}/terminal`, {
          query: { ...input },
        }),
      ),
    stacks: () => docker.stacks(),
    readStack: (name: string) => docker.readStack(name),
    saveStack: (name: string, input: DesktopHostDockerSaveStackInput) =>
      withSudo(t("保存 Docker Compose 编排栈：{0}", name), () => docker.saveStack(name, input)),
    importStack: (target: DesktopHostDockerStackSummary, input: DesktopHostDockerSaveStackInput) =>
      withSudo(t("导入 Compose 项目 {0}，仅保存编排文件", target.name), async () => {
        // Check again after elevation, including a retry following an expired sudo session.
        const current = (await docker.stacks()).find((stack) => stack.name === target.name);
        if (
          target.managed ||
          !current ||
          current.managed ||
          current.directory !== target.directory
        ) {
          throw new Error(t("项目已纳管、已移除或保存目录有变化，请刷新项目列表后重试。"));
        }
        return docker.saveStack(target.name, input);
      }),
    startStackJob: (
      name: string,
      actionLabel: string,
      input: DesktopHostDockerStartStackJobInput,
    ) =>
      withSudo(t("执行 Compose 编排操作：{0} ({1})", name, actionLabel), () =>
        docker.startStackJob(name, input),
      ),
    getStackJob: (jobId: string, afterSeq?: number) => docker.getStackJob(jobId, afterSeq),
    images: () => docker.images(),
    pullImage: (input: DesktopHostDockerPullImageInput) =>
      withSudo(t("拉取 Docker 镜像：{0}", input.reference), () => docker.pullImage(input)),
    getImageJob: (jobId: string, afterSeq?: number) => docker.getImageJob(jobId, afterSeq),
    removeImage: (id: string, label: string, force?: boolean) =>
      withSudo(t("删除 Docker 镜像：{0}", label), () => docker.removeImage(id, force)),
    prune: (target: DesktopHostDockerPruneTarget, label: string) =>
      withSudo(t("清理闲置 Docker 资源：{0}", label), () => docker.prune(target)),
    networks: () => docker.networks(),
    volumes: () => docker.volumes(),
  };
}

export type HostDockerModuleApi = ReturnType<typeof createHostDockerModuleApi>;
