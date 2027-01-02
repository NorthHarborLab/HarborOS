import type {
  createDesktopClient,
  DesktopCreateHostBackupTicketInput,
  DesktopHostBackup,
  DesktopHostBackupItem,
} from "@mistyberry/desktop-sdk";
import type { VxeGridQueryResult } from "@mistyberry/desktop-sdk/ui/grid";
import type { BackupSummary } from "./definitions/types";

export const resource = "host.backup";
type Permissions = Pick<ReturnType<typeof createDesktopClient>["permissions"], "can">;

export async function loadBackups(
  api: DesktopHostBackup,
  permissions: Permissions,
): Promise<{
  summary: BackupSummary;
  page: VxeGridQueryResult<DesktopHostBackupItem>;
}> {
  const [{ items, ...summary }, manage] = await Promise.all([
    api.list(),
    permissions.can(resource, "manage"),
  ]);
  return {
    summary: { ...summary, canManage: manage && summary.canManage },
    page: { result: items, page: { total: summary.total } },
  };
}

export async function downloadBackup(
  api: DesktopHostBackup,
  id: string,
  input?: DesktopCreateHostBackupTicketInput,
): Promise<void> {
  const { downloadUrl, fileName } = await api.createDownloadTicket(id, input);
  const link = document.createElement("a");
  link.href = downloadUrl;
  link.download = fileName;
  link.referrerPolicy = "no-referrer";
  link.click();
}

export function errorMessage(error: unknown, fallback: string): string {
  return error instanceof Error && error.message.trim() ? error.message : fallback;
}
