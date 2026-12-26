import {
  isEntityId,
  type DesktopCreateRemoteHostInput,
  type DesktopCreateTerminalTicketInput,
  type DesktopHostTerminal,
  type DesktopHostTerminalMethod,
  type DesktopProbeRemoteHostInput,
  type DesktopRemoteHostAuthType,
  type DesktopTerminalTargetKind,
  type DesktopUpdateRemoteHostInput,
} from "@desktop/contracts";

const validAuthTypes = new Set<DesktopRemoteHostAuthType>(["private-key", "password"]);
const validTargetKinds = new Set<DesktopTerminalTargetKind>(["local", "remote", "docker-exec"]);
const containerIdPattern = /^[A-Za-z0-9][A-Za-z0-9_.-]{0,127}$/;

function invalid(): Error {
  return Object.assign(new Error("终端管理请求参数无效"), {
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
  if (!Number.isSafeInteger(value) || (value as number) < minimum || (value as number) > maximum)
    throw invalid();
  return value as number;
}

function entityId(value: unknown): string {
  if (!isEntityId(value)) throw invalid();
  return value;
}

function requiredText(value: unknown, maxLength: number): string {
  if (
    typeof value !== "string" ||
    !value.trim() ||
    value.length > maxLength ||
    /[\0\r\n]/.test(value)
  )
    throw invalid();
  return value.trim();
}

function optionalNullableText(value: unknown, maxLength: number): string | null | undefined {
  if (value === undefined) return undefined;
  if (value === null) return null;
  if (typeof value !== "string" || value.length > maxLength || /[\0\r\n]/.test(value))
    throw invalid();
  return value;
}

function parseTags(value: unknown): string[] | undefined {
  if (value === undefined) return undefined;
  if (
    !Array.isArray(value) ||
    value.length > 20 ||
    value.some((tag) => typeof tag !== "string" || !tag.trim() || tag.length > 40)
  )
    throw invalid();
  return value.map((tag) => (tag as string).trim());
}

function parseCreateRemoteHostInput(value: unknown): DesktopCreateRemoteHostInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, [
    "name",
    "host",
    "port",
    "username",
    "authType",
    "secretReference",
    "passphraseSecretReference",
    "pinnedFingerprint",
    "defaultCwd",
    "defaultShell",
    "tags",
    "description",
  ]);
  const name = requiredText(source.name, 100);
  const host = requiredText(source.host, 255);
  if (/[\s/\\]/.test(host)) throw invalid();
  const username = requiredText(source.username, 64);
  if (/[\s/\\:]/.test(username)) throw invalid();
  if (
    typeof source.authType !== "string" ||
    !validAuthTypes.has(source.authType as DesktopRemoteHostAuthType)
  )
    throw invalid();
  const secretReference = requiredText(source.secretReference, 4096);
  const result: DesktopCreateRemoteHostInput = {
    name,
    host,
    username,
    authType: source.authType as DesktopRemoteHostAuthType,
    secretReference,
  };
  if (source.port !== undefined) result.port = integer(source.port, 1, 65_535);
  const passphrase = optionalNullableText(source.passphraseSecretReference, 4096);
  if (passphrase !== undefined) result.passphraseSecretReference = passphrase;
  const fingerprint = optionalNullableText(source.pinnedFingerprint, 256);
  if (fingerprint !== undefined) result.pinnedFingerprint = fingerprint;
  const defaultCwd = optionalNullableText(source.defaultCwd, 512);
  if (defaultCwd !== undefined) result.defaultCwd = defaultCwd;
  const defaultShell = optionalNullableText(source.defaultShell, 256);
  if (defaultShell !== undefined) result.defaultShell = defaultShell;
  const tags = parseTags(source.tags);
  if (tags !== undefined) result.tags = tags;
  const description = optionalNullableText(source.description, 500);
  if (description !== undefined) result.description = description;
  return result;
}

function parseUpdateRemoteHostInput(value: unknown): DesktopUpdateRemoteHostInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, [
    "name",
    "host",
    "port",
    "username",
    "authType",
    "secretReference",
    "passphraseSecretReference",
    "pinnedFingerprint",
    "defaultCwd",
    "defaultShell",
    "tags",
    "description",
    "version",
  ]);
  const name = requiredText(source.name, 100);
  const host = requiredText(source.host, 255);
  if (/[\s/\\]/.test(host)) throw invalid();
  const username = requiredText(source.username, 64);
  if (/[\s/\\:]/.test(username)) throw invalid();
  if (
    typeof source.authType !== "string" ||
    !validAuthTypes.has(source.authType as DesktopRemoteHostAuthType)
  )
    throw invalid();
  const result: DesktopUpdateRemoteHostInput = {
    name,
    host,
    username,
    authType: source.authType as DesktopRemoteHostAuthType,
  };
  if (source.port !== undefined) result.port = integer(source.port, 1, 65_535);
  if (source.secretReference !== undefined) {
    result.secretReference = requiredText(source.secretReference, 4096);
  }
  const passphrase = optionalNullableText(source.passphraseSecretReference, 4096);
  if (passphrase !== undefined) result.passphraseSecretReference = passphrase;
  const fingerprint = optionalNullableText(source.pinnedFingerprint, 256);
  if (fingerprint !== undefined) result.pinnedFingerprint = fingerprint;
  const defaultCwd = optionalNullableText(source.defaultCwd, 512);
  if (defaultCwd !== undefined) result.defaultCwd = defaultCwd;
  const defaultShell = optionalNullableText(source.defaultShell, 256);
  if (defaultShell !== undefined) result.defaultShell = defaultShell;
  const tags = parseTags(source.tags);
  if (tags !== undefined) result.tags = tags;
  const description = optionalNullableText(source.description, 500);
  if (description !== undefined) result.description = description;
  if (source.version !== undefined)
    result.version = integer(source.version, 0, Number.MAX_SAFE_INTEGER);
  return result;
}

function parseProbeInput(value: unknown): DesktopProbeRemoteHostInput | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["trustFingerprint"]);
  const result: DesktopProbeRemoteHostInput = {};
  if (source.trustFingerprint !== undefined) {
    result.trustFingerprint = requiredText(source.trustFingerprint, 256);
  }
  return Object.keys(result).length ? result : undefined;
}

function parseTerminalTicketInput(value: unknown): DesktopCreateTerminalTicketInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, [
    "targetKind",
    "remoteHostId",
    "containerId",
    "sudo",
    "cwd",
    "shell",
    "cols",
    "rows",
    "trustFingerprint",
  ]);
  if (
    typeof source.targetKind !== "string" ||
    !validTargetKinds.has(source.targetKind as DesktopTerminalTargetKind)
  )
    throw invalid();
  const targetKind = source.targetKind as DesktopTerminalTargetKind;
  const result: DesktopCreateTerminalTicketInput = { targetKind };
  if (source.remoteHostId !== undefined) result.remoteHostId = entityId(source.remoteHostId);
  if (source.containerId !== undefined) {
    if (typeof source.containerId !== "string" || !containerIdPattern.test(source.containerId))
      throw invalid();
    result.containerId = source.containerId;
  }
  if (targetKind === "remote" && !result.remoteHostId) throw invalid();
  if (targetKind === "docker-exec" && !result.containerId) throw invalid();
  if (source.sudo !== undefined) {
    if (typeof source.sudo !== "boolean") throw invalid();
    result.sudo = source.sudo;
  }
  if (source.cwd !== undefined) {
    result.cwd = source.cwd === null || source.cwd === "" ? null : requiredText(source.cwd, 512);
  }
  if (source.shell !== undefined) result.shell = requiredText(source.shell, 256);
  if (source.cols !== undefined) result.cols = integer(source.cols, 10, 1000);
  if (source.rows !== undefined) result.rows = integer(source.rows, 4, 500);
  if (source.trustFingerprint !== undefined)
    result.trustFingerprint = requiredText(source.trustFingerprint, 256);
  return result;
}

export async function dispatchHostTerminal(
  method: DesktopHostTerminalMethod,
  raw: unknown,
  capability?: DesktopHostTerminal,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("模块未声明宿主机终端管理能力"), {
      code: "FORBIDDEN",
      status: 403,
    });
  const params = record(raw);
  switch (method) {
    case "hostTerminal.remoteHosts":
      exact(params, []);
      return capability.remoteHosts();
    case "hostTerminal.secretOptions":
      exact(params, []);
      return capability.secretOptions();
    case "hostTerminal.createRemoteHost":
      exact(params, ["input"]);
      return capability.createRemoteHost(parseCreateRemoteHostInput(params.input));
    case "hostTerminal.updateRemoteHost":
      exact(params, ["id", "input"]);
      return capability.updateRemoteHost(
        entityId(params.id),
        parseUpdateRemoteHostInput(params.input),
      );
    case "hostTerminal.deleteRemoteHost": {
      exact(params, ["id", "version"]);
      const id = entityId(params.id);
      const version =
        params.version === undefined
          ? undefined
          : integer(params.version, 0, Number.MAX_SAFE_INTEGER);
      return version === undefined
        ? capability.deleteRemoteHost(id)
        : capability.deleteRemoteHost(id, version);
    }
    case "hostTerminal.probeRemoteHost": {
      exact(params, ["id", "input"]);
      const id = entityId(params.id);
      const input = parseProbeInput(params.input);
      return input === undefined
        ? capability.probeRemoteHost(id)
        : capability.probeRemoteHost(id, input);
    }
    case "hostTerminal.createTerminalTicket":
      exact(params, ["input"]);
      return capability.createTerminalTicket(parseTerminalTicketInput(params.input));
    default:
      throw invalid();
  }
}
