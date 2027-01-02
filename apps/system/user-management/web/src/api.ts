import { createDesktopClient, mapGridExportRows, type DesktopUsers } from "@mistyberry/desktop-sdk";
import { PAGE_SIZE } from "./definitions/constants";
import {
  governance,
  projectRecord,
  type GovernanceAccess,
  type GovernanceKind,
  type GovernanceRecord,
} from "./definitions/governance";
import { t } from "./i18n";

export function connectUserManagement() {
  return createDesktopClient();
}

export type UserManagementClient = ReturnType<typeof connectUserManagement>;

export function errorMessage(error: unknown): string {
  if (error instanceof Error) {
    if (Reflect.get(error, "status") === 409) {
      return t("conflictPrefix", { msg: error.message });
    }
    return error.message;
  }
  return t("operationFailedFallback");
}

export function errorStatus(error: unknown): number | undefined {
  const status = error instanceof Error ? Reflect.get(error, "status") : undefined;
  return typeof status === "number" ? status : undefined;
}

export async function queryRecords(
  users: Pick<DesktopUsers, "sessions" | "devices">,
  kind: GovernanceKind,
  accountId: string,
  fields: readonly string[],
  page?: { currentPage?: number; pageSize?: number },
) {
  const { items, total } = await users[kind]({
    accountId,
    page: page?.currentPage ?? 1,
    pageSize: page?.pageSize ?? PAGE_SIZE,
  });
  return {
    page: { total },
    result: mapGridExportRows(items, (row) => {
      if (row.accountId !== undefined && row.accountId !== accountId) {
        throw new Error(t("recordUserMismatch"));
      }
      return projectRecord(row, fields);
    }),
  };
}

export async function revokeRecord(
  users: Pick<DesktopUsers, "revokeSession" | "revokeDevice">,
  kind: GovernanceKind,
  record: GovernanceRecord,
  access: GovernanceAccess,
) {
  if (!access.read || !access.revoke || record.revokedAt) return false;
  const result = await users[governance[kind].revoke](record.id);
  if (result.id !== record.id) throw new Error(t("revokeResultMismatch"));
  return true;
}
