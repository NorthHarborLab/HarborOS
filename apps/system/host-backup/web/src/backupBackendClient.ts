import { backupLocale } from "./backupMessages";
import {
  createDesktopClient,
  type DesktopHostBackup,
  type DesktopHostBackupItem,
  type DesktopHostBackupList,
  type DesktopHostBackupPlan,
} from "@mistyberry/desktop-sdk";

type Client = ReturnType<typeof createDesktopClient>;
type Request = Parameters<Client["appBackend"]["request"]>[0];

// SDK 1.0.221 uses "none" for the default option. All HBK1 archives are encrypted.
function toServer(input: { encryptionMode?: string; password?: string | null }) {
  const mode = input.encryptionMode ?? (input.password ? "password" : "host-key");
  return { ...input, encryptionMode: mode === "none" ? "host-key" : mode };
}

type Backend<T> = Omit<T, "encryptionMode"> & { encryptionMode: "host-key" | "password" };

function fromServer<T extends DesktopHostBackupItem | DesktopHostBackupPlan>(value: Backend<T>): T {
  return {
    ...value,
    encryptionMode: value.encryptionMode === "host-key" ? "none" : "password",
  } as T;
}

export function createBackupClient(): Client {
  const base = createDesktopClient();
  const records = new Map<string, DesktopHostBackupItem>();
  const backup = (id: string) => "/backups/" + encodeURIComponent(id);
  const plan = (id: string) => "/plans/" + encodeURIComponent(id);

  async function request<T>(input: Request): Promise<T> {
    const { status, bodyText } = await base.appBackend.request({
      ...input,
      headers: { "Accept-Language": backupLocale.value },
    });
    const text = bodyText.trim();
    if (status < 200 || status >= 300) {
      const error = text.startsWith("{") ? JSON.parse(text) : undefined;
      throw Object.assign(new Error(error?.message || `HTTP ${status} on ${input.path}`), {
        code: error?.code || `http_${status}`,
        status,
      });
    }
    return JSON.parse(text) as T;
  }

  function remember(value: Backend<DesktopHostBackupItem>) {
    const item = fromServer<DesktopHostBackupItem>(value);
    records.set(item.id, item);
    return item;
  }

  const hostBackup: DesktopHostBackup = {
    async list() {
      const result = await request<
        Omit<DesktopHostBackupList, "items"> & {
          items: Backend<DesktopHostBackupItem>[];
        }
      >({ method: "GET", path: "/backups" });
      records.clear();
      return { ...result, items: result.items.map(remember) };
    },
    listTargets: () => request({ method: "GET", path: "/targets" }),
    browseFs: (path) => request({ method: "GET", path: "/browse", query: { path: path || "/" } }),
    create: async (input = {}) =>
      remember(await request({ method: "POST", path: "/backups", body: toServer(input) })),
    verify: (id, input) =>
      request({ method: "POST", path: backup(id) + "/verify", body: input ?? {} }),
    async createDownloadTicket(id) {
      if (!records.has(id)) await hostBackup.list();
      const item = records.get(id);
      const ticket = await base.appBackend.createStreamTicket({ path: backup(id) + "/download" });
      return {
        ticket: ticket.ticket,
        downloadUrl: ticket.directUrl,
        fileName: item?.fileName ?? `mistyberry-backup-${id}.hbk`,
        sizeBytes: item?.sizeBytes ?? 0,
        decrypted: false,
        expiresAt: new Date(ticket.expiresAtMs).toISOString(),
      };
    },
    async delete(id) {
      const result = await request<{ id: string; deleted: true }>({
        method: "DELETE",
        path: backup(id),
      });
      records.delete(id);
      return result;
    },
    async listPlans() {
      const plans = await request<Backend<DesktopHostBackupPlan>[]>({
        method: "GET",
        path: "/plans",
      });
      return plans.map(fromServer<DesktopHostBackupPlan>);
    },
    createPlan: async (input) =>
      fromServer<DesktopHostBackupPlan>(
        await request({ method: "POST", path: "/plans", body: toServer(input) }),
      ),
    updatePlan: async (id, input) =>
      fromServer<DesktopHostBackupPlan>(
        await request({ method: "PUT", path: plan(id), body: toServer(input) }),
      ),
    deletePlan: (id) => request({ method: "DELETE", path: plan(id) }),
    runPlan: async (id) => remember(await request({ method: "POST", path: plan(id) + "/run" })),
  };
  return {
    ...base,
    hostBackup,
    permissions: { ...base.permissions, can: () => Promise.resolve(true) },
  };
}
