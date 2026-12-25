import type {
  DesktopNotificationAdminAccess,
  DesktopNotificationChannel,
  DesktopNotificationChannelEditableField,
  DesktopNotificationChannelMutation,
  DesktopNotificationChannelTestResult,
  DesktopNotificationLevelPolicy,
  DesktopNotificationLevelPolicyMutation,
  DesktopNotificationTargetAccountOption,
} from "@desktop/contracts";
import { configurationJson } from "../configuration/json";

const channelFields = new Set<DesktopNotificationChannelEditableField>([
  "isEnabled",
  "name",
  "secretReference",
  "settings",
]);
function invalid(field: string): Error {
  return new Error(`通知管理响应字段 ${field} 格式错误`);
}

function record(value: unknown, field = "response"): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid(field);
  return value as Record<string, unknown>;
}

function exact(source: Record<string, unknown>, allowed: readonly string[]): void {
  if (Object.keys(source).some((key) => !allowed.includes(key))) throw invalid("response");
}

const has = (source: Record<string, unknown>, key: string) =>
  Object.prototype.hasOwnProperty.call(source, key);

function string(source: Record<string, unknown>, key: string): string {
  if (typeof source[key] !== "string") throw invalid(key);
  return source[key];
}

function optionalString(
  source: Record<string, unknown>,
  key: string,
  nullable = false,
): string | null | undefined {
  if (!has(source, key)) return undefined;
  if (nullable && source[key] === null) return null;
  return string(source, key);
}

function boolean(source: Record<string, unknown>, key: string): boolean {
  if (typeof source[key] !== "boolean") throw invalid(key);
  return source[key];
}

function optionalBoolean(source: Record<string, unknown>, key: string): boolean | undefined {
  return has(source, key) ? boolean(source, key) : undefined;
}

function version(source: Record<string, unknown>): string {
  const token = configurationJson.stringify(source.version) as string;
  if (!positiveInt64(token)) throw invalid("version");
  return token;
}

function timestamp(source: Record<string, unknown>, key: string): string {
  const value = string(source, key);
  if (!Number.isFinite(Date.parse(value))) throw invalid(key);
  return value;
}

function array(value: unknown, field: string): unknown[] {
  if (!Array.isArray(value)) throw invalid(field);
  return value;
}

export const parseNotificationsAdminJson = (text: string): unknown =>
  configurationJson.parse(text) as unknown;

export function parseNotificationChannels(value: unknown): DesktopNotificationChannel[] {
  return array(value, "channels").map((item) => {
    const source = record(item, "channel");
    exact(source, [
      "id",
      "name",
      "adapterCode",
      "isAvailable",
      "isEnabled",
      "settings",
      "hasSecret",
      "secretReference",
      "version",
      "updatedAt",
    ]);
    const settingsJson = has(source, "settings")
      ? (configurationJson.stringify(source.settings) as string)
      : undefined;
    return {
      id: string(source, "id"),
      ...(optionalString(source, "name") === undefined ? {} : { name: string(source, "name") }),
      ...(optionalString(source, "adapterCode") === undefined
        ? {}
        : { adapterCode: string(source, "adapterCode") }),
      ...(optionalBoolean(source, "isAvailable") === undefined
        ? {}
        : { isAvailable: boolean(source, "isAvailable") }),
      ...(optionalBoolean(source, "isEnabled") === undefined
        ? {}
        : { isEnabled: boolean(source, "isEnabled") }),
      ...(has(source, "hasSecret") ? { hasSecret: boolean(source, "hasSecret") } : {}),
      ...(settingsJson === undefined ? {} : { settingsJson }),
      ...(optionalString(source, "secretReference", true) === undefined
        ? {}
        : { secretReference: optionalString(source, "secretReference", true) }),
      ...(has(source, "version") ? { version: version(source) } : {}),
      ...(has(source, "updatedAt") ? { updatedAt: timestamp(source, "updatedAt") } : {}),
    };
  });
}

export function parseNotificationChannelAccess(
  value: unknown,
): DesktopNotificationAdminAccess<DesktopNotificationChannelEditableField> {
  return parseAccess(value, channelFields);
}

function parseAccess<TField extends string>(
  value: unknown,
  fields: ReadonlySet<TField>,
): DesktopNotificationAdminAccess<TField> {
  const source = record(value);
  exact(source, ["id", "editableFields"]);
  const editableFields = array(source.editableFields, "editableFields").map((field) => {
    if (typeof field !== "string" || !fields.has(field as TField)) throw invalid("editableFields");
    return field as TField;
  });
  const id = optionalString(source, "id", true);
  return { editableFields, ...(id === undefined || id === null ? {} : { id }) };
}

export function parseNotificationChannelMutation(
  value: unknown,
): DesktopNotificationChannelMutation {
  const source = record(value);
  exact(source, ["code", "version", "updatedAt"]);
  return {
    code: string(source, "code"),
    version: version(source),
    updatedAt: timestamp(source, "updatedAt"),
  };
}

function positiveInt64(value: unknown): value is string {
  return (
    typeof value === "string" &&
    /^[1-9]\d{0,18}$/.test(value) &&
    (value.length < 19 || value <= "9223372036854775807")
  );
}

export function parseSecretOptions(value: unknown): string[] {
  return array(value, "secretOptions").map((reference) => {
    if (
      typeof reference !== "string" ||
      reference.length > 4096 ||
      !/^vault:(record|kv):[\w-]+$/.test(reference)
    )
      throw invalid("secretReference");
    return reference;
  });
}

export function parseChannelTest(value: unknown): DesktopNotificationChannelTestResult {
  const source = record(value);
  exact(source, ["code", "adapterCode", "dryRun", "succeeded", "errorCode", "errorMessage"]);
  return {
    code: string(source, "code"),
    adapterCode: string(source, "adapterCode"),
    dryRun: boolean(source, "dryRun"),
    succeeded: boolean(source, "succeeded"),
    errorCode: optionalString(source, "errorCode", true),
    errorMessage: optionalString(source, "errorMessage", true),
  };
}

function policyVersion(source: Record<string, unknown>): DesktopNotificationLevelPolicyMutation {
  const level = source.level;
  if (level !== "info" && level !== "warning" && level !== "critical") throw invalid("level");
  return { level, version: version(source), updatedAt: timestamp(source, "updatedAt") };
}

export function parsePolicyMutation(value: unknown): DesktopNotificationLevelPolicyMutation {
  const source = record(value);
  exact(source, ["level", "version", "updatedAt"]);
  return policyVersion(source);
}

export function parsePolicies(value: unknown): DesktopNotificationLevelPolicy[] {
  return array(value, "policies").map((item) => {
    const source = record(item);
    exact(source, ["level", "name", "isEnabled", "targetAccountIds", "version", "updatedAt"]);
    const targetAccountIds = array(source.targetAccountIds, "targetAccountIds");
    if (!targetAccountIds.every(positiveInt64)) throw invalid("targetAccountIds");
    return {
      ...policyVersion(source),
      targetAccountIds,
      name: string(source, "name"),
      isEnabled: boolean(source, "isEnabled"),
    };
  });
}

export function parseRecipients(value: unknown): DesktopNotificationTargetAccountOption[] {
  return array(value, "accounts").map((item) => {
    const source = record(item);
    exact(source, [
      "accountId",
      "username",
      "displayName",
      "hasEmail",
      "hasTelegram",
      "telegramLabel",
      "hasPhoneNumber",
    ]);
    const accountId = source.accountId;
    if (!positiveInt64(accountId)) throw invalid("accountId");
    return {
      accountId,
      username: string(source, "username"),
      displayName: string(source, "displayName"),
      hasEmail: boolean(source, "hasEmail"),
      hasTelegram: boolean(source, "hasTelegram"),
      telegramLabel: optionalString(source, "telegramLabel", true),
      hasPhoneNumber: boolean(source, "hasPhoneNumber"),
    };
  });
}
