import type {
  DesktopHostServiceControlAction,
  DesktopHostServiceListQuery,
  DesktopHostServiceLogsQuery,
  DesktopHostServices,
  DesktopHostServicesMethod,
  DesktopHostServiceSortField,
  DesktopHostServiceSortOrder,
  DesktopHostServiceStateFilter,
} from "@desktop/contracts";

const validStates = new Set<DesktopHostServiceStateFilter>([
  "all",
  "running",
  "failed",
  "inactive",
  "enabled",
  "favorites",
]);

const validSortFields = new Set<DesktopHostServiceSortField>([
  "favorite",
  "unitName",
  "activeState",
  "unitFileState",
  "memory",
  "cpu",
]);

const validSortOrders = new Set<DesktopHostServiceSortOrder>(["asc", "desc"]);

const validActions = new Set<DesktopHostServiceControlAction>([
  "start",
  "stop",
  "restart",
  "reload",
  "enable",
  "disable",
]);

function invalid(): Error {
  return Object.assign(new Error("服务管理请求参数无效"), {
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

function unitName(value: unknown): string {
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

function listQuery(value: unknown): DesktopHostServiceListQuery | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["search", "state", "sortBy", "sortOrder", "page", "pageSize"]);
  const result: DesktopHostServiceListQuery = {};
  if (source.search !== undefined) {
    if (typeof source.search !== "string" || source.search.length > 200) throw invalid();
    result.search = source.search;
  }
  if (source.state !== undefined) {
    if (
      typeof source.state !== "string" ||
      !validStates.has(source.state as DesktopHostServiceStateFilter)
    )
      throw invalid();
    result.state = source.state as DesktopHostServiceStateFilter;
  }
  if (source.sortBy !== undefined) {
    if (
      typeof source.sortBy !== "string" ||
      !validSortFields.has(source.sortBy as DesktopHostServiceSortField)
    )
      throw invalid();
    result.sortBy = source.sortBy as DesktopHostServiceSortField;
  }
  if (source.sortOrder !== undefined) {
    if (
      typeof source.sortOrder !== "string" ||
      !validSortOrders.has(source.sortOrder as DesktopHostServiceSortOrder)
    )
      throw invalid();
    result.sortOrder = source.sortOrder as DesktopHostServiceSortOrder;
  }
  if (source.page !== undefined) result.page = integer(source.page, 1, 1_000_000);
  if (source.pageSize !== undefined) result.pageSize = integer(source.pageSize, 1, 500);
  return Object.keys(result).length ? result : undefined;
}

function logsQuery(value: unknown): DesktopHostServiceLogsQuery | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["lines", "search"]);
  const result: DesktopHostServiceLogsQuery = {};
  if (source.lines !== undefined) result.lines = integer(source.lines, 1, 2_000);
  if (source.search !== undefined) {
    if (typeof source.search !== "string" || source.search.length > 256) throw invalid();
    result.search = source.search;
  }
  return Object.keys(result).length ? result : undefined;
}

export async function dispatchHostServices(
  method: DesktopHostServicesMethod,
  raw: unknown,
  capability?: DesktopHostServices,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("模块未声明宿主机服务管理能力"), {
      code: "FORBIDDEN",
      status: 403,
    });
  const params = record(raw);
  switch (method) {
    case "hostServices.list": {
      exact(params, ["query"]);
      const query = listQuery(params.query);
      return query === undefined ? capability.list() : capability.list(query);
    }
    case "hostServices.detail":
      exact(params, ["unitName"]);
      return capability.detail(unitName(params.unitName));
    case "hostServices.logs": {
      exact(params, ["unitName", "query"]);
      const target = unitName(params.unitName);
      const query = logsQuery(params.query);
      return query === undefined ? capability.logs(target) : capability.logs(target, query);
    }
    case "hostServices.control": {
      exact(params, ["unitName", "action"]);
      const target = unitName(params.unitName);
      if (
        typeof params.action !== "string" ||
        !validActions.has(params.action as DesktopHostServiceControlAction)
      )
        throw invalid();
      return capability.control(target, params.action as DesktopHostServiceControlAction);
    }
    case "hostServices.daemonReload":
      exact(params, []);
      return capability.daemonReload();
    case "hostServices.setFavorite":
      exact(params, ["unitName", "favorite"]);
      if (typeof params.favorite !== "boolean") throw invalid();
      return capability.setFavorite(unitName(params.unitName), params.favorite);
    default:
      throw invalid();
  }
}
