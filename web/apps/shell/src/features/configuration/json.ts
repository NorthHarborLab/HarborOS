import type {
  DesktopConfigurationActor,
  DesktopConfigurationEditAccess,
  DesktopConfigurationEffectMode,
  DesktopConfigurationGroup,
  DesktopConfigurationGroupPage,
  DesktopConfigurationHistoryItem,
  DesktopConfigurationHistoryPage,
  DesktopConfigurationMaintenanceSettings,
  DesktopConfigurationMutationResult,
  DesktopConfigurationPage,
  DesktopConfigurationRecord,
  DesktopConfigurationValueType,
  DesktopParameterGroup,
} from "@desktop/contracts";
import JSONbig from "json-bigint";

export const configurationJson = JSONbig({ strict: true, alwaysParseAsBig: true });

function invalid(field: string): Error {
  return new Error(`配置响应字段 ${field} 格式错误`);
}

function record(value: unknown, field = "response"): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid(field);
  return value as Record<string, unknown>;
}

function has(source: Record<string, unknown>, key: string): boolean {
  return Object.prototype.hasOwnProperty.call(source, key);
}

function string(source: Record<string, unknown>, key: string): string {
  const value = source[key];
  if (typeof value !== "string") throw invalid(key);
  return value;
}

function nullableString(source: Record<string, unknown>, key: string): string | null {
  const value = source[key];
  if (value !== null && typeof value !== "string") throw invalid(key);
  return value;
}

function optionalString(source: Record<string, unknown>, key: string): string | null | undefined {
  return !has(source, key) ? undefined : source[key] === null ? null : string(source, key);
}

function boolean(source: Record<string, unknown>, key: string): boolean {
  const value = source[key];
  if (typeof value !== "boolean") throw invalid(key);
  return value;
}

function optionalBoolean(source: Record<string, unknown>, key: string): boolean | undefined {
  return has(source, key) ? boolean(source, key) : undefined;
}

function numericToken(value: unknown, field: string): string {
  const token = configurationJson.stringify(value) as string;
  if (!/^-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?$/.test(token)) throw invalid(field);
  return token;
}

function decimalString(source: Record<string, unknown>, key: string, minimum: 0 | 1 = 1): string {
  const token = numericToken(source[key], key);
  if (!/^(?:0|[1-9][0-9]*)$/.test(token) || (minimum === 1 && token === "0")) throw invalid(key);
  return token;
}

function integer(source: Record<string, unknown>, key: string, minimum = 0): number {
  const token = numericToken(source[key], key);
  if (!/^-?(?:0|[1-9][0-9]*)$/.test(token)) throw invalid(key);
  const value = Number(token);
  if (!Number.isSafeInteger(value) || value < minimum) throw invalid(key);
  return value;
}

function strings(source: Record<string, unknown>, key: string): string[] {
  const value = source[key];
  if (!Array.isArray(value) || value.some((item) => typeof item !== "string")) throw invalid(key);
  return [...value];
}

function jsonText(source: Record<string, unknown>, sourceKey: string): string | undefined {
  if (!has(source, sourceKey)) return undefined;
  return configurationJson.stringify(source[sourceKey]) as string;
}

function parseActor(value: unknown): DesktopConfigurationActor | null {
  if (value === null) return null;
  const source = record(value, "actor");
  const actorId = optionalString(source, "actorId");
  const displayName = optionalString(source, "displayName");
  let kind: string | null | undefined;
  if (!has(source, "kind") || source.kind === null || typeof source.kind === "string") {
    kind = optionalString(source, "kind");
  } else {
    // EventActorKind is serialized as a number by the configuration service.
    const numericKind = integer(source, "kind");
    if (numericKind !== 1 && numericKind !== 2) throw invalid("kind");
    kind = numericKind === 1 ? "Person" : "Service";
  }
  return {
    ...(actorId === undefined || actorId === null ? {} : { actorId }),
    ...(displayName === undefined || displayName === null ? {} : { displayName }),
    ...(kind === undefined || kind === null ? {} : { kind }),
  };
}

function parseConfigurationRecord(value: unknown): DesktopConfigurationRecord {
  const source = record(value, "item");
  const base = {
    id: string(source, "id"),
    version: decimalString(source, "version"),
    updatedAt: string(source, "updatedAt"),
    editableFields: strings(source, "editableFields"),
    isBuiltIn: boolean(source, "isBuiltIn"),
  };
  const key = optionalString(source, "key");
  const valueJson = jsonText(source, "value");
  const group = optionalString(source, "group");
  const name = optionalString(source, "name");
  const description = optionalString(source, "description");
  const valueType = optionalString(source, "valueType");
  const isSensitive = optionalBoolean(source, "isSensitive");
  const validationJson = jsonText(source, "validation");
  const effectMode = optionalString(source, "effectMode");
  if (
    valueType !== undefined &&
    valueType !== null &&
    !["boolean", "decimal", "integer", "json", "string"].includes(valueType)
  )
    throw invalid("valueType");
  if (
    effectMode !== undefined &&
    effectMode !== null &&
    !["immediate", "next-login", "restart"].includes(effectMode)
  )
    throw invalid("effectMode");
  return {
    ...base,
    hasValue: boolean(source, "hasValue"),
    ...(key === undefined || key === null ? {} : { key }),
    ...(group === undefined || group === null ? {} : { group }),
    ...(name === undefined || name === null ? {} : { name }),
    ...(description === undefined ? {} : { description }),
    ...(valueType === undefined || valueType === null
      ? {}
      : { valueType: valueType as DesktopConfigurationValueType }),
    ...(isSensitive === undefined ? {} : { isSensitive }),
    ...(valueJson === undefined ? {} : { valueJson }),
    ...(validationJson === undefined ? {} : { validationJson }),
    ...(effectMode === undefined || effectMode === null
      ? {}
      : { effectMode: effectMode as DesktopConfigurationEffectMode }),
  };
}

function parseGroup(value: unknown): DesktopConfigurationGroup {
  const source = record(value, "group");
  const result: DesktopParameterGroup = {
    id: string(source, "id"),
    key: string(source, "key"),
    name: string(source, "name"),
    version: decimalString(source, "version"),
    ...(has(source, "count") ? { count: integer(source, "count") } : {}),
    ...(has(source, "parentId") ? { parentId: nullableString(source, "parentId") } : {}),
  };
  return result;
}

export function parseJsonResponse(text: string): unknown {
  return configurationJson.parse(text) as unknown;
}

export function parseConfigurationPage(value: unknown): DesktopConfigurationPage {
  const source = record(value);
  if (!Array.isArray(source.items)) throw invalid("items");
  return {
    items: source.items.map(parseConfigurationRecord),
    total: integer(source, "total"),
    version: decimalString(source, "version", 0),
  };
}

export function parseConfigurationDetail(value: unknown): DesktopConfigurationRecord {
  return parseConfigurationRecord(value);
}

export function parseConfigurationEditAccess(value: unknown): DesktopConfigurationEditAccess {
  const source = record(value);
  return {
    id: string(source, "id"),
    version: decimalString(source, "version"),
    editableFields: strings(source, "editableFields"),
  };
}

export function parseConfigurationHistory(value: unknown): DesktopConfigurationHistoryPage {
  const source = record(value);
  if (!Array.isArray(source.items)) throw invalid("items");
  const items: DesktopConfigurationHistoryItem[] = source.items.map((item) => {
    const row = record(item, "history item");
    return {
      id: string(row, "id"),
      recordId: string(row, "recordId"),
      version: decimalString(row, "version"),
      resourceVersion: decimalString(row, "resourceVersion"),
      operation: string(row, "operation"),
      changedFields: strings(row, "changedFields"),
      actor: parseActor(row.actor),
      occurredAt: string(row, "occurredAt"),
    };
  });
  return { items, total: integer(source, "total") };
}

export function parseConfigurationMutation(value: unknown): DesktopConfigurationMutationResult {
  const source = record(value);
  return {
    id: string(source, "id"),
    version: decimalString(source, "version"),
    resourceVersion: decimalString(source, "resourceVersion"),
  };
}

export function parseConfigurationGroups(value: unknown): DesktopConfigurationGroupPage {
  const source = record(value);
  if (!Array.isArray(source.items)) throw invalid("items");
  return {
    items: source.items.map(parseGroup),
    total: integer(source, "total"),
  };
}

export function parseConfigurationGroup(value: unknown): DesktopConfigurationGroup {
  return parseGroup(value);
}

export function parseParameterGroup(value: unknown): DesktopParameterGroup {
  return parseGroup(value);
}

export function parseConfigurationMaintenanceSettings(
  value: unknown,
): DesktopConfigurationMaintenanceSettings {
  const source = record(value);
  const kind = string(source, "scheduleKind");
  if (kind !== "interval" && kind !== "cron") throw invalid("scheduleKind");
  const intervalRaw = numericToken(source.intervalSeconds, "intervalSeconds");
  const retentionRaw = numericToken(
    source.deliveryHistoryRetentionDays,
    "deliveryHistoryRetentionDays",
  );
  return {
    partitionsEnabled: boolean(source, "partitionsEnabled"),
    deliveryHistoryRetentionDays: Number(retentionRaw),
    scheduleKind: kind,
    intervalSeconds: Number(intervalRaw),
    cronExpression: nullableString(source, "cronExpression"),
    timeZoneId: string(source, "timeZoneId"),
    revision: decimalString(source, "revision", 0),
    updatedAt: string(source, "updatedAt"),
    nextRunAt: optionalString(source, "nextRunAt"),
    lastAttemptAt: optionalString(source, "lastAttemptAt"),
    lastSucceededAt: optionalString(source, "lastSucceededAt"),
    lastStatus: optionalString(source, "lastStatus"),
    lastErrorMessage: optionalString(source, "lastErrorMessage"),
    synced: optionalBoolean(source, "synced"),
  };
}

export function parseConfigurationJsonText(text: string): unknown {
  return configurationJson.parse(text) as unknown;
}

export function stringifyConfiguration(value: unknown): string {
  return configurationJson.stringify(value) as string;
}

export function jsonNumber(value: string): unknown {
  return configurationJson.parse(value) as unknown;
}
