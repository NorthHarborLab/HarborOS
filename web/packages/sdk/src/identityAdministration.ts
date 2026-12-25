import type {
  DesktopIdentityAdministration,
  DesktopIdentityAdministrationMethod,
  DesktopIdentitySecurityFieldName,
  DesktopIdentitySecurityPatch,
} from "@desktop/contracts";

const booleanFields = [
  "allowRootLogin",
  "cibaLoginEnabled",
  "passkeyLoginEnabled",
  "passwordLoginEnabled",
  "requireMfaForSudo",
  "requirePasswordlessForAdmins",
  "stepUpApprovalEnabled",
  "webPasswordlessEnabled",
] as const;
const numericFields = [
  "cibaChallengeTtlSeconds",
  "loginFailureLimit",
  "loginFailureWindowMinutes",
  "loginLockMinutes",
  "passwordMaxLength",
  "passwordMinLength",
  "sessionDurationHours",
  "sourceFailureLimit",
  "sudoElevationTtlMinutes",
  "trustedDeviceDays",
] as const;
const securityFields = [
  ...booleanFields,
  ...numericFields,
] as const satisfies readonly DesktopIdentitySecurityFieldName[];
const ranges: Record<(typeof numericFields)[number], readonly [number, number]> = {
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
  return Object.assign(new Error("身份治理请求参数无效"), {
    code: "INVALID_ARGUMENT",
    status: 400,
  });
}

function object(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}

function exactKeys(source: Record<string, unknown>, allowed: readonly string[]): void {
  if (Object.keys(source).some((key) => !allowed.includes(key))) throw invalid();
}

function securityPatch(value: unknown): DesktopIdentitySecurityPatch {
  const source = object(value);
  exactKeys(source, securityFields);
  if (!Object.keys(source).length) throw invalid();
  const result: DesktopIdentitySecurityPatch = {};
  for (const field of booleanFields) {
    if (!(field in source)) continue;
    const rawBool = source[field];
    if (typeof rawBool !== "boolean") throw invalid();
    result[field] = rawBool;
  }
  for (const field of numericFields) {
    if (!(field in source)) continue;
    const number = source[field];
    const [minimum, maximum] = ranges[field];
    if (
      !Number.isSafeInteger(number) ||
      (number as number) < minimum ||
      (number as number) > maximum
    )
      throw invalid();
    result[field] = number as number;
  }
  if (
    result.passwordMinLength !== undefined &&
    result.passwordMaxLength !== undefined &&
    result.passwordMinLength > result.passwordMaxLength
  )
    throw invalid();
  return result;
}

export async function dispatchIdentityAdministration(
  method: DesktopIdentityAdministrationMethod,
  raw: unknown,
  capability?: DesktopIdentityAdministration,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("模块未声明身份治理能力"), {
      code: "FORBIDDEN",
      status: 403,
    });
  const params = object(raw);
  switch (method) {
    case "identityAdministration.security":
      exactKeys(params, []);
      return capability.security();
    case "identityAdministration.securityEditAccess":
      exactKeys(params, []);
      return capability.securityEditAccess();
    case "identityAdministration.updateSecurity":
      exactKeys(params, ["patch"]);
      return capability.updateSecurity(securityPatch(params.patch));
    default:
      throw invalid();
  }
}
