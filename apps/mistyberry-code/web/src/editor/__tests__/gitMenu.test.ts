import { expect, it } from "vitest";
import type { DesktopDevGitStatus } from "@mistyberry/desktop-sdk";
import { syncPlan, confirmGitAction } from "../helpers/gitMenu";
const repo: DesktopDevGitStatus = {
  isGitRepository: true,
  branchName: "feature/a",
  branch: "feature/a",
  headOid: "a123",
  upstream: "team/develop",
  ahead: 0,
  behind: 0,
  stashCount: 0,
  isClean: true,
  files: [],
};
it("按服务端命令分别展示异名上游与同名推送目标", () => {
  expect(syncPlan({ operation: "pull", branch: "feature/a" }, repo).target).toBe("team/develop");
  expect(syncPlan({ operation: "push", branch: "feature/a" }, repo).target).toBe("team/feature/a");
  expect(syncPlan({ operation: "fetch", branch: "other", remote: "backup" }, repo).target).toBe(
    "backup",
  );
});
it("没有上游时选择首选远程或 origin", () => {
  const state = { ...repo, upstream: null };
  expect(syncPlan({ operation: "push", branch: "feature/a" }, state).target).toBe(
    "origin/feature/a",
  );
  expect(syncPlan({ operation: "pull", branch: "feature/a" }, state, "mirror").target).toBe(
    "mirror/feature/a",
  );
});
it("拒绝在非仓库、游离 HEAD 或已切换的分支发起拉取与推送", () => {
  for (const operation of ["pull", "push"] as const) {
    expect(() => syncPlan({ operation, branch: "main" }, repo)).toThrow();
    expect(() =>
      syncPlan({ operation, branch: "feature/a" }, { ...repo, isGitRepository: false }),
    ).toThrow();
    expect(() =>
      syncPlan({ operation, branch: "detached" }, { ...repo, branchName: "detached" }),
    ).toThrow();
  }
});
it("系统确认框默认聚焦取消，关闭和取消都不提交", async () => {
  for (const buttonId of [null, "cancel", "apply"]) {
    const accepted = await confirmGitAction(
      {
        confirm: async (options) => {
          expect(options.buttons.find((button) => button.autofocus)?.id).toBe("cancel");
          expect(options.buttons.find((button) => button.id === "apply")?.variant).toBe("danger");
          return { buttonId };
        },
      },
      "放弃修改",
      "内容将被删除",
      "放弃",
      true,
    );
    expect(accepted).toBe(buttonId === "apply");
  }
});
