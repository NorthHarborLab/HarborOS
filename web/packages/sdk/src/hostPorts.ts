import type {
  DesktopCreatePortPreviewTicketInput,
  DesktopHostPortExposureFilter,
  DesktopHostPortProtocolFilter,
  DesktopHostPortTerminateProcessInput,
  DesktopHostPorts,
  DesktopHostPortsMethod,
  DesktopHostPortsQuery,
} from "@desktop/contracts";

const validProtocols = new Set<DesktopHostPortProtocolFilter>(["all", "tcp", "udp"]);
const validExposures = new Set<DesktopHostPortExposureFilter>([
  "all",
  "loopback",
  "private",
  "public",
]);

const defined = <T extends object>(value: T): T =>
  Object.fromEntries(Object.entries(value).filter(([, item]) => item !== undefined)) as T;

function invalid(): Error {
  return Object.assign(new Error("端口与本地预览请求参数无效"), {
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
  if (!Number.isSafeInteger(value) || (value as number) < minimum || (value as number) > maximum) {
    throw invalid();
  }
  return value as number;
}

function parseListQuery(value: unknown): DesktopHostPortsQuery | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["search", "protocol", "exposure", "pid"]);
  const result: DesktopHostPortsQuery = {};
  if (source.search !== undefined) {
    if (
      typeof source.search !== "string" ||
      source.search.length > 200 ||
      /[\0\r\n]/.test(source.search)
    ) {
      throw invalid();
    }
    const trimmed = source.search.trim();
    if (trimmed) result.search = trimmed;
  }
  if (source.protocol !== undefined) {
    if (
      typeof source.protocol !== "string" ||
      !validProtocols.has(source.protocol as DesktopHostPortProtocolFilter)
    ) {
      throw invalid();
    }
    result.protocol = source.protocol as DesktopHostPortProtocolFilter;
  }
  if (source.exposure !== undefined) {
    if (
      typeof source.exposure !== "string" ||
      !validExposures.has(source.exposure as DesktopHostPortExposureFilter)
    ) {
      throw invalid();
    }
    result.exposure = source.exposure as DesktopHostPortExposureFilter;
  }
  if (source.pid !== undefined) {
    result.pid = integer(source.pid, 1, 2_147_483_647);
  }
  return Object.keys(result).length ? result : undefined;
}

function parsePreviewTicketInput(value: unknown): DesktopCreatePortPreviewTicketInput | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["path"]);
  if (source.path === undefined) return undefined;
  if (source.path === null || source.path === "") return { path: null };
  if (
    typeof source.path !== "string" ||
    source.path.length > 1024 ||
    /[\0\r\n]/.test(source.path) ||
    !source.path.startsWith("/") ||
    source.path.startsWith("//")
  ) {
    throw invalid();
  }
  return { path: source.path };
}

function parseTerminateInput(value: unknown): DesktopHostPortTerminateProcessInput | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["force"]);
  if (source.force === undefined) return undefined;
  if (typeof source.force !== "boolean") throw invalid();
  return { force: source.force };
}

export function createHostPortsClient(
  call: <T>(method: DesktopHostPortsMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopHostPorts {
  return {
    list: (query) =>
      call("hostPorts.list", query === undefined ? {} : { query: defined({ ...query }) }),
    createPreviewTicket: (port, input) =>
      call(
        "hostPorts.createPreviewTicket",
        input === undefined ? { port } : { port, input: defined({ ...input }) },
      ),
    terminateProcess: (pid, input) =>
      call(
        "hostPorts.terminateProcess",
        input === undefined ? { pid } : { pid, input: defined({ ...input }) },
      ),
  };
}

export async function dispatchHostPorts(
  method: DesktopHostPortsMethod,
  raw: unknown,
  capability?: DesktopHostPorts,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("模块未声明宿主机端口与本地预览能力"), {
      code: "FORBIDDEN",
      status: 403,
    });
  const params = record(raw);
  switch (method) {
    case "hostPorts.list": {
      exact(params, ["query"]);
      const query = parseListQuery(params.query);
      return query === undefined ? capability.list() : capability.list(query);
    }
    case "hostPorts.createPreviewTicket": {
      exact(params, ["port", "input"]);
      const port = integer(params.port, 1, 65_535);
      const input = parsePreviewTicketInput(params.input);
      return input === undefined
        ? capability.createPreviewTicket(port)
        : capability.createPreviewTicket(port, input);
    }
    case "hostPorts.terminateProcess": {
      exact(params, ["pid", "input"]);
      const pid = integer(params.pid, 1, 2_147_483_647);
      const input = parseTerminateInput(params.input);
      return input === undefined
        ? capability.terminateProcess(pid)
        : capability.terminateProcess(pid, input);
    }
    default:
      throw invalid();
  }
}
