import type { DesktopHostDocker, DesktopHostDockerMethod } from "@desktop/contracts";

const defined = <T extends object>(value: T): T =>
  Object.fromEntries(Object.entries(value).filter(([, item]) => item !== undefined)) as T;

export function createHostDockerClient(
  call: <T>(method: DesktopHostDockerMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopHostDocker {
  return {
    overview: () => call("hostDocker.overview", {}),
    containers: (query) =>
      call("hostDocker.containers", query === undefined ? {} : { query: defined({ ...query }) }),
    containerAction: (id, input) =>
      call("hostDocker.containerAction", { id, input: defined({ ...input }) }, 60_000),
    containerLogs: (id, query) =>
      call(
        "hostDocker.containerLogs",
        query === undefined ? { id } : { id, query: defined({ ...query }) },
      ),
    createExecTicket: (id, input) =>
      call(
        "hostDocker.createExecTicket",
        input === undefined ? { id } : { id, input: defined({ ...input }) },
        30_000,
      ),
    stacks: () => call("hostDocker.stacks", {}),
    readStack: (name) => call("hostDocker.readStack", { name }),
    saveStack: (name, input) =>
      call("hostDocker.saveStack", { name, input: defined({ ...input }) }),
    startStackJob: (name, input) =>
      call("hostDocker.startStackJob", { name, input: defined({ ...input }) }, 60_000),
    getStackJob: (jobId, afterSeq) =>
      call("hostDocker.getStackJob", afterSeq === undefined ? { jobId } : { jobId, afterSeq }),
    images: () => call("hostDocker.images", {}),
    pullImage: (input) => call("hostDocker.pullImage", { input: defined({ ...input }) }, 60_000),
    getImageJob: (jobId, afterSeq) =>
      call("hostDocker.getImageJob", afterSeq === undefined ? { jobId } : { jobId, afterSeq }),
    removeImage: (id, force) =>
      call("hostDocker.removeImage", force === undefined ? { id } : { id, force }, 60_000),
    prune: (target) => call("hostDocker.prune", { target }, 120_000),
    networks: () => call("hostDocker.networks", {}),
    volumes: () => call("hostDocker.volumes", {}),
  };
}
