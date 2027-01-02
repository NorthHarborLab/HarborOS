import type {
  DesktopNotificationLevelPolicy as Policy,
  DesktopNotificationTargetAccountOption as Account,
} from "@mistyberry/desktop-sdk";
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
  if (!ids.length) return "未分配";
  return ids.length + " 人 · " + ids.map((id) => names.get(id) ?? id).join("、");
}
