import type {
  DesktopModulePermissionSnapshot,
  DesktopUserGovernanceRecord,
} from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import { loginTime } from "./format";

export const governance = {
  sessions: {
    resource: "identity.session",
    title: "用户会话",
    noun: "会话",
    revoke: "revokeSession",
  },
  devices: { resource: "identity.device", title: "信任设备", noun: "设备", revoke: "revokeDevice" },
} as const;
export type GovernanceKind = keyof typeof governance;
export type GovernanceRecord = DesktopUserGovernanceRecord;
export interface GovernanceAccess {
  read: boolean;
  revoke: boolean;
  fields: readonly string[];
}
export function accessFor(
  snapshot: DesktopModulePermissionSnapshot | undefined,
  kind: GovernanceKind,
): GovernanceAccess {
  if (snapshot === undefined) {
    return {
      read: true,
      revoke: true,
      fields: Object.keys(labels),
    };
  }
  const entries = snapshot.entries.filter((entry) => entry.resource === governance[kind].resource);
  const read = entries.find((entry) => entry.action === "read");
  return {
    read: !!read,
    revoke: !!read && !!entries.some((entry) => entry.action === "revoke"),
    fields: read?.visibleFields ?? [],
  };
}

const labels = {
  id: "记录 ID",
  accountId: "用户 ID",
  username: "用户名",
  name: "设备名称",
  sourceIp: "来源 IP",
  step: "认证阶段",
  userAgent: "客户端",
  createdAt: "建立时间",
  expiresAt: "到期时间",
  revokedAt: "撤销时间",
} satisfies Record<Exclude<keyof GovernanceRecord, "editableFields">, string>;
type Field = keyof typeof labels;
const listFields: Record<GovernanceKind, Field[]> = {
  sessions: ["sourceIp", "step", "createdAt", "expiresAt", "revokedAt"],
  devices: ["name", "createdAt", "expiresAt", "revokedAt"],
};

export function projectRecord(row: GovernanceRecord, fields: readonly string[]): GovernanceRecord {
  const result: GovernanceRecord = { id: row.id, editableFields: [] };
  for (const key of Object.keys(labels) as Field[]) {
    if (fields.includes(key) && row[key] !== undefined) Object.assign(result, { [key]: row[key] });
  }
  return result;
}

export function detailFields(row: GovernanceRecord, fields: readonly string[]) {
  return (Object.keys(labels) as Field[])
    .filter((key) => fields.includes(key) && row[key] !== undefined)
    .map((key) => ({
      key,
      label: labels[key],
      value: key.endsWith("At") ? recordTime(row[key]) : row[key] || "—",
    }));
}

export function recordTime(value: string | null | undefined) {
  return value ? loginTime(value) : "—";
}

export function governanceColumns(
  kind: GovernanceKind,
  fields: readonly string[],
  rows: GovernanceRecord[] = [],
): NonNullable<VxeTableGridOptions<GovernanceRecord>["columns"]> {
  const columns = listFields[kind]
    .filter(
      (field) =>
        fields.includes(field) && (!rows.length || rows.some((row) => row[field] !== undefined)),
    )
    .map((field) => ({
      field,
      title: labels[field],
      minWidth: field.endsWith("At") ? 166 : field === "step" ? 108 : 142,
      slots: { default: field },
    }));
  return [
    ...columns,
    { field: "actions", title: "操作", width: 126, fixed: "right", slots: { default: "actions" } },
  ];
}
