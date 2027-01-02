import type {
  DesktopJsonValue,
  DesktopSecretMaterial,
  DesktopSecretManagement,
  DesktopSecretManagementMethod,
  DesktopSecretScope,
} from "@desktop/contracts";

const invalid = () =>
  Object.assign(new Error("密钥管理请求参数无效"), { code: "INVALID_ARGUMENT", status: 400 });

function record(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}

function exact(value: Record<string, unknown>, allowed: readonly string[]): void {
  if (Object.keys(value).some((key) => !allowed.includes(key))) throw invalid();
}

function scope(value: unknown): DesktopSecretScope | undefined {
  if (value === undefined) return undefined;
  if (value !== "personal" && value !== "service") throw invalid();
  return value;
}

function path(value: unknown, optional = false): string | undefined {
  if (value === undefined && optional) return undefined;
  if (
    typeof value !== "string" ||
    value.length > 512 ||
    value.startsWith("/") ||
    value.endsWith("/") ||
    value.split("/").some((part) => !part || part === "." || part === "..")
  )
    throw invalid();
  return value;
}

function integer(value: unknown, minimum: number, maximum: number): number {
  if (!Number.isSafeInteger(value) || Number(value) < minimum || Number(value) > maximum)
    throw invalid();
  return Number(value);
}

function mfaCode(value: unknown): string | undefined {
  if (value === undefined) return undefined;
  if (typeof value !== "string" || !/^[0-9]{6,10}$/.test(value)) throw invalid();
  return value;
}

function password(value: unknown, optional = true): string | undefined {
  if (optional && value === undefined) return;
  if (typeof value !== "string" || value.length < 12 || value.length > 256 || !value.trim())
    throw invalid();
  return value;
}

function optionalText(value: unknown, maxLen: number): string | undefined {
  if (value === undefined) return undefined;
  if (typeof value !== "string" || value.length > maxLen) throw invalid();
  return value;
}

function boolField(value: unknown): boolean {
  if (typeof value !== "boolean") throw invalid();
  return value;
}

function jsonValue(value: unknown, depth = 0): DesktopJsonValue {
  if (depth > 20) throw invalid();
  if (value === null || typeof value === "string" || typeof value === "boolean") return value;
  if (typeof value === "number" && Number.isFinite(value)) return value;
  if (Array.isArray(value)) return value.map((entry) => jsonValue(entry, depth + 1));
  const source = record(value);
  const result: Record<string, DesktopJsonValue> = {};
  for (const [key, entry] of Object.entries(source)) {
    if (!key || key.length > 256) throw invalid();
    result[key] = jsonValue(entry, depth + 1);
  }
  return result;
}

function data(value: unknown): Record<string, DesktopJsonValue> {
  const source = record(value);
  const result = jsonValue(source);
  if (Array.isArray(result) || result === null || typeof result !== "object") throw invalid();
  return result;
}

export async function dispatchSecretManagement(
  method: DesktopSecretManagementMethod,
  raw: unknown,
  capability?: DesktopSecretManagement,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("密钥管理能力不可用"), { code: "FORBIDDEN", status: 403 });
  const params = record(raw);
  switch (method) {
    case "secretManagement.detectUsbKey":
      exact(params, []);
      return capability.detectUsbKey();
    case "secretManagement.lockUsbKey":
      exact(params, []);
      return capability.lockUsbKey();
    case "secretManagement.unlockUsbKey": {
      exact(params, ["input"]);
      if (params.input === undefined) return capability.unlockUsbKey();
      const input = record(params.input);
      exact(input, ["expectedKeyDiskId", "pin"]);
      return capability.unlockUsbKey({
        expectedKeyDiskId: optionalText(input.expectedKeyDiskId, 128),
        pin: optionalText(input.pin, 128),
      });
    }
    case "secretManagement.initAndBindUsbKey": {
      exact(params, ["input"]);
      const input = record(params.input);
      exact(input, ["label", "pin", "mfaCode", "currentMasterPassword"]);
      const label = optionalText(input.label, 128);
      if (!label || !label.trim()) throw invalid();
      return capability.initAndBindUsbKey({
        label,
        pin: optionalText(input.pin, 128),
        mfaCode: mfaCode(input.mfaCode),
        currentMasterPassword: password(input.currentMasterPassword),
      });
    }
    case "secretManagement.unbindUsbKey": {
      exact(params, ["input"]);
      const input = record(params.input);
      exact(input, ["mfaCode", "newMasterPassword"]);
      return capability.unbindUsbKey({
        mfaCode: mfaCode(input.mfaCode),
        newMasterPassword: password(input.newMasterPassword),
      });
    }
    case "secretManagement.upgradeProtection": {
      exact(params, ["input"]);
      const input = record(params.input);
      exact(input, ["targetMode", "mfaCode", "currentMasterPassword"]);
      if (input.targetMode !== "tpm2" && input.targetMode !== "usb-key") throw invalid();
      return capability.upgradeProtection({
        targetMode: input.targetMode,
        mfaCode: mfaCode(input.mfaCode),
        currentMasterPassword: password(input.currentMasterPassword),
      });
    }
    case "secretManagement.getSshSettings":
      exact(params, []);
      return capability.getSshSettings();
    case "secretManagement.updateSshSettings": {
      exact(params, ["settings"]);
      const s = record(params.settings);
      exact(s, [
        "sshCaEnabled",
        "sshDevDefaultTtlMinutes",
        "sshProdMaxTtlMinutes",
        "sshRequireApprovalAllEnvs",
        "sshEnforceSourceAddress",
        "sshAllowRootPrincipal",
      ]);
      return capability.updateSshSettings({
        sshCaEnabled: boolField(s.sshCaEnabled),
        sshDevDefaultTtlMinutes: integer(s.sshDevDefaultTtlMinutes, 5, 1440),
        sshProdMaxTtlMinutes: integer(s.sshProdMaxTtlMinutes, 5, 120),
        sshRequireApprovalAllEnvs: boolField(s.sshRequireApprovalAllEnvs),
        sshEnforceSourceAddress: boolField(s.sshEnforceSourceAddress),
        sshAllowRootPrincipal: boolField(s.sshAllowRootPrincipal),
      });
    }
    case "secretManagement.renameFolder":
    case "secretManagement.deleteFolder":
    case "secretManagement.exportRecovery":
    case "secretManagement.restoreRecovery": {
      exact(params, ["input"]);
      const input = record(params.input);
      const code = mfaCode(input.mfaCode);
      if (method === "secretManagement.deleteFolder") {
        exact(input, ["path", "scope", "mfaCode", "masterPassword"]);
        return capability.deleteFolder({
          path: path(input.path)!,
          scope: scope(input.scope),
          mfaCode: code,
          masterPassword: password(input.masterPassword),
        });
      }
      const auth = { mfaCode: code, masterPassword: password(input.masterPassword) };
      if (method === "secretManagement.renameFolder") {
        exact(input, ["path", "name", "scope", "mfaCode", "masterPassword"]);
        return capability.renameFolder({
          ...auth,
          scope: scope(input.scope),
          path: path(input.path)!,
          name: path(input.name)!,
        });
      }
      const credential = password(input.password, false)!;
      if (method === "secretManagement.exportRecovery") {
        exact(input, ["password", "mfaCode", "masterPassword"]);
        return capability.exportRecovery({ ...auth, password: credential });
      }
      exact(input, ["password", "archive", "folder", "mfaCode", "masterPassword"]);
      if (
        typeof input.archive !== "string" ||
        input.archive.length > 1572864 ||
        !input.archive.startsWith("mistyberry")
      )
        throw invalid();
      return capability.restoreRecovery({
        ...auth,
        password: credential,
        archive: input.archive,
        folder: path(input.folder)!,
      });
    }
    case "secretManagement.access":
      exact(params, ["scope"]);
      return capability.access(scope(params.scope));
    case "secretManagement.list": {
      exact(params, ["query"]);
      const query = record(params.query);
      exact(query, ["prefix", "offset", "limit", "view", "search", "scope"]);
      if (query.view !== undefined && query.view !== "keys" && query.view !== "folders")
        throw invalid();
      if (
        query.search !== undefined &&
        (typeof query.search !== "string" || query.search.length > 128)
      )
        throw invalid();
      return capability.list({
        view: query.view,
        search: query.search,
        scope: scope(query.scope),
        ...(query.prefix === undefined ? {} : { prefix: path(query.prefix, true) }),
        offset: integer(query.offset, 0, 2_147_483_647),
        limit: integer(query.limit, 1, 100),
      });
    }
    case "secretManagement.reveal":
      exact(params, ["path", "mfaCode", "masterPassword", "scope"]);
      return capability.reveal(
        path(params.path)!,
        mfaCode(params.mfaCode),
        password(params.masterPassword),
        scope(params.scope),
      );
    case "secretManagement.create":
      exact(params, ["path", "data", "material", "masterPassword", "scope"]);
      return capability.create(
        path(params.path)!,
        data(params.data),
        material(params.material),
        password(params.masterPassword),
        scope(params.scope),
      );
    case "secretManagement.startSsh": {
      exact(params, ["input"]);
      const input = record(params.input);
      exact(input, [
        "path",
        "version",
        "environment",
        "principal",
        "ttlMinutes",
        "sourceAddressCidr",
        "mfaCode",
        "masterPassword",
      ]);
      const { environment, principal, sourceAddressCidr } = input;
      if (
        (environment !== "dev" && environment !== "test" && environment !== "prod") ||
        typeof principal !== "string" ||
        !/^[a-z_][a-z0-9_-]{0,31}$/.test(principal) ||
        typeof sourceAddressCidr !== "string" ||
        sourceAddressCidr.length > 64
      )
        throw invalid();
      return capability.startSsh({
        path: path(input.path)!,
        version: integer(input.version, 1, 2147483647),
        environment,
        principal,
        sourceAddressCidr,
        ttlMinutes: integer(input.ttlMinutes, 1, 1440),
        mfaCode: mfaCode(input.mfaCode),
        masterPassword: password(input.masterPassword),
      });
    }
    case "secretManagement.certificates":
      exact(params, []);
      return capability.certificates();
    case "secretManagement.issueSsh":
    case "secretManagement.checkSsh":
    case "secretManagement.revokeSsh":
      exact(params, ["id"]);
      if (typeof params.id !== "string" || !/^[1-9][0-9]{0,18}$/.test(params.id)) throw invalid();
      if (method === "secretManagement.issueSsh") return capability.issueSsh(params.id);
      if (method === "secretManagement.revokeSsh") return capability.revokeSsh(params.id);
      return capability.checkSsh(params.id);
    case "secretManagement.update":
      exact(params, ["path", "version", "data", "mfaCode", "masterPassword", "scope"]);
      return capability.update(
        path(params.path)!,
        integer(params.version, 1, 2_147_483_647),
        data(params.data),
        mfaCode(params.mfaCode),
        password(params.masterPassword),
        scope(params.scope),
      );
    case "secretManagement.remove":
      exact(params, ["path", "version", "masterPassword", "scope"]);
      return capability.remove(
        path(params.path)!,
        integer(params.version, 1, 2_147_483_647),
        password(params.masterPassword),
        scope(params.scope),
      );
    default:
      throw invalid();
  }
}

function material(value: unknown): DesktopSecretMaterial | undefined {
  if (value === undefined) return;
  const source = record(value);
  exact(source, ["kind", "generate", "hosts", "days", "expiresAt"]);
  const { kind, generate, hosts, expiresAt, days } = source;
  if (
    kind !== "folder" &&
    kind !== "apiKey" &&
    kind !== "token" &&
    kind !== "signing" &&
    kind !== "custom" &&
    kind !== "tls" &&
    kind !== "ssh"
  )
    throw invalid();
  if (generate !== undefined && typeof generate !== "boolean") throw invalid();
  if (hosts !== undefined && (typeof hosts !== "string" || hosts.length > 1024)) throw invalid();
  if (
    expiresAt !== undefined &&
    (typeof expiresAt !== "string" || !Number.isFinite(Date.parse(expiresAt)))
  )
    throw invalid();
  return {
    kind,
    generate,
    hosts,
    expiresAt,
    days: days === undefined ? undefined : integer(days, 1, 3650),
  };
}
