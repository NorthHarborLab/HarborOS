import type {
  DesktopHostMonitor,
  DesktopHostMonitorMethod,
  DesktopHostMonitorSnapshotQuery,
  DesktopHostProcessSortField,
  DesktopHostProcessSortOrder,
  DesktopHostSetProcessPriorityInput,
  DesktopHostTerminateProcessInput,
  DesktopHostToggleStartupInput,
} from "@desktop/contracts";

const validSortFields = new Set<DesktopHostProcessSortField>([
  "cpu",
  "memory",
  "disk",
  "pid",
  "name",
  "threads",
]);

const validSortOrders = new Set<DesktopHostProcessSortOrder>(["asc", "desc"]);

function invalid(): Error {
  return Object.assign(new Error("MistyBerry Resources 监控请求参数无效"), {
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

function processId(value: unknown): number {
  return integer(value, 1, 2_147_483_647);
}

function serviceUnitName(value: unknown): string {
  if (
    typeof value !== "string" ||
    !value.trim() ||
    value.length > 256 ||
    /[\0/\s]|(?:\.\.)/.test(value) ||
    !value.endsWith(".service")
  )
    throw invalid();
  return value;
}

export function snapshotQuery(value: unknown): DesktopHostMonitorSnapshotQuery | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["search", "user", "state", "sortBy", "sortOrder", "limit"]);
  const result: DesktopHostMonitorSnapshotQuery = {};
  if (source.search !== undefined) {
    if (typeof source.search !== "string" || source.search.length > 200) throw invalid();
    result.search = source.search;
  }
  if (source.user !== undefined) {
    if (typeof source.user !== "string" || source.user.length > 128 || /[\0/]/.test(source.user))
      throw invalid();
    result.user = source.user;
  }
  if (source.state !== undefined) {
    if (typeof source.state !== "string" || source.state.length > 64 || /[\0\s]/.test(source.state))
      throw invalid();
    result.state = source.state;
  }
  if (source.sortBy !== undefined) {
    if (
      typeof source.sortBy !== "string" ||
      !validSortFields.has(source.sortBy as DesktopHostProcessSortField)
    )
      throw invalid();
    result.sortBy = source.sortBy as DesktopHostProcessSortField;
  }
  if (source.sortOrder !== undefined) {
    if (
      typeof source.sortOrder !== "string" ||
      !validSortOrders.has(source.sortOrder as DesktopHostProcessSortOrder)
    )
      throw invalid();
    result.sortOrder = source.sortOrder as DesktopHostProcessSortOrder;
  }
  if (source.limit !== undefined) result.limit = integer(source.limit, 1, 5_000);
  return Object.keys(result).length ? result : undefined;
}

function terminateInput(value: unknown): DesktopHostTerminateProcessInput | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["force", "sudo"]);
  const result: DesktopHostTerminateProcessInput = {};
  if (source.force !== undefined) {
    if (typeof source.force !== "boolean") throw invalid();
    result.force = source.force;
  }
  if (source.sudo !== undefined) {
    if (typeof source.sudo !== "boolean") throw invalid();
    result.sudo = source.sudo;
  }
  return Object.keys(result).length ? result : undefined;
}

function priorityInput(value: unknown): DesktopHostSetProcessPriorityInput {
  if (value === undefined) throw invalid();
  const source = record(value);
  exact(source, ["nice", "sudo"]);
  const nice = integer(source.nice, -20, 19);
  const result: DesktopHostSetProcessPriorityInput = { nice };
  if (source.sudo !== undefined) {
    if (typeof source.sudo !== "boolean") throw invalid();
    result.sudo = source.sudo;
  }
  return result;
}

function toggleStartupInput(value: unknown): DesktopHostToggleStartupInput {
  if (value === undefined) throw invalid();
  const source = record(value);
  exact(source, ["enabled"]);
  if (typeof source.enabled !== "boolean") throw invalid();
  return { enabled: source.enabled };
}

export async function dispatchHostMonitor(
  method: DesktopHostMonitorMethod,
  raw: unknown,
  capability?: DesktopHostMonitor,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("模块未声明 MistyBerry Resources 监控能力"), {
      code: "FORBIDDEN",
      status: 403,
    });
  const params = record(raw);
  switch (method) {
    case "hostMonitor.snapshot": {
      exact(params, ["query"]);
      const query = snapshotQuery(params.query);
      return query === undefined ? capability.snapshot() : capability.snapshot(query);
    }
    case "hostMonitor.history": {
      exact(params, ["seconds"]);
      if (typeof capability.history !== "function") {
        return { nowMs: Date.now(), intervalMs: 1000, capacitySeconds: 300, points: [] };
      }
      if (params.seconds === undefined) return capability.history();
      return capability.history(integer(params.seconds, 10, 300));
    }
    case "hostMonitor.processDetail":
      exact(params, ["pid"]);
      return capability.processDetail(processId(params.pid));
    case "hostMonitor.terminateProcess": {
      exact(params, ["pid", "input"]);
      const pid = processId(params.pid);
      const input = terminateInput(params.input);
      return input === undefined
        ? capability.terminateProcess(pid)
        : capability.terminateProcess(pid, input);
    }
    case "hostMonitor.setProcessPriority":
      exact(params, ["pid", "input"]);
      return capability.setProcessPriority(processId(params.pid), priorityInput(params.input));
    case "hostMonitor.startupItems":
      exact(params, []);
      return capability.startupItems();
    case "hostMonitor.toggleStartup":
      exact(params, ["unitName", "input"]);
      return capability.toggleStartup(
        serviceUnitName(params.unitName),
        toggleStartupInput(params.input),
      );
    default:
      throw invalid();
  }
}
