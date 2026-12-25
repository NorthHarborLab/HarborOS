import type {
  DesktopNotificationChannelUpdate,
  DesktopNotificationChannelTestInput,
  DesktopNotificationLevelPolicyUpdate,
} from "@desktop/contracts";
const versionPattern = /^[1-9][0-9]{0,18}$/;
const maximumVersion = "9223372036854775807";

export function invalidNotificationAdmin(): Error {
  return Object.assign(new Error("通知管理请求参数无效"), {
    code: "INVALID_ARGUMENT",
    status: 400,
  });
}

export function notificationObject(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalidNotificationAdmin();
  return value as Record<string, unknown>;
}

export function notificationExactKeys(
  source: Record<string, unknown>,
  allowed: readonly string[],
): void {
  if (Object.keys(source).some((key) => !allowed.includes(key))) throw invalidNotificationAdmin();
}

function text(value: unknown, maximum: number): string {
  if (typeof value !== "string" || !value.trim() || value.length > maximum)
    throw invalidNotificationAdmin();
  return value.trim();
}

export function notificationChannelCode(value: unknown): "email" | "telegram" {
  if (value !== "email" && value !== "telegram") throw invalidNotificationAdmin();
  return value;
}
function positiveInt64(value: unknown): string {
  if (
    typeof value !== "string" ||
    !versionPattern.test(value) ||
    (value.length === maximumVersion.length && value > maximumVersion)
  )
    throw invalidNotificationAdmin();
  return value;
}

function boolean(value: unknown): boolean {
  if (typeof value !== "boolean") throw invalidNotificationAdmin();
  return value;
}

const emailPattern = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

export function notificationChannelUpdate(
  code: "email" | "telegram",
  value: unknown,
): DesktopNotificationChannelUpdate {
  const source = notificationObject(value);
  notificationExactKeys(source, [
    "name",
    "isEnabled",
    "secretReference",
    "settingsJson",
    "version",
  ]);
  const isEnabled = boolean(source.isEnabled);
  const secretReference =
    source.secretReference === null ? null : text(source.secretReference, 4096);
  if (secretReference !== null && !/^vault:(record|kv):[A-Za-z0-9_-]+$/.test(secretReference))
    throw invalidNotificationAdmin();
  const settingsJson = text(source.settingsJson, 10000);
  let settings: Record<string, unknown>;
  try {
    settings = notificationObject(JSON.parse(settingsJson));
  } catch {
    throw invalidNotificationAdmin();
  }
  notificationExactKeys(
    settings,
    code === "email"
      ? ["host", "port", "enableSsl", "username", "fromAddress", "fromName"]
      : ["timeoutSeconds"],
  );
  for (const [key, item] of Object.entries(settings)) {
    if (key === "port" || key === "timeoutSeconds") {
      if (
        typeof item !== "number" ||
        !Number.isInteger(item) ||
        (key === "port" ? item < 1 || item > 65535 : item < 2 || item > 60)
      )
        throw invalidNotificationAdmin();
    } else if (key === "enableSsl") boolean(item);
    else {
      const field = text(item, 500);
      if (key === "fromAddress" && !emailPattern.test(field)) throw invalidNotificationAdmin();
    }
  }
  if (isEnabled && code === "email" && (!settings.host || !settings.fromAddress))
    throw invalidNotificationAdmin();
  if (isEnabled && (code === "telegram" || settings.username) && !secretReference)
    throw invalidNotificationAdmin();
  return {
    name: text(source.name, 100),
    isEnabled,
    secretReference,
    settingsJson,
    version: positiveInt64(source.version),
  };
}

export function notificationTestInput(
  code: "email" | "telegram",
  value: unknown,
): DesktopNotificationChannelTestInput {
  const input = notificationObject(value);
  notificationExactKeys(input, ["target", "dryRun"]);
  const target = text(input.target, code === "email" ? 320 : 64);
  if (code === "email" && !emailPattern.test(target)) throw invalidNotificationAdmin();
  return { target, dryRun: boolean(input.dryRun) };
}

export function notificationPolicyUpdate(value: unknown): DesktopNotificationLevelPolicyUpdate {
  const input = notificationObject(value);
  notificationExactKeys(input, ["isEnabled", "targetAccountIds", "version"]);
  if (!Array.isArray(input.targetAccountIds)) throw invalidNotificationAdmin();
  const targetAccountIds = [...new Set(Array.from(input.targetAccountIds, positiveInt64))];
  if (targetAccountIds.length > 1000) throw invalidNotificationAdmin();
  return {
    isEnabled: boolean(input.isEnabled),
    targetAccountIds,
    version: positiveInt64(input.version),
  };
}
