import { describe, it, expect } from "vitest";
import { forgeIntent, emptyForgeDraft, confirmForge } from "./helpers/forge";
const repo = {
  id: "github:https://github.com/team/app",
  provider: "github",
  repository: "https://github.com/team/app",
  writable: true,
} as const;
const fields = {
  ...emptyForgeDraft("feature"),
  destination: "main",
  title: "说明",
  body: "  保留缩进",
};
describe("代码托管确认", () => {
  it("草稿约定和同仓库分支", () => {
    expect(forgeIntent(repo, "pull", fields)).toMatchObject({
      source: "feature",
      destination: "main",
      title: "说明",
    });
    expect(forgeIntent({ ...repo, provider: "gitlab" }, "pull", fields)).toMatchObject({
      title: "Draft: 说明",
    });
    expect(forgeIntent({ ...repo, provider: "gitea" }, "pull", fields)).toMatchObject({
      title: "WIP: 说明",
    });
    expect(() => forgeIntent(repo, "pull", { ...fields, source: "main" })).toThrow();
  });
  it.each(["source", "destination"] as const)("保留完整的 %s 分支名，拒绝超长前缀匹配", (field) => {
    const branch = "feature/" + "a".repeat(172);
    const draft = { ...fields, [field]: branch };
    expect(forgeIntent(repo, "pull", draft)).toMatchObject({ [field]: branch });
    expect(() => forgeIntent(repo, "pull", { ...draft, [field]: branch + "b" })).toThrow(
      field === "source" ? "源分支名不能超过 180 个字符" : "目标分支名不能超过 180 个字符",
    );
  });
  it("按发布后的长度校验标题和正文，保留正文缩进", () => {
    const draft = { ...fields, title: "题".repeat(180), body: "  " + "文".repeat(7998) };
    expect(forgeIntent(repo, "issue", draft)).toMatchObject({
      title: draft.title,
      body: draft.body,
    });
    expect(() => forgeIntent(repo, "issue", { ...draft, title: draft.title + "目" })).toThrow(
      /180/u,
    );
    expect(() => forgeIntent(repo, "issue", { ...draft, body: draft.body + "字" })).toThrow(
      /8000/u,
    );
    expect(() => forgeIntent({ ...repo, provider: "gitlab" }, "pull", draft)).toThrow(/180/u);
    expect(() => forgeIntent({ ...repo, provider: "gitea" }, "pull", draft)).toThrow(/180/u);
  });
  it("重跑使用平台返回的运行编号，不携带正文", () => {
    expect(forgeIntent(repo, "run", fields, "17")).toEqual({
      target: repo.id,
      kind: "run",
      runId: "17",
    });
    expect(() => forgeIntent(repo, "run", fields, "17/retry")).toThrow();
    expect(() => forgeIntent({ ...repo, writable: false }, "issue", fields)).toThrow();
  });
  it("核对过期或目标变化拒绝确认，草稿后续编辑不影响已绑定内容", () => {
    const draft = { ...fields };
    const intent = forgeIntent(repo, "issue", draft);
    draft.title = "别的";
    const review = {
      target: repo.id,
      number: null,
      ticket: "a".repeat(32),
      expiresAt: new Date(1200).toISOString(),
    };
    expect(confirmForge(intent, review, 1199)).toEqual({
      action: "confirm",
      kind: "issue",
      target: repo.id,
      title: "说明",
      body: fields.body,
      ticket: review.ticket,
    });
    expect(() => confirmForge(intent, review, 1200)).toThrow();
    expect(() => confirmForge(intent, { ...review, target: "other" }, 100)).toThrow();
  });
});
