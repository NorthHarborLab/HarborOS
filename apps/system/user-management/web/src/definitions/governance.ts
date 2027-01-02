import type {
  DesktopModulePermissionSnapshot,
  DesktopUserGovernanceRecord,
} from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import { t } from "../i18n";
import { loginTime } from "./format";

export const governance = {
  sessions: {
    resource: "identity.session",
    get title() {
      return t("govSessionsTitle");
    },
    get noun() {
      return t("govSessionNoun");
    },
    revoke: "revokeSession",
  },
  devices: {
    resource: "identity.device",
    get title() {
      return t("govDevicesTitle");
    },
    get noun() {
      return t("govDeviceNoun");
    },
    revoke: "revokeDevice",
  },
} as const;

export type GovernanceKind = keyof typeof governance;
export type GovernanceRecord = DesktopUserGovernanceRecord;
export interface GovernanceAccess {
  read: boolean;
  revoke: boolean;
  fields: readonly string[];
}

const fieldKeys = [
  "id",
  "accountId",
  "username",
  "name",
  "sourceIp",
  "step",
  "userAgent",
  "createdAt",
  "expiresAt",
  "revokedAt",
] as const satisfies ReadonlyArray<Exclude<keyof GovernanceRecord, "editableFields">>;

type Field = (typeof fieldKeys)[number];

function fieldLabel(key: Field): string {
  switch (key) {
    case "id":
      return t("govFieldId");
    case "accountId":
      return t("govFieldAccountId");
    case "username":
      return t("fieldUsername");
    case "name":
      return t("govFieldDeviceName");
    case "sourceIp":
      return t("govFieldSourceIp");
    case "step":
      return t("govFieldStep");
    case "userAgent":
      return t("govFieldUserAgent");
    case "createdAt":
      return t("govFieldCreatedAt");
    case "expiresAt":
      return t("govFieldExpiresAt");
    case "revokedAt":
      return t("govFieldRevokedAt");
  }
}

export function accessFor(
  snapshot: DesktopModulePermissionSnapshot | undefined,
  kind: GovernanceKind,
): GovernanceAccess {
  if (snapshot === undefined) {
    return {
      read: true,
      revoke: true,
      fields: [...fieldKeys],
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

const listFields: Record<GovernanceKind, Field[]> = {
  sessions: ["sourceIp", "step", "createdAt", "expiresAt", "revokedAt"],
  devices: ["name", "createdAt", "expiresAt", "revokedAt"],
};

export function projectRecord(row: GovernanceRecord, fields: readonly string[]): GovernanceRecord {
  const result: GovernanceRecord = { id: row.id, editableFields: [] };
  for (const key of fieldKeys) {
    if (fields.includes(key) && row[key] !== undefined) {
      Object.assign(result, { [key]: row[key] });
    }
  }
  return result;
}

export function detailFields(row: GovernanceRecord, fields: readonly string[]) {
  return fieldKeys
    .filter((key) => fields.includes(key) && row[key] !== undefined)
    .map((key) => ({
      key,
      label: fieldLabel(key),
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
      title: fieldLabel(field),
      minWidth: field.endsWith("At") ? 166 : field === "step" ? 108 : 142,
      slots: { default: field },
    }));
  return [
    ...columns,
    {
      field: "actions",
      title: t("govColActions"),
      width: 126,
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}
