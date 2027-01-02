import type { DesktopHostBackup } from "@desktop/contracts";
import type { DesktopHostBackupItem } from "@desktop/contracts";
import { nativeClient, unavailable } from "../hostServices/native";
import { absolute, blobTicket, downloadBlob, parent, workspace } from "../storageAdmin/workspace";
import { hostAccess, type HostAccess } from "../hostShared/access";
const resource = "host.backup";
export const canUseHostBackup = hostAccess("hostBackup", resource);

interface Backup {
  id: string;
  name: string;
  includeDatabases: boolean;
  includeWorkspace: boolean;
  fileName: string;
  sizeBytes: number;
  sha256Hex: string;
  customPassphrase: boolean;
  createdBy: string;
  createdAtMs: number;
}
const databases = ["os_core.db", "os_secrets.db", "os_ops.db", "os_ai.db"];
export function createHostBackupBridge(options: HostAccess): DesktopHostBackup {
  const api = nativeClient(options, resource);
  const root = "/api/system/backups";
  const target = (id: string) => root + "/" + encodeURIComponent(id);
  const records = new Map<string, DesktopHostBackupItem>();
  const verified = new Map<string, { hash: string; count: number }>();
  function item(r: Backup) {
    const v = verified.get(r.id);
    const result: DesktopHostBackupItem = {
      id: r.id,
      name: r.name,
      fileName: r.fileName,
      sizeBytes: r.sizeBytes,
      sha256: r.sha256Hex,
      includedDatabases: r.includeDatabases ? databases : [],
      includedPaths: r.includeWorkspace ? ["/"] : [],
      entryCount: v?.count ?? 0,
      verified: v?.hash === r.sha256Hex,
      createdAt: new Date(r.createdAtMs).toISOString(),
      createdBy: r.createdBy,
      destinationKind: "local",
      ...(r.customPassphrase ? { encryptionMode: "password" } : {}),
    };
    records.set(r.id, result);
    return result;
  }
  async function queryTpmStatus(): Promise<{
    available: boolean;
    devicePath: string;
    manufacturer?: string | null;
    firmwareVersion?: string | null;
    error?: string | null;
  }> {
    try {
      const status = await api.get<{
        available?: boolean;
        devicePath?: string;
        manufacturer?: string | null;
        firmwareVersion?: string | null;
        error?: string | null;
      } | undefined>("/api/system/tpm/status");
      return {
        available: status?.available === true,
        devicePath: status?.devicePath || "/dev/tpmrm0",
        manufacturer: status?.manufacturer ?? null,
        firmwareVersion: status?.firmwareVersion ?? null,
        error: status?.error ?? null,
      };
    } catch {
      return { available: false, devicePath: "/dev/tpmrm0", error: "TPM status unavailable" };
    }
  }
  return {
    async list() {
      const [data, tpm] = await Promise.all([
        api.get<{ items: Backup[]; backupRootPath: string }>(root),
        queryTpmStatus(),
      ]);
      const items = data.items.map(item);
      return {
        canManage: api.can("manage"),
        backupRootPath: data.backupRootPath,
        detectedSqliteDatabases: databases,
        totalSizeBytes: items.reduce((sum, r) => sum + r.sizeBytes, 0),
        items,
        total: items.length,
        tpmAvailable: tpm.available === true,
      };
    },
    async create(i = {}) {
      api.check("manage");
      if (
        (i.destinationKind && i.destinationKind !== "local") ||
        i.excludePatterns?.length ||
        i.extraPaths?.some((p) => p !== "/")
      )
        return unavailable();
      if (i.encryptionMode === "password" && !i.password) throw new Error("passphrase_required");
      return item(
        await api.write<Backup>(root, {
          name: i.name?.trim() || "MistyBerry " + new Date().toISOString(),
          includeDatabases: i.includeDatabases ?? true,
          includeWorkspace:
            i.extraPaths === undefined || i.extraPaths.length > 0 || i.includeDatabases === false,
          passphrase: i.password || null,
          encryptionMode: i.encryptionMode ?? (i.password ? "password" : "host-key"),
        }),
      );
    },
    async verify(id, input) {
      const v = await api.write<{
        id: string;
        valid: boolean;
        sha256Hex: string;
        entries: string[];
        detail: string;
      }>(target(id) + "/verify", { passphrase: input?.password || null }, "read");
      if (v.valid) verified.set(id, { hash: v.sha256Hex, count: v.entries.length });
      else verified.delete(id);
      return {
        id: v.id,
        valid: v.valid,
        actualSha256: v.sha256Hex,
        expectedSha256: records.get(id)?.sha256 ?? v.sha256Hex,
        entryCount: v.entries.length,
        message: v.detail,
      };
    },
    async createDownloadTicket(id, input) {
      api.check();
      if (input?.decrypt) return unavailable();
      const blob = await downloadBlob(target(id) + "/download", options.signal, () => api.check());
      return {
        ...blobTicket(blob, options.signal),
        fileName: records.get(id)?.fileName ?? "mistyberry-backup-" + id + ".hbk",
        sizeBytes: blob.size,
        decrypted: false,
      };
    },
    async delete(id) {
      await api.write(target(id), undefined, "manage", "DELETE");
      records.delete(id);
      verified.delete(id);
      return { deleted: true, id };
    },
    async browseFs(path) {
      const result = await workspace(options.signal, () => api.check("manage")).list(path ?? "");
      return {
        currentPath: absolute(result.currentPath),
        parentPath: result.currentPath ? absolute(parent(result.currentPath)) : null,
        entries: result.items.map((e) => ({
          name: e.name,
          fullPath: absolute(e.relativePath),
          isDirectory: e.isDirectory,
          isSymlink: false,
          sizeBytes: e.sizeBytes,
          lastModifiedAt: new Date(e.modifiedAtMs).toISOString(),
        })),
      };
    },
    async listTargets() {
      api.check();
      const tpm = await queryTpmStatus();
      const details = tpm.available
        ? [tpm.devicePath, tpm.manufacturer, tpm.firmwareVersion].filter(Boolean).join(" · ")
        : tpm.error || "";
      return {
        blockDevices: [],
        ossBuckets: [],
        sftpHosts: [],
        secretOptions: [],
        tpmAvailable: tpm.available === true,
        tpmDetails: details,
      };
    },
    async listPlans() {
      api.check();
      return [];
    },
    createPlan: unavailable,
    updatePlan: unavailable,
    deletePlan: unavailable,
    runPlan: unavailable,
  };
}
