import type {
  DesktopHostSftp,
  DesktopHostSftpMethod,
  DesktopSftpDeleteInput,
  DesktopSftpPermissionsInput,
  DesktopSftpRenameInput,
  DesktopSftpStartTransferInput,
  DesktopSftpWriteTextInput,
} from "@desktop/contracts";

const MAX_TEXT_CHARS = 2 * 1024 * 1024;
const defined = <T extends object>(value: T): T =>
  Object.fromEntries(Object.entries(value).filter(([, item]) => item !== undefined)) as T;

function invalid(): Error {
  return Object.assign(new Error("远程文件请求参数无效"), {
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

function hostId(value: unknown): string {
  if (typeof value !== "string" || !/^[1-9][0-9]{0,19}$/.test(value)) throw invalid();
  return value;
}

function jobId(value: unknown): string {
  if (typeof value !== "string" || !/^[A-Za-z0-9_-]{1,128}$/.test(value)) throw invalid();
  return value;
}

/** Absolute POSIX path without NUL or line breaks; used for remote and local targets. */
function absolutePath(value: unknown): string {
  if (
    typeof value !== "string" ||
    !value.startsWith("/") ||
    value.length > 4096 ||
    /[\0\r\n]/.test(value)
  )
    throw invalid();
  return value;
}

function optionalBoolean(value: unknown): boolean | undefined {
  if (value === undefined) return undefined;
  if (typeof value !== "boolean") throw invalid();
  return value;
}

function parseRename(value: unknown): DesktopSftpRenameInput {
  const source = record(value);
  exact(source, ["fromPath", "toPath", "overwrite"]);
  const result: DesktopSftpRenameInput = {
    fromPath: absolutePath(source.fromPath),
    toPath: absolutePath(source.toPath),
  };
  const overwrite = optionalBoolean(source.overwrite);
  if (overwrite !== undefined) result.overwrite = overwrite;
  return result;
}

function parseDelete(value: unknown): DesktopSftpDeleteInput {
  const source = record(value);
  exact(source, ["path", "recursive"]);
  const path = absolutePath(source.path);
  if (path.replace(/\/+$/, "") === "") throw invalid();
  const result: DesktopSftpDeleteInput = { path };
  const recursive = optionalBoolean(source.recursive);
  if (recursive !== undefined) result.recursive = recursive;
  return result;
}

function parsePermissions(value: unknown): DesktopSftpPermissionsInput {
  const source = record(value);
  exact(source, ["path", "permissionsOctal"]);
  if (typeof source.permissionsOctal !== "string" || !/^[0-7]{3,4}$/.test(source.permissionsOctal))
    throw invalid();
  return { path: absolutePath(source.path), permissionsOctal: source.permissionsOctal };
}

function parseWriteText(value: unknown): DesktopSftpWriteTextInput {
  const source = record(value);
  exact(source, ["path", "content", "expectedEtag"]);
  if (typeof source.content !== "string" || source.content.length > MAX_TEXT_CHARS) throw invalid();
  const result: DesktopSftpWriteTextInput = {
    path: absolutePath(source.path),
    content: source.content,
  };
  if (source.expectedEtag !== undefined) {
    if (source.expectedEtag === null || source.expectedEtag === "") result.expectedEtag = null;
    else if (
      typeof source.expectedEtag === "string" &&
      source.expectedEtag.length <= 256 &&
      !/[\0\r\n\s]/.test(source.expectedEtag)
    )
      result.expectedEtag = source.expectedEtag;
    else throw invalid();
  }
  return result;
}

function parseStartTransfer(value: unknown): DesktopSftpStartTransferInput {
  const source = record(value);
  exact(source, ["hostId", "direction", "localPath", "remotePath", "overwrite", "resume"]);
  if (source.direction !== "upload" && source.direction !== "download") throw invalid();
  const result: DesktopSftpStartTransferInput = {
    hostId: hostId(source.hostId),
    direction: source.direction,
    localPath: absolutePath(source.localPath),
    remotePath: absolutePath(source.remotePath),
  };
  const overwrite = optionalBoolean(source.overwrite);
  if (overwrite !== undefined) result.overwrite = overwrite;
  const resume = optionalBoolean(source.resume);
  if (resume !== undefined) result.resume = resume;
  return result;
}

export function createHostSftpClient(
  call: <T>(method: DesktopHostSftpMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopHostSftp {
  return {
    hosts: () => call("hostSftp.hosts", {}, 30_000),
    listEntries: (hostId, path) => call("hostSftp.listEntries", defined({ hostId, path }), 60_000),
    createDirectory: (hostId, path) => call("hostSftp.createDirectory", { hostId, path }, 60_000),
    rename: (hostId, input) =>
      call("hostSftp.rename", { hostId, input: defined({ ...input }) }, 60_000),
    remove: (hostId, input) =>
      call("hostSftp.remove", { hostId, input: defined({ ...input }) }, 5 * 60_000),
    setPermissions: (hostId, input) =>
      call("hostSftp.setPermissions", { hostId, input: defined({ ...input }) }, 60_000),
    readText: (hostId, path) => call("hostSftp.readText", { hostId, path }, 60_000),
    writeText: (hostId, input) =>
      call("hostSftp.writeText", { hostId, input: defined({ ...input }) }, 60_000),
    createDownloadTicket: (hostId, remotePath) =>
      call("hostSftp.createDownloadTicket", { hostId, remotePath }, 60_000),
    listTransfers: () => call("hostSftp.listTransfers", {}),
    startTransfer: (input) =>
      call("hostSftp.startTransfer", { input: defined({ ...input }) }, 60_000),
    cancelTransfer: (jobId) => call("hostSftp.cancelTransfer", { jobId }),
  };
}

export async function dispatchHostSftp(
  method: DesktopHostSftpMethod,
  raw: unknown,
  capability?: DesktopHostSftp,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("模块未声明远程文件能力"), {
      code: "FORBIDDEN",
      status: 403,
    });
  const params = record(raw);
  switch (method) {
    case "hostSftp.hosts":
      exact(params, []);
      return capability.hosts();
    case "hostSftp.listEntries":
      exact(params, ["hostId", "path"]);
      return params.path === undefined
        ? capability.listEntries(hostId(params.hostId))
        : capability.listEntries(hostId(params.hostId), absolutePath(params.path));
    case "hostSftp.createDirectory":
      exact(params, ["hostId", "path"]);
      return capability.createDirectory(hostId(params.hostId), absolutePath(params.path));
    case "hostSftp.rename":
      exact(params, ["hostId", "input"]);
      return capability.rename(hostId(params.hostId), parseRename(params.input));
    case "hostSftp.remove":
      exact(params, ["hostId", "input"]);
      return capability.remove(hostId(params.hostId), parseDelete(params.input));
    case "hostSftp.setPermissions":
      exact(params, ["hostId", "input"]);
      return capability.setPermissions(hostId(params.hostId), parsePermissions(params.input));
    case "hostSftp.readText":
      exact(params, ["hostId", "path"]);
      return capability.readText(hostId(params.hostId), absolutePath(params.path));
    case "hostSftp.writeText":
      exact(params, ["hostId", "input"]);
      return capability.writeText(hostId(params.hostId), parseWriteText(params.input));
    case "hostSftp.createDownloadTicket":
      exact(params, ["hostId", "remotePath"]);
      return capability.createDownloadTicket(
        hostId(params.hostId),
        absolutePath(params.remotePath),
      );
    case "hostSftp.listTransfers":
      exact(params, []);
      return capability.listTransfers();
    case "hostSftp.startTransfer":
      exact(params, ["input"]);
      return capability.startTransfer(parseStartTransfer(params.input));
    case "hostSftp.cancelTransfer":
      exact(params, ["jobId"]);
      return capability.cancelTransfer(jobId(params.jobId));
    default:
      throw invalid();
  }
}
