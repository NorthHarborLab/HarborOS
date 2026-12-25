import { isEntityId } from "@desktop/contracts";
import { parseResourceQuery } from "./resourceQuery";
import type {
  DesktopConfiguration,
  DesktopConfigurationCreate,
  DesktopConfigurationGroupsQuery,
  DesktopConfigurationPageQuery,
  DesktopConfigurationPatch,
  DesktopParameterGroupCreate,
  DesktopParameterGroupPatch,
} from "@desktop/contracts";

const identifierPattern = /^[a-z][A-Za-z0-9._-]{0,99}$/;
const parameterGroupPattern = /^[a-z][a-z0-9._-]{0,99}$/;
const maximumInt64 = "9223372036854775807";

function invalid(): Error {
  return Object.assign(new Error("配置管理请求参数无效"), {
    code: "INVALID_ARGUMENT",
    status: 400,
  });
}

function object(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}

function keys(value: Record<string, unknown>, allowed: readonly string[]): void {
  if (Object.keys(value).some((key) => !allowed.includes(key))) throw invalid();
}

function text(value: unknown, maximum: number, required = false): string {
  if (typeof value !== "string" || value.length > maximum || (required && !value.trim()))
    throw invalid();
  return value;
}

function optionalText(
  source: Record<string, unknown>,
  key: string,
  maximum: number,
  nullable: true,
): string | null | undefined;
function optionalText(
  source: Record<string, unknown>,
  key: string,
  maximum: number,
  nullable?: false,
): string | undefined;
function optionalText(
  source: Record<string, unknown>,
  key: string,
  maximum: number,
  nullable = false,
): string | null | undefined {
  if (source[key] === undefined) return undefined;
  if (nullable && source[key] === null) return null;
  return text(source[key], maximum);
}

function id(value: unknown): string {
  const result = text(value, 36, true);
  if (!isEntityId(result)) throw invalid();
  return result;
}

function integer(value: unknown, minimum: number, maximum: number): number {
  if (
    typeof value !== "number" ||
    !Number.isSafeInteger(value) ||
    value < minimum ||
    value > maximum
  )
    throw invalid();
  return value;
}

function boolean(value: unknown): boolean {
  if (typeof value !== "boolean") throw invalid();
  return value;
}

function version(value: unknown): string {
  const result = text(value, 19, true);
  if (
    !/^[1-9][0-9]*$/.test(result) ||
    (result.length === maximumInt64.length && result > maximumInt64)
  )
    throw invalid();
  return result;
}

function page(source: Record<string, unknown>): { page: number; pageSize: number } {
  return {
    page: integer(source.page, 1, 1_000_000),
    pageSize: integer(source.pageSize, 1, 100),
  };
}

function jsonText(value: unknown, objectOnly = false): string {
  const result = text(value, 65_536, true);
  if (new TextEncoder().encode(result).byteLength > 24_000) throw invalid();
  try {
    const parsed: unknown = JSON.parse(result);
    if (objectOnly && (!parsed || typeof parsed !== "object" || Array.isArray(parsed)))
      throw invalid();
  } catch {
    throw invalid();
  }
  return result;
}

function pageQuery(value: Record<string, unknown>): DesktopConfigurationPageQuery {
  const query = optionalText(value, "query", 200);
  const group = optionalText(value, "group", 100);
  if (value.groupId !== undefined) throw invalid();
  return {
    ...page(value),
    ...(query === undefined ? {} : { query }),
    ...(group === undefined ? {} : { group }),
    ...(value.resourceQuery === undefined
      ? {}
      : { resourceQuery: parseResourceQuery(value.resourceQuery) }),
  };
}

function groupsQuery(value: Record<string, unknown>): DesktopConfigurationGroupsQuery {
  const query = optionalText(value, "query", 200);
  return { ...page(value), ...(query === undefined ? {} : { query }) };
}

function parameterCreate(source: Record<string, unknown>): DesktopConfigurationCreate {
  keys(source, [
    "key",
    "group",
    "name",
    "description",
    "valueType",
    "isSensitive",
    "valueJson",
    "validationJson",
    "effectMode",
  ]);
  const key = text(source.key, 100, true);
  const group = text(source.group, 100, true);
  if (!identifierPattern.test(key) || !parameterGroupPattern.test(group)) throw invalid();
  const valueType = source.valueType;
  if (!(["boolean", "decimal", "integer", "json", "string"] as const).includes(valueType as never))
    throw invalid();
  const effectMode = source.effectMode;
  if (!(["immediate", "next-login", "restart"] as const).includes(effectMode as never))
    throw invalid();
  const description = optionalText(source, "description", 2_000, true);
  return {
    key,
    group,
    name: text(source.name, 200, true),
    ...(description === undefined ? {} : { description }),
    valueType: valueType as "boolean" | "decimal" | "integer" | "json" | "string",
    isSensitive: boolean(source.isSensitive),
    valueJson: jsonText(source.valueJson),
    validationJson: jsonText(source.validationJson, true),
    effectMode: effectMode as "immediate" | "next-login" | "restart",
  };
}

function createInput(value: unknown): DesktopConfigurationCreate {
  return parameterCreate(object(value));
}

function patchInput(value: unknown): DesktopConfigurationPatch {
  const source = object(value);
  keys(source, [
    "version",
    "group",
    "name",
    "description",
    "valueJson",
    "validationJson",
    "effectMode",
  ]);
  if (Object.entries(source).filter(([, value]) => value !== undefined).length < 2) throw invalid();
  const currentVersion = version(source.version);
  const valueJson = source.valueJson === undefined ? undefined : jsonText(source.valueJson);
  const group = source.group === undefined ? undefined : text(source.group, 100, true);
  if (group !== undefined && !parameterGroupPattern.test(group)) throw invalid();
  const effectMode = source.effectMode;
  if (
    effectMode !== undefined &&
    !(["immediate", "next-login", "restart"] as const).includes(effectMode as never)
  )
    throw invalid();
  return {
    version: currentVersion,
    ...(group === undefined ? {} : { group }),
    ...(source.name === undefined ? {} : { name: text(source.name, 200, true) }),
    ...(source.description === undefined
      ? {}
      : {
          description: source.description === null ? null : text(source.description, 2_000),
        }),
    ...(valueJson === undefined ? {} : { valueJson }),
    ...(source.validationJson === undefined
      ? {}
      : { validationJson: jsonText(source.validationJson, true) }),
    ...(effectMode === undefined
      ? {}
      : { effectMode: effectMode as "immediate" | "next-login" | "restart" }),
  };
}

function parameterGroupCreate(value: unknown): DesktopParameterGroupCreate {
  const source = object(value);
  keys(source, ["key", "name", "parentId"]);
  const key = text(source.key, 100, true);
  if (!identifierPattern.test(key)) throw invalid();
  return {
    key,
    name: text(source.name, 200, true),
    ...(source.parentId === undefined
      ? {}
      : { parentId: source.parentId === null ? null : id(source.parentId) }),
  };
}

function parameterGroupPatch(value: unknown): DesktopParameterGroupPatch {
  const source = object(value);
  keys(source, ["name", "version", "parentId"]);
  return {
    name: text(source.name, 200, true),
    version: version(source.version),
    ...(source.parentId === undefined
      ? {}
      : { parentId: source.parentId === null ? null : id(source.parentId) }),
  };
}

function maintenanceInput(value: unknown) {
  const source = object(value);
  keys(source, [
    "partitionsEnabled",
    "deliveryHistoryRetentionDays",
    "scheduleKind",
    "intervalSeconds",
    "cronExpression",
    "timeZoneId",
    "revision",
  ]);
  const scheduleKind = source.scheduleKind;
  if (scheduleKind !== "interval" && scheduleKind !== "cron") throw invalid();
  const cronExpression = optionalText(source, "cronExpression", 200, true);
  const revision = optionalText(source, "revision", 40, true);
  return {
    partitionsEnabled: boolean(source.partitionsEnabled),
    deliveryHistoryRetentionDays: integer(source.deliveryHistoryRetentionDays, 1, 3650),
    scheduleKind: scheduleKind as "interval" | "cron",
    intervalSeconds: integer(source.intervalSeconds, 60, 31_536_000),
    cronExpression: cronExpression === undefined ? null : cronExpression,
    timeZoneId: text(source.timeZoneId, 100, true),
    ...(revision === undefined ? {} : { revision }),
  };
}

/** Validate the fixed configuration protocol before a request can use host credentials. */
export async function dispatchConfiguration(
  method: string,
  raw: unknown,
  configuration?: DesktopConfiguration,
): Promise<unknown> {
  if (!configuration)
    throw Object.assign(new Error("模块未提供配置管理能力"), {
      code: "FORBIDDEN",
      status: 403,
    });
  const params = object(raw);
  switch (method) {
    case "configuration.list":
      keys(params, ["page", "pageSize", "query", "group", "groupId", "resourceQuery"]);
      return configuration.list(pageQuery(params));
    case "configuration.maintenanceSettings":
      keys(params, []);
      return configuration.maintenanceSettings();
    case "configuration.updateMaintenanceSettings":
      keys(params, ["input"]);
      return configuration.updateMaintenanceSettings(maintenanceInput(params.input));
    case "configuration.get":
    case "configuration.editAccess":
      keys(params, ["id"]);
      return method === "configuration.get"
        ? configuration.get(id(params.id))
        : configuration.editAccess(id(params.id));
    case "configuration.history":
      keys(params, ["id", "page", "pageSize"]);
      return configuration.history({ id: id(params.id), ...page(params) });
    case "configuration.create":
      keys(params, ["input"]);
      return configuration.create(createInput(params.input));
    case "configuration.update":
      keys(params, ["id", "input"]);
      return configuration.update(id(params.id), patchInput(params.input));
    case "configuration.remove":
      keys(params, ["id", "version"]);
      return configuration.remove(id(params.id), version(params.version));
    case "configuration.groups":
      keys(params, ["page", "pageSize", "query"]);
      return configuration.groups(groupsQuery(params));
    case "configuration.createParameterGroup":
      keys(params, ["input"]);
      return configuration.createParameterGroup(parameterGroupCreate(params.input));
    case "configuration.updateParameterGroup":
      keys(params, ["id", "input"]);
      return configuration.updateParameterGroup(id(params.id), parameterGroupPatch(params.input));
    case "configuration.removeParameterGroup":
      keys(params, ["id", "version"]);
      return configuration.removeParameterGroup(id(params.id), version(params.version));
    default:
      throw invalid();
  }
}
