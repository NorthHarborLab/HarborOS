import { it, expect } from "vitest";
import { matchesAccount, policyDraft, targetSummary } from "./targets";
it("searches active users by name and exact string ID and preserves reset snapshots", () => {
  const id = "257324193587204101";
  const account = {
    accountId: id,
    username: "Admin",
    displayName: "管理员",
    hasEmail: false,
    hasTelegram: true,
    hasPhoneNumber: false,
  };
  for (const key of ["adm", "管理", id]) expect(matchesAccount(account, key)).toBe(true);
  expect(matchesAccount(account, "other")).toBe(false);
  const policy = {
    level: "critical",
    name: "紧急告警",
    targetAccountIds: [id],
    isEnabled: true,
    updatedAt: "",
    version: "1",
  } as const;
  const source = { ...policy, targetAccountIds: [id] };
  const draft = policyDraft(source);
  draft.targetAccountIds.pop();
  expect(targetSummary(source.targetAccountIds, new Map([[id, account.displayName]]))).toBe(
    "1 人 · 管理员",
  );
  expect(policyDraft(source)).toEqual({ isEnabled: true, targetAccountIds: [id], version: "1" });
});
