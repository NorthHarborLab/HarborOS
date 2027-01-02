import type { DesktopHostSftp } from "@desktop/contracts";
import type { DesktopSftpTransferJob } from "@desktop/contracts";
import { nativeClient, unavailable } from "../hostServices/native";
import { localAccount } from "../hostShared/metadata";
import { profiles, type Profile } from "../hostTerminal/profiles";
import { workspace, baseName, absolute, parent, blobTicket } from "../storageAdmin/workspace";
import { canOpenApp, type AppManifest } from "@desktop/core";
import { canUseModulePermission } from "../desktop/moduleAccess";
export function canUseHostSftp(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  permission: string,
): boolean {
  return Boolean(
    installed &&
    running.hostSftp === true &&
    installed.hostSftp === true &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    canUseModulePermission(running, installed, permissions, "host.sftp/read") &&
    canUseModulePermission(running, installed, permissions, permission),
  );
}

export function createHostSftpBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
  origin?: () => string;
}): DesktopHostSftp {
  // The desktop SDK validates host IDs as decimal strings. Reserve one outside Int64 for the workspace.
  const localId = "18446744073709551615";
  const api = nativeClient(options, "host.sftp");
  const jobs = new Map<string, DesktopSftpTransferJob>();
  function local(hostId: string, action = "read") {
    const check = () => api.check(action);
    check();
    // Profiles identify SSH sessions. The files API only operates in the local workspace.
    if (hostId !== localId && hostId !== "local")
      throw Object.assign(new Error("remote_sftp_unavailable"), {
        code: "UNSUPPORTED",
        status: 501,
      });
    return workspace(options.signal, check);
  }
  return {
    async hosts() {
      const [{ items }, me] = await Promise.all([
        api.get<{ items: Profile[] }>(profiles),
        localAccount(api),
      ]);
      const hosts = items.map((p) => ({
        id: p.id,
        name: p.name,
        host: p.host,
        port: p.port,
        username: p.username,
        authType: p.authKind === "key" ? "private-key" : "password",
        defaultCwd: p.defaultDirectory,
        pinnedFingerprint: null,
        hasPinnedFingerprint: false,
      }));
      hosts.unshift({
        id: localId,
        name: "MistyBerry",
        host: "local",
        port: 0,
        username: me.username,
        authType: "local",
        defaultCwd: me.homeDirectory,
        pinnedFingerprint: null,
        hasPinnedFingerprint: false,
      });
      return {
        items: hosts,
        localHomePath: me.homeDirectory,
        canWrite: api.can("write"),
        canTransfer: api.can("transfer"),
      };
    },
    async listEntries(hostId, path) {
      const d = await local(hostId).list(path);
      return {
        hostId,
        currentPath: absolute(d.currentPath),
        parentPath: d.currentPath ? absolute(parent(d.currentPath)) : null,
        items: d.items.map((e) => ({
          name: e.name,
          fullPath: absolute(e.relativePath),
          kind: e.isDirectory ? ("directory" as const) : ("file" as const),
          sizeBytes: e.sizeBytes,
          permissionsOctal: "",
          permissionsSymbolic: "",
          ownerUid: null,
          groupGid: null,
          updatedAt: new Date(e.modifiedAtMs).toISOString(),
          isSymlink: false,
        })),
      };
    },
    async createDirectory(id, path) {
      return { path: absolute((await local(id, "write").mkdir(path)).relativePath) };
    },
    async rename(id, { fromPath, toPath }) {
      if (parent(fromPath) !== parent(toPath)) return unavailable();
      return {
        path: absolute((await local(id, "write").rename(fromPath, baseName(toPath))).relativePath),
      };
    },
    async remove(id, { path, recursive }) {
      const fs = local(id, "write");
      if (
        !recursive &&
        (await fs.list(parent(path))).items.some((e) => e.name === baseName(path) && e.isDirectory)
      )
        return unavailable();
      await fs.remove(path);
      return { path, deleted: true };
    },
    setPermissions: unavailable,
    async readText(id, path) {
      const t = await local(id).read(path);
      return {
        path: absolute(t.relativePath),
        content: t.content,
        etag: String(t.modifiedAtMs),
        sizeBytes: t.sizeBytes,
        isBinary: false,
        isTooLarge: false,
      };
    },
    async writeText(id, { path, content, expectedEtag }) {
      const fs = local(id, "write");
      if (expectedEtag && String((await fs.read(path)).modifiedAtMs) !== expectedEtag)
        throw new Error("conflict");
      const e = await fs.write(path, content);
      return {
        path: absolute(e.relativePath),
        etag: String(e.modifiedAtMs),
        sizeBytes: e.sizeBytes,
      };
    },
    async createDownloadTicket(id, path) {
      const blob = await local(id).download(path);
      return {
        ...blobTicket(blob, options.signal),
        fileName: baseName(path),
        sizeBytes: blob.size,
      };
    },
    async listTransfers() {
      api.check();
      return { items: [...jobs.values()] };
    },
    async startTransfer({ hostId, direction, localPath, remotePath, overwrite }) {
      const fs = local(hostId, "transfer");
      const createdAt = new Date().toISOString();
      const result =
        direction === "upload"
          ? await fs.copy(localPath, remotePath, overwrite)
          : await fs.copy(remotePath, localPath, overwrite);
      const job: DesktopSftpTransferJob = {
        id: "local-" + Date.now() + "-" + jobs.size,
        hostId,
        hostName: "MistyBerry",
        direction,
        localPath,
        remotePath,
        status: "completed",
        totalBytes: result.sizeBytes,
        transferredBytes: result.sizeBytes,
        filesTotal: 1,
        filesCompleted: 1,
        speedBytesPerSec: 0,
        resumedFromBytes: 0,
        error: null,
        createdAt,
        updatedAt: new Date().toISOString(),
      };
      jobs.set(job.id, job);
      return job;
    },
    cancelTransfer: unavailable,
  };
}
