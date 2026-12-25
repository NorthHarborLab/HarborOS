import type {
  DesktopHostDocker,
  DesktopHostDockerContainerAction,
  DesktopHostDockerContainerActionInput,
  DesktopHostDockerContainerQuery,
  DesktopHostDockerContainerSortField,
  DesktopHostDockerExecTicketInput,
  DesktopHostDockerLogsQuery,
  DesktopHostDockerMethod,
  DesktopHostDockerPruneTarget,
  DesktopHostDockerPullImageInput,
  DesktopHostDockerSaveStackInput,
  DesktopHostDockerSortOrder,
  DesktopHostDockerStackAction,
  DesktopHostDockerStartStackJobInput,
} from "@desktop/contracts";

const validSortFields = new Set<DesktopHostDockerContainerSortField>([
  "name",
  "state",
  "cpu",
  "memory",
  "created",
]);

const validSortOrders = new Set<DesktopHostDockerSortOrder>(["asc", "desc"]);

const validContainerActions = new Set<DesktopHostDockerContainerAction>([
  "start",
  "stop",
  "restart",
  "pause",
  "unpause",
  "remove",
]);

const validStackActions = new Set<DesktopHostDockerStackAction>([
  "up",
  "down",
  "restart",
  "pull",
  "stop",
  "start",
]);

const validPruneTargets = new Set<DesktopHostDockerPruneTarget>([
  "containers",
  "images",
  "networks",
  "volumes",
  "build-cache",
  "system",
]);

const containerIdPattern = /^[A-Za-z0-9][A-Za-z0-9_.-]{0,127}$/;
const stackNamePattern = /^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$/;
const jobIdPattern = /^[A-Za-z0-9][A-Za-z0-9_-]{0,127}$/;

function invalid(): Error {
  return Object.assign(new Error("容器管理请求参数无效"), {
    code: "INVALID_ARGUMENT",
    status: 400,
  });
}

function record(value: unknown): Record<string, unknown> {
  if (value === undefined) return {};
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}

function exact(source: Record<string, unknown>, allowed: readonly string[]): void {
  if (Object.keys(source).some((key) => !allowed.includes(key))) throw invalid();
}

function integer(value: unknown, minimum: number, maximum: number): number {
  if (!Number.isSafeInteger(value) || (value as number) < minimum || (value as number) > maximum)
    throw invalid();
  return value as number;
}

function containerId(value: unknown): string {
  if (typeof value !== "string" || !containerIdPattern.test(value) || value.includes(".."))
    throw invalid();
  return value;
}

function stackName(value: unknown): string {
  if (typeof value !== "string" || !stackNamePattern.test(value) || value.includes(".."))
    throw invalid();
  return value;
}

function jobId(value: unknown): string {
  if (typeof value !== "string" || !jobIdPattern.test(value)) throw invalid();
  return value;
}

function imageIdentifier(value: unknown): string {
  if (
    typeof value !== "string" ||
    !value.trim() ||
    value.length > 256 ||
    value.includes("..") ||
    /[\0\r\n\s]/.test(value) ||
    !/^[A-Za-z0-9][A-Za-z0-9._:/@-]{0,255}$/.test(value)
  )
    throw invalid();
  return value;
}

function containerQuery(value: unknown): DesktopHostDockerContainerQuery | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["all", "search", "sortBy", "sortOrder"]);
  const result: DesktopHostDockerContainerQuery = {};
  if (source.all !== undefined) {
    if (typeof source.all !== "boolean") throw invalid();
    result.all = source.all;
  }
  if (source.search !== undefined) {
    if (typeof source.search !== "string" || source.search.length > 200) throw invalid();
    result.search = source.search;
  }
  if (source.sortBy !== undefined) {
    if (
      typeof source.sortBy !== "string" ||
      !validSortFields.has(source.sortBy as DesktopHostDockerContainerSortField)
    )
      throw invalid();
    result.sortBy = source.sortBy as DesktopHostDockerContainerSortField;
  }
  if (source.sortOrder !== undefined) {
    if (
      typeof source.sortOrder !== "string" ||
      !validSortOrders.has(source.sortOrder as DesktopHostDockerSortOrder)
    )
      throw invalid();
    result.sortOrder = source.sortOrder as DesktopHostDockerSortOrder;
  }
  return Object.keys(result).length ? result : undefined;
}

function containerActionInput(value: unknown): DesktopHostDockerContainerActionInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["action", "force", "removeVolumes"]);
  if (
    typeof source.action !== "string" ||
    !validContainerActions.has(source.action as DesktopHostDockerContainerAction)
  )
    throw invalid();
  const result: DesktopHostDockerContainerActionInput = {
    action: source.action as DesktopHostDockerContainerAction,
  };
  if (source.force !== undefined) {
    if (typeof source.force !== "boolean") throw invalid();
    result.force = source.force;
  }
  if (source.removeVolumes !== undefined) {
    if (typeof source.removeVolumes !== "boolean") throw invalid();
    result.removeVolumes = source.removeVolumes;
  }
  return result;
}

function logsQuery(value: unknown): DesktopHostDockerLogsQuery | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["tail", "sinceSeconds", "timestamps", "search"]);
  const result: DesktopHostDockerLogsQuery = {};
  if (source.tail !== undefined) result.tail = integer(source.tail, 1, 5_000);
  if (source.sinceSeconds !== undefined)
    result.sinceSeconds = integer(source.sinceSeconds, 0, 31_536_000);
  if (source.timestamps !== undefined) {
    if (typeof source.timestamps !== "boolean") throw invalid();
    result.timestamps = source.timestamps;
  }
  if (source.search !== undefined) {
    if (typeof source.search !== "string" || source.search.length > 256) throw invalid();
    result.search = source.search;
  }
  return Object.keys(result).length ? result : undefined;
}

function execTicketInput(value: unknown): DesktopHostDockerExecTicketInput | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["shell", "user", "cwd", "cols", "rows"]);
  const result: DesktopHostDockerExecTicketInput = {};
  for (const field of ["shell", "user", "cwd"] as const) {
    if (source[field] !== undefined) {
      const text = source[field];
      if (typeof text !== "string" || !text.trim() || text.length > 256 || /[\0\r\n]/.test(text))
        throw invalid();
      result[field] = text.trim();
    }
  }
  if (source.cols !== undefined) result.cols = integer(source.cols, 10, 1000);
  if (source.rows !== undefined) result.rows = integer(source.rows, 4, 500);
  return Object.keys(result).length ? result : undefined;
}

function saveStackInput(value: unknown): DesktopHostDockerSaveStackInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["content", "envContent"]);
  if (
    typeof source.content !== "string" ||
    !source.content.trim() ||
    source.content.length > 524_288 ||
    source.content.includes("\0")
  )
    throw invalid();
  const result: DesktopHostDockerSaveStackInput = { content: source.content };
  if (source.envContent !== undefined) {
    if (
      source.envContent !== null &&
      (typeof source.envContent !== "string" ||
        source.envContent.length > 131_072 ||
        source.envContent.includes("\0"))
    )
      throw invalid();
    result.envContent = source.envContent;
  }
  return result;
}

function startStackJobInput(value: unknown): DesktopHostDockerStartStackJobInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["action", "removeOrphans", "forceRecreate"]);
  if (
    typeof source.action !== "string" ||
    !validStackActions.has(source.action as DesktopHostDockerStackAction)
  )
    throw invalid();
  const result: DesktopHostDockerStartStackJobInput = {
    action: source.action as DesktopHostDockerStackAction,
  };
  if (source.removeOrphans !== undefined) {
    if (typeof source.removeOrphans !== "boolean") throw invalid();
    result.removeOrphans = source.removeOrphans;
  }
  if (source.forceRecreate !== undefined) {
    if (typeof source.forceRecreate !== "boolean") throw invalid();
    result.forceRecreate = source.forceRecreate;
  }
  return result;
}

function pullImageInput(value: unknown): DesktopHostDockerPullImageInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["reference"]);
  return { reference: imageIdentifier(source.reference) };
}

export async function dispatchHostDocker(
  method: DesktopHostDockerMethod,
  raw: unknown,
  capability?: DesktopHostDocker,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("模块未声明宿主机容器管理能力"), {
      code: "FORBIDDEN",
      status: 403,
    });
  const params = record(raw);
  switch (method) {
    case "hostDocker.overview":
      exact(params, []);
      return capability.overview();
    case "hostDocker.containers": {
      exact(params, ["query"]);
      const query = containerQuery(params.query);
      return query === undefined ? capability.containers() : capability.containers(query);
    }
    case "hostDocker.containerAction":
      exact(params, ["id", "input"]);
      return capability.containerAction(containerId(params.id), containerActionInput(params.input));
    case "hostDocker.containerLogs": {
      exact(params, ["id", "query"]);
      const id = containerId(params.id);
      const query = logsQuery(params.query);
      return query === undefined
        ? capability.containerLogs(id)
        : capability.containerLogs(id, query);
    }
    case "hostDocker.createExecTicket": {
      exact(params, ["id", "input"]);
      const id = containerId(params.id);
      const input = execTicketInput(params.input);
      return input === undefined
        ? capability.createExecTicket(id)
        : capability.createExecTicket(id, input);
    }
    case "hostDocker.stacks":
      exact(params, []);
      return capability.stacks();
    case "hostDocker.readStack":
      exact(params, ["name"]);
      return capability.readStack(stackName(params.name));
    case "hostDocker.saveStack":
      exact(params, ["name", "input"]);
      return capability.saveStack(stackName(params.name), saveStackInput(params.input));
    case "hostDocker.startStackJob":
      exact(params, ["name", "input"]);
      return capability.startStackJob(stackName(params.name), startStackJobInput(params.input));
    case "hostDocker.getStackJob": {
      exact(params, ["jobId", "afterSeq"]);
      const id = jobId(params.jobId);
      const afterSeq =
        params.afterSeq === undefined ? undefined : integer(params.afterSeq, 0, 10_000_000);
      return afterSeq === undefined
        ? capability.getStackJob(id)
        : capability.getStackJob(id, afterSeq);
    }
    case "hostDocker.images":
      exact(params, []);
      return capability.images();
    case "hostDocker.pullImage":
      exact(params, ["input"]);
      return capability.pullImage(pullImageInput(params.input));
    case "hostDocker.getImageJob": {
      exact(params, ["jobId", "afterSeq"]);
      const id = jobId(params.jobId);
      const afterSeq =
        params.afterSeq === undefined ? undefined : integer(params.afterSeq, 0, 10_000_000);
      return afterSeq === undefined
        ? capability.getImageJob(id)
        : capability.getImageJob(id, afterSeq);
    }
    case "hostDocker.removeImage": {
      exact(params, ["id", "force"]);
      const id = imageIdentifier(params.id);
      if (params.force === undefined) return capability.removeImage(id);
      if (typeof params.force !== "boolean") throw invalid();
      return capability.removeImage(id, params.force);
    }
    case "hostDocker.prune": {
      exact(params, ["target"]);
      if (
        typeof params.target !== "string" ||
        !validPruneTargets.has(params.target as DesktopHostDockerPruneTarget)
      )
        throw invalid();
      return capability.prune(params.target as DesktopHostDockerPruneTarget);
    }
    case "hostDocker.networks":
      exact(params, []);
      return capability.networks();
    case "hostDocker.volumes":
      exact(params, []);
      return capability.volumes();
    default:
      throw invalid();
  }
}
