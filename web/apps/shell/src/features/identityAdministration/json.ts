import { isEntityId } from "@desktop/contracts";
import type {
  DesktopUserGovernancePage,
  DesktopUserGovernanceRecord,
  DesktopUserGovernanceRevokeResult,
  DesktopIdentityAuthenticationStep,
  DesktopIdentitySecurityEditAccess,
  DesktopIdentitySecurityFieldName,
  DesktopIdentitySecuritySettings,
  DesktopIdentitySecurityUpdateResult,
} from "@desktop/contracts";

const steps = new Set<DesktopIdentityAuthenticationStep>([
  "authenticated",
  "bind-mfa",
  "change-password",
  "login",
  "verify-mfa",
]);
const booleanSecurityDefaults = {
  allowRootLogin: false,
  cibaLoginEnabled: true,
  passkeyLoginEnabled: true,
  passwordLoginEnabled: true,
  requireMfaForSudo: false,
  requirePasswordlessForAdmins: false,
  stepUpApprovalEnabled: true,
  webPasswordlessEnabled: false,
} as const;
const optionalNumericDefaults = {
  cibaChallengeTtlSeconds: 120,
  sudoElevationTtlMinutes: 15,
} as const;
const coreNumericFields = [
  "loginFailureLimit",
  "loginFailureWindowMinutes",
  "loginLockMinutes",
  "passwordMaxLength",
  "passwordMinLength",
  "sessionDurationHours",
  "sourceFailureLimit",
  "trustedDeviceDays",
] as const;
const securityFields = new Set<DesktopIdentitySecurityFieldName>([
  "allowRootLogin",
  "cibaChallengeTtlSeconds",
  "cibaLoginEnabled",
  "loginFailureLimit",
  "loginFailureWindowMinutes",
  "loginLockMinutes",
  "passkeyLoginEnabled",
  "passwordLoginEnabled",
  "passwordMaxLength",
  "passwordMinLength",
  "requireMfaForSudo",
  "requirePasswordlessForAdmins",
  "sessionDurationHours",
  "sourceFailureLimit",
  "stepUpApprovalEnabled",
  "sudoElevationTtlMinutes",
  "trustedDeviceDays",
  "webPasswordlessEnabled",
]);
const securityRanges: Record<
  (typeof coreNumericFields)[number] | keyof typeof optionalNumericDefaults,
  readonly [number, number]
> = {
  cibaChallengeTtlSeconds: [30, 600],
  loginFailureLimit: [1, 10_000],
  loginFailureWindowMinutes: [1, 1_440],
  loginLockMinutes: [1, 10_080],
  passwordMaxLength: [1, 128],
  passwordMinLength: [1, 128],
  sessionDurationHours: [1, 8_760],
  sourceFailureLimit: [1, 100_000],
  sudoElevationTtlMinutes: [1, 1_440],
  trustedDeviceDays: [1, 3_650],
};

function invalid(): Error {
  return Object.assign(new Error("身份治理服务响应格式错误"), { code: "INVALID_RESPONSE" });
}

function object(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}

function exactKeys(source: Record<string, unknown>, allowed: readonly string[]): void {
  if (Object.keys(source).some((key) => !allowed.includes(key))) throw invalid();
}

function text(value: unknown): string {
  if (typeof value !== "string") throw invalid();
  return value;
}

function identifier(value: unknown): string {
  const result = text(value);
  if (!isEntityId(result)) throw invalid();
  return result;
}

function timestamp(value: unknown): string {
  const result = text(value);
  if (Number.isNaN(Date.parse(result))) throw invalid();
  return result;
}

function integer(value: unknown, minimum = 0): number {
  if (!Number.isSafeInteger(value) || (value as number) < minimum) throw invalid();
  return value as number;
}

function strings(value: unknown): string[] {
  if (!Array.isArray(value) || value.some((item) => typeof item !== "string")) throw invalid();
  return [...value];
}

function securityFieldList(value: unknown): DesktopIdentitySecurityFieldName[] {
  const result = strings(value) as DesktopIdentitySecurityFieldName[];
  if (result.some((field) => !securityFields.has(field)) || new Set(result).size !== result.length)
    throw invalid();
  return result;
}

function optionalTimestamp(source: Record<string, unknown>, key: string): string | undefined {
  return key in source ? timestamp(source[key]) : undefined;
}

function record(value: unknown, kind: "sessions" | "devices"): DesktopUserGovernanceRecord {
  const source = object(value);
  const allowed =
    kind === "sessions"
      ? [
          "accountId",
          "createdAt",
          "editableFields",
          "expiresAt",
          "id",
          "revokedAt",
          "sourceIp",
          "step",
          "userAgent",
          "username",
        ]
      : [
          "accountId",
          "createdAt",
          "editableFields",
          "expiresAt",
          "id",
          "name",
          "revokedAt",
          "username",
        ];
  exactKeys(source, allowed);
  const result: DesktopUserGovernanceRecord = {
    id: identifier(source.id),
    editableFields: strings(source.editableFields),
  };
  if ("accountId" in source) result.accountId = identifier(source.accountId);
  if ("username" in source) result.username = text(source.username);
  const createdAt = optionalTimestamp(source, "createdAt");
  if (createdAt !== undefined) result.createdAt = createdAt;
  const expiresAt = optionalTimestamp(source, "expiresAt");
  if (expiresAt !== undefined) result.expiresAt = expiresAt;
  if ("revokedAt" in source)
    result.revokedAt = source.revokedAt === null ? null : timestamp(source.revokedAt);
  if (kind === "sessions") {
    if ("sourceIp" in source) result.sourceIp = text(source.sourceIp);
    if ("userAgent" in source) result.userAgent = text(source.userAgent);
    if ("step" in source) {
      const step = text(source.step) as DesktopIdentityAuthenticationStep;
      if (!steps.has(step)) throw invalid();
      result.step = step;
    }
  } else if ("name" in source) result.name = text(source.name);
  return result;
}

export function parseIdentityAdministrationPage(
  value: unknown,
  kind: "sessions" | "devices",
): DesktopUserGovernancePage {
  const source = object(value);
  exactKeys(source, ["items", "total"]);
  if (!Array.isArray(source.items)) throw invalid();
  return { items: source.items.map((item) => record(item, kind)), total: integer(source.total) };
}

export function parseIdentityAdministrationRevoke(
  value: unknown,
): DesktopUserGovernanceRevokeResult {
  const source = object(value);
  exactKeys(source, ["id"]);
  return { id: identifier(source.id) };
}

export function parseIdentitySecuritySettings(value: unknown): DesktopIdentitySecuritySettings {
  const source = object(value);
  exactKeys(source, [...securityFields, "editableFields"]);
  const numericEntries: Array<[string, number]> = coreNumericFields.map((field) => {
    const num = integer(source[field], 1);
    const [, maximum] = securityRanges[field];
    if (num > maximum) throw invalid();
    return [field, num];
  });
  for (const [field, fallback] of Object.entries(optionalNumericDefaults) as Array<
    [keyof typeof optionalNumericDefaults, number]
  >) {
    if (field in source) {
      const num = integer(source[field], securityRanges[field][0]);
      if (num > securityRanges[field][1]) throw invalid();
      numericEntries.push([field, num]);
    } else {
      numericEntries.push([field, fallback]);
    }
  }
  const booleanEntries: Array<[string, boolean]> = (
    Object.entries(booleanSecurityDefaults) as Array<
      [keyof typeof booleanSecurityDefaults, boolean]
    >
  ).map(([field, fallback]) => {
    if (field in source) {
      if (typeof source[field] !== "boolean") throw invalid();
      return [field, source[field] as boolean];
    }
    return [field, fallback];
  });
  const result = Object.fromEntries([
    ...numericEntries,
    ...booleanEntries,
  ]) as unknown as DesktopIdentitySecuritySettings;
  result.editableFields = securityFieldList(source.editableFields);
  if (result.passwordMinLength > result.passwordMaxLength) throw invalid();
  return result;
}

export function parseIdentitySecurityEditAccess(value: unknown): DesktopIdentitySecurityEditAccess {
  const source = object(value);
  exactKeys(source, ["editableFields"]);
  return { editableFields: securityFieldList(source.editableFields) };
}

export function parseIdentitySecurityUpdate(value: unknown): DesktopIdentitySecurityUpdateResult {
  const source = object(value);
  exactKeys(source, ["success"]);
  if (source.success !== true) throw invalid();
  return { success: true };
}
