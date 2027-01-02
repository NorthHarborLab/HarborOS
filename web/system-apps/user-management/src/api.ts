import { createDesktopClient, mapGridExportRows, type DesktopUsers } from "@mistyberry/desktop-sdk";
import {
  governance,
  projectRecord,
  type GovernanceAccess,
  type GovernanceKind,
  type GovernanceRecord,
} from "./definitions/governance";
import { PAGE_SIZE } from "./definitions/constants";

export function connectUserManagement() {
  return createDesktopClient();
}

export type UserManagementClient = ReturnType<typeof connectUserManagement>;

export function errorMessage(error: unknown): string {
  if (error instanceof Error) {
    if (Reflect.get(error, "status") === 409) return `数据已发生变化：${error.message}`;
    return error.message;
  }
  return "操作未完成，请稍后重试";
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
      if (row.accountId !== undefined && row.accountId !== accountId)
        throw new Error("记录与所选用户不匹配");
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
  if (result.id !== record.id) throw new Error("撤销结果与所选记录不一致");
  return true;
}
