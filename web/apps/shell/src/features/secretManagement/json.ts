import type {
  DesktopJsonValue,
  DesktopSecretAccess,
  DesktopSecretDeleteResult,
  DesktopSecretMutation,
  DesktopSecretPage,
  DesktopSecretReveal,
} from "@desktop/contracts";

const invalid = () => new Error("密钥管理响应格式无效");
function record(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}
function exact(value: Record<string, unknown>, allowed: readonly string[]): void {
  if (Object.keys(value).some((key) => !allowed.includes(key))) throw invalid();
}
function text(value: unknown): string {
  if (typeof value !== "string") throw invalid();
  return value;
}
function bool(value: unknown): boolean {
  if (typeof value !== "boolean") throw invalid();
  return value;
}
function integer(value: unknown, allowZero = false): number {
  if (!Number.isSafeInteger(value) || Number(value) < (allowZero ? 0 : 1)) throw invalid();
  return Number(value);
}
function timestamp(value: unknown): string {
  const result = text(value);
  if (!Number.isFinite(Date.parse(result))) throw invalid();
  return result;
}
function json(value: unknown, depth = 0): DesktopJsonValue {
  if (depth > 20) throw invalid();
  if (value === null || typeof value === "string" || typeof value === "boolean") return value;
  if (typeof value === "number" && Number.isFinite(value)) return value;
  if (Array.isArray(value)) return value.map((entry) => json(entry, depth + 1));
  const source = record(value),
    result: Record<string, DesktopJsonValue> = {};
  for (const [key, entry] of Object.entries(source)) result[key] = json(entry, depth + 1);
  return result;
}
function jsonRecord(value: unknown): Record<string, DesktopJsonValue> {
  const result = json(value);
  if (!result || typeof result !== "object" || Array.isArray(result)) throw invalid();
  return result;
}

export function parseSecretAccess(value: unknown): DesktopSecretAccess {
  const source = record(value);
  exact(source, [
    "mfaRequired",
    "tpmReady",
    "activeProtectionMode",
    "hasUsbKey",
    "usbKeyId",
    "usbKeyLabel",
    "hasMasterPassword",
    "canUseUsbKey",
    "canSetPassword",
  ]);
  const mode = text(source.activeProtectionMode);
  if (!["tpm2", "usb-key", "password", "host-key", "none"].includes(mode)) throw invalid();
  return {
    mfaRequired: bool(source.mfaRequired),
    tpmReady: bool(source.tpmReady),
    activeProtectionMode: mode as DesktopSecretAccess["activeProtectionMode"],
    hasUsbKey: bool(source.hasUsbKey),
    ...(source.usbKeyId == null ? {} : { usbKeyId: text(source.usbKeyId) }),
    ...(source.usbKeyLabel == null ? {} : { usbKeyLabel: text(source.usbKeyLabel) }),
    hasMasterPassword: bool(source.hasMasterPassword),
    canUseUsbKey: bool(source.canUseUsbKey),
    canSetPassword: bool(source.canSetPassword),
  };
}
export function parseSecretPage(value: unknown): DesktopSecretPage {
  const source = record(value);
  exact(source, ["items", "total", "offset", "limit"]);
  if (!Array.isArray(source.items)) throw invalid();
  return {
    items: source.items.map((entry) => {
      const row = record(entry);
      exact(row, [
        "path",
        "name",
        "isDirectory",
        "protectionMode",
        "version",
        "updatedAt",
        "deleted",
        "kind",
        "expiresAt",
      ]);
      const mode = row.protectionMode == null ? "tpm2" : text(row.protectionMode);
      if (!["tpm2", "usb-key", "password", "host-key", "none"].includes(mode)) throw invalid();
      return {
        path: text(row.path),
        ...(row.kind == null ? {} : { kind: text(row.kind) }),
        ...(row.expiresAt == null ? {} : { expiresAt: timestamp(row.expiresAt) }),
        name: text(row.name),
        isDirectory: bool(row.isDirectory),
        protectionMode: mode as DesktopSecretAccess["activeProtectionMode"],
        ...(row.version == null ? {} : { version: integer(row.version) }),
        ...(row.updatedAt == null ? {} : { updatedAt: timestamp(row.updatedAt) }),
        ...(row.deleted == null ? {} : { deleted: bool(row.deleted) }),
      };
    }),
    total: integer(source.total, true),
    offset: integer(source.offset, true),
    limit: integer(source.limit),
  };
}
export function parseSecretReveal(value: unknown): DesktopSecretReveal {
  const source = record(value);
  exact(source, ["path", "version", "data"]);
  return {
    path: text(source.path),
    version: integer(source.version),
    data: jsonRecord(source.data),
  };
}
export function parseSecretMutation(value: unknown): DesktopSecretMutation {
  const source = record(value);
  exact(source, ["path", "version", "updatedAt", "deleted"]);
  if (source.deleted !== false) throw invalid();
  return {
    path: text(source.path),
    version: integer(source.version),
    updatedAt: timestamp(source.updatedAt),
    deleted: false,
  };
}
export function parseSecretDelete(value: unknown): DesktopSecretDeleteResult {
  const source = record(value);
  exact(source, ["path", "version", "deleted", "currentVersion", "currentVersionDeleted"]);
  if (source.deleted !== true) throw invalid();
  return {
    path: text(source.path),
    version: integer(source.version),
    deleted: true,
    currentVersion: integer(source.currentVersion),
    currentVersionDeleted: bool(source.currentVersionDeleted),
  };
}

export function parseProof(value: unknown) {
  const row = record(value);
  return {
    publicKeyOpenSsh: text(row.publicKeyOpenSsh),
    proofTimestampUnix: integer(row.proofTimestampUnix),
    proofSignatureBase64: text(row.proofSignatureBase64),
    parametersJson: text(row.parametersJson),
  };
}
export function parseGrant(value: unknown) {
  const row = record(value);
  return {
    challengeId: text(row.challengeId),
    bindingCode: text(row.bindingCode),
    requiredApprovals: integer(row.requiredApprovals),
    expiresAt: timestamp(row.expiresAt),
  };
}
export function parseApproval(value: unknown) {
  const row = record(value);
  return { status: text(row.status), approvalsCount: integer(row.approvalsCount, true) };
}
export function parseIssued(value: unknown) {
  const row = record(value);
  return { certificateLine: text(row.certificateLine), validBefore: timestamp(row.validBefore) };
}
export function parseCertificates(value: unknown) {
  const { items } = record(value);
  if (!Array.isArray(items)) throw invalid();
  return items.map((item) => {
    const row = record(item);
    return {
      id: text(row.id),
      keyId: text(row.keyId),
      environment: text(row.environment),
      validBefore: timestamp(row.validBefore),
      isRevoked: bool(row.isRevoked),
    };
  });
}
export function parseRevoked(value: unknown) {
  return bool(record(value).revoked);
}

export function parseVaultCount(value: unknown) {
  const obj = record(value);
  if ("affected" in obj) return integer(obj.affected, true);
  if ("imported" in obj) return integer(obj.imported, true);
  return integer(obj.result, true);
}
export function parseVaultArchive(value: unknown) {
  const obj = record(value);
  const raw = "archive" in obj ? obj.archive : obj.result;
  const result = text(raw);
  if (!result.startsWith("mistyberry") || result.length > 1572864) throw invalid();
  return result;
}
export function parseUpgradeProtection(value: unknown) {
  const obj = record(value);
  exact(obj, ["access", "migratedCount"]);
  return {
    access: parseSecretAccess(obj.access),
    migratedCount: integer(obj.migratedCount, true),
  };
}
export function parseSshCaSettings(value: unknown) {
  const obj = record(value);
  return {
    sshCaEnabled: bool(obj.sshCaEnabled),
    sshDevDefaultTtlMinutes: integer(obj.sshDevDefaultTtlMinutes),
    sshProdMaxTtlMinutes: integer(obj.sshProdMaxTtlMinutes),
    sshRequireApprovalAllEnvs: bool(obj.sshRequireApprovalAllEnvs),
    sshEnforceSourceAddress: bool(obj.sshEnforceSourceAddress),
    sshAllowRootPrincipal: bool(obj.sshAllowRootPrincipal),
  };
}
