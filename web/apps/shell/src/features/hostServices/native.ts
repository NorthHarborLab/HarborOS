import { hostRequest, type HostAccess } from "../hostShared/access";

export interface ActionResult {
  ok: boolean;
  target: string;
  action: string;
  exitCode: number;
  output: string;
  durationMs: number;
}
export function ensureSuccess(result: ActionResult) {
  if (!result.ok)
    throw Object.assign(new Error(result.output || "host_action_failed"), {
      code: "host_action_failed",
      exitCode: result.exitCode,
    });
}
export function unavailable(): Promise<never> {
  return Promise.reject(
    Object.assign(new Error("unsupported_operation"), { code: "UNSUPPORTED", status: 501 }),
  );
}
export function required<T>(value: T | undefined): T {
  if (value === undefined)
    throw Object.assign(new Error("not_found"), { code: "not_found", status: 404 });
  return value;
}
export function nativeClient(options: HostAccess, resource: string) {
  const send = hostRequest(options, resource);
  const can = (action: string) =>
    !options.signal.aborted && options.active() && options.can(resource + "/" + action);
  function check(action = "read") {
    if (!can(action))
      throw Object.assign(new Error("forbidden"), { code: "FORBIDDEN", status: 403 });
  }
  function get<T>(path: string, query?: object, action = "read") {
    return send(action, path, "GET", (v) => v as T, undefined, query, false);
  }
  function write<T>(
    path: string,
    body?: object,
    action = "manage",
    method: "POST" | "PUT" | "DELETE" = "POST",
    lock = true,
  ) {
    return send(action, path, method, (v) => v as T, body, undefined, lock);
  }
  async function signal(pid: number, force = false) {
    if (!Number.isSafeInteger(pid) || pid <= 0) throw new Error("invalid_pid");
    const signal = force ? "SIGKILL" : "SIGTERM";
    const result = await write<ActionResult>(`/api/system/host/processes/${pid}/signal`, {
      signal,
    });
    return { pid, signal, ok: result.ok };
  }
  return { get, write, signal, check, can };
}
export interface ServiceList {
  agentConnected: boolean;
  totalMemoryBytes?: number;
  items: {
    unit: string;
    loadState: string;
    activeState: string;
    subState: string;
    description: string;
    enabledState: string;
    mainPid?: number;
    memoryCurrentBytes?: number | null;
    cpuUsageNanoseconds?: number | null;
    cpuUsagePercent?: number | null;
    activeSince?: string | null;
  }[];
}
export function serviceItem(s: ServiceList["items"][number]) {
  return {
    unitName: s.unit,
    displayName: s.unit.replace(/\.service$/, ""),
    description: s.description,
    loadState: s.loadState,
    activeState: s.activeState,
    subState: s.subState,
    unitFileState: s.enabledState,
    mainPid: typeof s.mainPid === "number" && Number.isFinite(s.mainPid) ? Math.max(0, s.mainPid) : 0,
    memoryCurrentBytes:
      typeof s.memoryCurrentBytes === "number" && Number.isFinite(s.memoryCurrentBytes)
        ? s.memoryCurrentBytes
        : null,
    cpuUsageNanoseconds:
      typeof s.cpuUsageNanoseconds === "number" && Number.isFinite(s.cpuUsageNanoseconds)
        ? s.cpuUsageNanoseconds
        : null,
    cpuUsagePercent:
      typeof s.cpuUsagePercent === "number" && Number.isFinite(s.cpuUsagePercent)
        ? s.cpuUsagePercent
        : null,
    activeSince: typeof s.activeSince === "string" && s.activeSince.length > 0 ? s.activeSince : null,
  };
}
export function pageItems<T>(items: T[], page = 1, pageSize = 50) {
  return {
    items: items.slice((page - 1) * pageSize, page * pageSize),
    total: items.length,
    page,
    pageSize,
  };
}
