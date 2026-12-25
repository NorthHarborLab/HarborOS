import type { GovernanceAccess, GovernanceKind } from "./governance";
import type { PersonRow, SensitivePersonAction } from "./types";
import type { PersonAction } from "./permissions";

export type MoreAction = GovernanceKind | SensitivePersonAction;
const items = [
  { key: "sessions", label: "用户会话" },
  { key: "devices", label: "信任设备" },
  { key: "unlock", label: "解锁" },
  { key: "reset-password", label: "重置密码" },
  { key: "reset-mfa", label: "重置 MFA" },
  { key: "archive", label: "归档" },
] as const;

export function rowActions(
  row: PersonRow,
  actions: Record<PersonAction, boolean>,
  access: Record<GovernanceKind, GovernanceAccess>,
) {
  return {
    edit: actions.edit && !row.isArchived && row.editableFields.length > 0,
    toggle: actions.edit && row.editableFields.includes("isActive") && !row.isArchived,
    more: items.filter(({ key }) =>
      key === "sessions" || key === "devices" ? access[key].read : actions[key] && !row.isArchived,
    ),
  };
}
