import type {
  DesktopNotificationLevelPolicy as Policy,
  DesktopNotificationTargetAccountOption as Account,
} from "@mistyberry/desktop-sdk";
import { desktopLocale, t } from "../i18n";

export function matchesAccount(account: Account, keyword: string) {
  const query = keyword.trim().toLowerCase();
  return [account.username, account.displayName, account.accountId].some((value) =>
    value.toLowerCase().includes(query),
  );
}

export function policyDraft(policy: Policy) {
  return {
    isEnabled: policy.isEnabled,
    targetAccountIds: [...policy.targetAccountIds],
    version: policy.version,
  };
}

export function targetSummary(ids: string[], names: ReadonlyMap<string, string>) {
  if (!ids.length) return t("unassigned");
  const separator = desktopLocale.value === "en-US" ? ", " : "、";
  const formattedNames = ids.map((id) => names.get(id) ?? id).join(separator);
  return t("assignedSummary", { count: ids.length, names: formattedNames });
}
