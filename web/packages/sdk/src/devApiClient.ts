import type {
  DesktopApiCollectionInput,
  DesktopApiCollectionUpdateInput,
  DesktopApiEnvironmentInput,
  DesktopApiEnvironmentUpdateInput,
  DesktopApiEnvironmentVariable,
  DesktopApiExportHttpInput,
  DesktopApiImportHttpInput,
  DesktopApiKeyValue,
  DesktopApiRequestDefinition,
  DesktopApiRequestInput,
  DesktopApiRequestUpdateInput,
  DesktopApiSendInput,
  DesktopApiStreamTicketInput,
  DesktopDevApiClient,
  DesktopDevApiClientMethod,
} from "@desktop/contracts";

const MAX_BODY_CHARS = 1_500_000;
const MAX_PAIRS = 200;
const defined = <T extends object>(value: T): T =>
  Object.fromEntries(Object.entries(value).filter(([, item]) => item !== undefined)) as T;

function invalid(): Error {
  return Object.assign(new Error("接口调试台请求参数无效"), {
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

function snowflake(value: unknown): string {
  if (typeof value !== "string" || !/^[1-9][0-9]{0,19}$/.test(value)) throw invalid();
  return value;
}

function optionalSnowflake(value: unknown): string | null | undefined {
  if (value === undefined || value === null) return value;
  if (value === "") return null;
  return snowflake(value);
}

function line(value: unknown, max: number): string {
  if (typeof value !== "string" || !value.trim() || value.length > max || /[\0\r\n]/.test(value))
    throw invalid();
  return value;
}

/** Possibly empty single-line text (header values, variables). */
function plain(value: unknown, max: number): string {
  if (typeof value !== "string" || value.length > max || /[\0\r\n]/.test(value)) throw invalid();
  return value;
}

function optionalNullablePlain(value: unknown, max: number): string | null | undefined {
  if (value === undefined || value === null) return value;
  return plain(value, max);
}

function integer(value: unknown, min: number, max: number): number {
  if (!Number.isSafeInteger(value) || (value as number) < min || (value as number) > max)
    throw invalid();
  return value as number;
}

function boolean(value: unknown): boolean {
  if (typeof value !== "boolean") throw invalid();
  return value;
}

function version(value: unknown): number {
  return integer(value, 0, Number.MAX_SAFE_INTEGER);
}

function httpUrl(value: unknown): string {
  // Templates such as {{baseUrl}}/users are resolved server-side, so only bound the raw text here.
  return line(value, 8192).trim();
}

function keyValues(value: unknown): DesktopApiKeyValue[] {
  if (!Array.isArray(value) || value.length > MAX_PAIRS) throw invalid();
  return value.map((item) => {
    const source = record(item);
    exact(source, ["key", "value", "enabled"]);
    return {
      key: plain(source.key, 1024),
      value: plain(source.value, 16_384),
      enabled: boolean(source.enabled),
    };
  });
}

const definitionFields = [
  "method",
  "url",
  "queryParams",
  "headers",
  "bodyMode",
  "bodyText",
  "formFields",
  "authType",
  "authToken",
  "authUsername",
  "authPassword",
  "authHeaderName",
  "followRedirects",
  "verifyTls",
  "timeoutSeconds",
] as const;

function parseDefinition(source: Record<string, unknown>): DesktopApiRequestDefinition {
  if (typeof source.method !== "string" || !/^[A-Za-z]{1,16}$/.test(source.method)) throw invalid();
  const result: DesktopApiRequestDefinition = {
    method: source.method.toUpperCase(),
    url: httpUrl(source.url),
  };
  if (source.queryParams !== undefined) result.queryParams = keyValues(source.queryParams);
  if (source.headers !== undefined) result.headers = keyValues(source.headers);
  if (source.formFields !== undefined) result.formFields = keyValues(source.formFields);
  if (source.bodyMode !== undefined) {
    if (typeof source.bodyMode !== "string" || !/^[a-z][a-z-]{0,31}$/.test(source.bodyMode))
      throw invalid();
    result.bodyMode = source.bodyMode;
  }
  if (source.bodyText !== undefined) {
    if (
      source.bodyText !== null &&
      (typeof source.bodyText !== "string" ||
        source.bodyText.length > MAX_BODY_CHARS ||
        source.bodyText.includes("\0"))
    )
      throw invalid();
    result.bodyText = source.bodyText;
  }
  if (source.authType !== undefined) {
    if (typeof source.authType !== "string" || !/^[a-z][a-z-]{0,31}$/.test(source.authType))
      throw invalid();
    result.authType = source.authType;
  }
  for (const key of ["authToken", "authUsername", "authPassword", "authHeaderName"] as const) {
    const parsed = optionalNullablePlain(source[key], 8192);
    if (parsed !== undefined) result[key] = parsed;
  }
  if (source.followRedirects !== undefined)
    result.followRedirects = boolean(source.followRedirects);
  if (source.verifyTls !== undefined) result.verifyTls = boolean(source.verifyTls);
  if (source.timeoutSeconds !== undefined)
    result.timeoutSeconds = integer(source.timeoutSeconds, 1, 300);
  return result;
}

function parseCollectionInput(value: unknown, withVersion: true): DesktopApiCollectionUpdateInput;
function parseCollectionInput(value: unknown, withVersion: false): DesktopApiCollectionInput;
function parseCollectionInput(
  value: unknown,
  withVersion: boolean,
): DesktopApiCollectionInput | DesktopApiCollectionUpdateInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(
    source,
    withVersion
      ? ["name", "description", "sortOrder", "version"]
      : ["name", "description", "sortOrder"],
  );
  const result: DesktopApiCollectionInput = { name: line(source.name, 200).trim() };
  if (source.description !== undefined) {
    if (
      source.description !== null &&
      (typeof source.description !== "string" ||
        source.description.length > 2000 ||
        source.description.includes("\0"))
    )
      throw invalid();
    result.description = source.description;
  }
  if (source.sortOrder !== undefined) result.sortOrder = integer(source.sortOrder, 0, 1_000_000);
  return withVersion ? { ...result, version: version(source.version) } : result;
}

function parseRequestInput(value: unknown, withVersion: true): DesktopApiRequestUpdateInput;
function parseRequestInput(value: unknown, withVersion: false): DesktopApiRequestInput;
function parseRequestInput(
  value: unknown,
  withVersion: boolean,
): DesktopApiRequestInput | DesktopApiRequestUpdateInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  const fields = [...definitionFields, "collectionId", "name", "sortOrder"];
  exact(source, withVersion ? [...fields, "version"] : fields);
  const result: DesktopApiRequestInput = {
    ...parseDefinition(source),
    collectionId: snowflake(source.collectionId),
    name: line(source.name, 200).trim(),
  };
  if (source.sortOrder !== undefined) result.sortOrder = integer(source.sortOrder, 0, 1_000_000);
  return withVersion ? { ...result, version: version(source.version) } : result;
}

function variables(value: unknown): DesktopApiEnvironmentVariable[] {
  if (!Array.isArray(value) || value.length > MAX_PAIRS) throw invalid();
  return value.map((item) => {
    const source = record(item);
    exact(source, ["key", "value", "secretReference", "enabled"]);
    if (typeof source.key !== "string" || !/^[A-Za-z_][A-Za-z0-9_.-]{0,127}$/.test(source.key))
      throw invalid();
    return {
      key: source.key,
      value: optionalNullablePlain(source.value, 16_384) ?? null,
      secretReference: optionalNullablePlain(source.secretReference, 512) || null,
      enabled: boolean(source.enabled),
    };
  });
}

function parseEnvironmentInput(value: unknown, withVersion: true): DesktopApiEnvironmentUpdateInput;
function parseEnvironmentInput(value: unknown, withVersion: false): DesktopApiEnvironmentInput;
function parseEnvironmentInput(
  value: unknown,
  withVersion: boolean,
): DesktopApiEnvironmentInput | DesktopApiEnvironmentUpdateInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, withVersion ? ["name", "variables", "version"] : ["name", "variables"]);
  const result: DesktopApiEnvironmentInput = { name: line(source.name, 200).trim() };
  if (source.variables !== undefined) result.variables = variables(source.variables);
  return withVersion ? { ...result, version: version(source.version) } : result;
}

function parseSendInput(value: unknown): DesktopApiSendInput {
  const source = record(value);
  exact(source, [...definitionFields, "requestId", "environmentId"]);
  const result: DesktopApiSendInput = parseDefinition(source);
  const requestId = optionalSnowflake(source.requestId);
  if (requestId !== undefined) result.requestId = requestId;
  const environmentId = optionalSnowflake(source.environmentId);
  if (environmentId !== undefined) result.environmentId = environmentId;
  return result;
}

function parseStreamTicketInput(value: unknown): DesktopApiStreamTicketInput {
  const source = record(value);
  exact(source, ["mode", "environmentId", "url", "headers", "subprotocols", "verifyTls"]);
  if (source.mode !== "sse" && source.mode !== "websocket") throw invalid();
  const result: DesktopApiStreamTicketInput = { mode: source.mode, url: httpUrl(source.url) };
  const environmentId = optionalSnowflake(source.environmentId);
  if (environmentId !== undefined) result.environmentId = environmentId;
  if (source.headers !== undefined) result.headers = keyValues(source.headers);
  if (source.subprotocols !== undefined) {
    if (
      !Array.isArray(source.subprotocols) ||
      source.subprotocols.length > 16 ||
      source.subprotocols.some(
        (item) => typeof item !== "string" || !/^[!#$%&'*+.^_`|~0-9A-Za-z-]{1,128}$/.test(item),
      )
    )
      throw invalid();
    result.subprotocols = [...(source.subprotocols as string[])];
  }
  if (source.verifyTls !== undefined) result.verifyTls = boolean(source.verifyTls);
  return result;
}

function optionalPath(value: unknown): string | null | undefined {
  if (value === undefined || value === null) return value;
  if (value === "") return null;
  return line(value, 4096);
}

function parseImportInput(value: unknown): DesktopApiImportHttpInput {
  const source = record(value);
  exact(source, ["collectionName", "content", "filePath"]);
  const result: DesktopApiImportHttpInput = {};
  if (source.collectionName !== undefined)
    result.collectionName =
      source.collectionName === null || source.collectionName === ""
        ? null
        : line(source.collectionName, 200).trim();
  if (source.content !== undefined) {
    if (
      source.content !== null &&
      (typeof source.content !== "string" ||
        source.content.length > MAX_BODY_CHARS ||
        source.content.includes("\0"))
    )
      throw invalid();
    result.content = source.content;
  }
  const filePath = optionalPath(source.filePath);
  if (filePath !== undefined) result.filePath = filePath;
  if (!result.content && !result.filePath) throw invalid();
  return result;
}

function parseExportInput(value: unknown): DesktopApiExportHttpInput {
  const source = record(value);
  exact(source, ["collectionId", "filePath"]);
  const result: DesktopApiExportHttpInput = { collectionId: snowflake(source.collectionId) };
  const filePath = optionalPath(source.filePath);
  if (filePath !== undefined) result.filePath = filePath;
  return result;
}

function deleteArgs(params: Record<string, unknown>): [string, number | undefined] {
  exact(params, ["id", "version"]);
  return [snowflake(params.id), params.version === undefined ? undefined : version(params.version)];
}

export function createDevApiClientClient(
  call: <T>(method: DesktopDevApiClientMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopDevApiClient {
  return {
    workspace() {
      return call("devApiClient.workspace", {}, 30_000);
    },
    createCollection: (input) =>
      call("devApiClient.createCollection", { input: defined({ ...input }) }),
    updateCollection: (id, input) =>
      call("devApiClient.updateCollection", { id, input: defined({ ...input }) }),
    deleteCollection: (id, version) =>
      call("devApiClient.deleteCollection", defined({ id, version })),
    createRequest: (input) => call("devApiClient.createRequest", { input: defined({ ...input }) }),
    updateRequest: (id, input) =>
      call("devApiClient.updateRequest", { id, input: defined({ ...input }) }),
    deleteRequest: (id, version) => call("devApiClient.deleteRequest", defined({ id, version })),
    createEnvironment: (input) =>
      call("devApiClient.createEnvironment", { input: defined({ ...input }) }),
    updateEnvironment: (id, input) =>
      call("devApiClient.updateEnvironment", { id, input: defined({ ...input }) }),
    deleteEnvironment: (id, version) =>
      call("devApiClient.deleteEnvironment", defined({ id, version })),
    send: (input) => call("devApiClient.send", { input: defined({ ...input }) }, 330_000),
    historyDetail: (id) => call("devApiClient.historyDetail", { id }, 30_000),
    clearHistory: () => call("devApiClient.clearHistory", {}),
    createStreamTicket: (input) =>
      call("devApiClient.createStreamTicket", { input: defined({ ...input }) }, 30_000),
    importHttp: (input) =>
      call("devApiClient.importHttp", { input: defined({ ...input }) }, 60_000),
    exportHttp: (input) =>
      call("devApiClient.exportHttp", { input: defined({ ...input }) }, 60_000),
  };
}

export async function dispatchDevApiClient(
  method: DesktopDevApiClientMethod,
  raw: unknown,
  capability?: DesktopDevApiClient,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("模块未声明接口调试台能力"), {
      code: "FORBIDDEN",
      status: 403,
    });
  const params = record(raw);
  switch (method) {
    case "devApiClient.workspace":
      exact(params, []);
      return capability.workspace();
    case "devApiClient.createCollection":
      exact(params, ["input"]);
      return capability.createCollection(parseCollectionInput(params.input, false));
    case "devApiClient.updateCollection":
      exact(params, ["id", "input"]);
      return capability.updateCollection(
        snowflake(params.id),
        parseCollectionInput(params.input, true),
      );
    case "devApiClient.deleteCollection": {
      const [id, current] = deleteArgs(params);
      return current === undefined
        ? capability.deleteCollection(id)
        : capability.deleteCollection(id, current);
    }
    case "devApiClient.createRequest":
      exact(params, ["input"]);
      return capability.createRequest(parseRequestInput(params.input, false));
    case "devApiClient.updateRequest":
      exact(params, ["id", "input"]);
      return capability.updateRequest(snowflake(params.id), parseRequestInput(params.input, true));
    case "devApiClient.deleteRequest": {
      const [id, current] = deleteArgs(params);
      return current === undefined
        ? capability.deleteRequest(id)
        : capability.deleteRequest(id, current);
    }
    case "devApiClient.createEnvironment":
      exact(params, ["input"]);
      return capability.createEnvironment(parseEnvironmentInput(params.input, false));
    case "devApiClient.updateEnvironment":
      exact(params, ["id", "input"]);
      return capability.updateEnvironment(
        snowflake(params.id),
        parseEnvironmentInput(params.input, true),
      );
    case "devApiClient.deleteEnvironment": {
      const [id, current] = deleteArgs(params);
      return current === undefined
        ? capability.deleteEnvironment(id)
        : capability.deleteEnvironment(id, current);
    }
    case "devApiClient.send":
      exact(params, ["input"]);
      return capability.send(parseSendInput(params.input));
    case "devApiClient.historyDetail":
      exact(params, ["id"]);
      return capability.historyDetail(snowflake(params.id));
    case "devApiClient.clearHistory":
      exact(params, []);
      return capability.clearHistory();
    case "devApiClient.createStreamTicket":
      exact(params, ["input"]);
      return capability.createStreamTicket(parseStreamTicketInput(params.input));
    case "devApiClient.importHttp":
      exact(params, ["input"]);
      return capability.importHttp(parseImportInput(params.input));
    case "devApiClient.exportHttp":
      exact(params, ["input"]);
      return capability.exportHttp(parseExportInput(params.input));
    default:
      throw invalid();
  }
}
