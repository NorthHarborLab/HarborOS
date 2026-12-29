import { t } from "../i18n";
import type { GovernanceAccess, GovernanceKind } from "./governance";
import type { PersonAction } from "./permissions";
import type { PersonRow, SensitivePersonAction } from "./types";

export type MoreAction = GovernanceKind | SensitivePersonAction;

function getItems(): ReadonlyArray<{ key: MoreAction; label: string }> {
  return [
    { key: "sessions", label: t("actionSessions") },
    { key: "devices", label: t("actionDevices") },
    { key: "unlock", label: t("actionUnlock") },
    { key: "reset-password", label: t("actionResetPassword") },
    { key: "reset-mfa", label: t("actionResetMfa") },
    { key: "archive", label: t("actionArchive") },
  ];
}

export function rowActions(
  row: PersonRow,
  actions: Record<PersonAction, boolean>,
  access: Record<GovernanceKind, GovernanceAccess>,
) {
  return {
    edit: actions.edit && !row.isArchived && row.editableFields.length > 0,
    toggle: actions.edit && row.editableFields.includes("isActive") && !row.isArchived,
    more: getItems().filter(({ key }) =>
      key === "sessions" || key === "devices" ? access[key].read : actions[key] && !row.isArchived,
    ),
  };
}
