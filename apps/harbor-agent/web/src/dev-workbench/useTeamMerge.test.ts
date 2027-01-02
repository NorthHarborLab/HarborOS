import { effectScope } from "vue";
import { it, expect, vi, afterEach } from "vitest";
import type {
  DesktopDevWorkspace,
  DesktopDevMerge,
  DesktopDevTeam,
  DesktopDevWorkbench,
} from "@mistyberry/desktop-sdk";
import { useTeamMerge } from "./useTeamMerge";
const workspace = (id: string, projectId = "1"): DesktopDevWorkspace => ({
  projectId,
  id,
  name: id,
  branchName: id,
  worktreePath: "/test/" + id,
  isPrimary: id === "2",
  existsOnDisk: true,
  createdAt: "",
});
const team: DesktopDevTeam = {
  projectId: "1",
  revision: 4,
  paused: false,
  unavailable: false,
  maxTurns: 4,
  usedTurns: 0,
  members: [
    { workspaceId: "3", sessionId: "8", engine: "agy" },
    { workspaceId: "4", sessionId: "9", engine: "codex" },
  ],
};
const preview: DesktopDevMerge = {
  projectId: "1",
  revision: 4,
  sourceWorkspaceId: "3",
  targetWorkspaceId: "2",
  sourceBranch: "team",
  targetBranch: "main",
  sourceHead: "a".repeat(40),
  targetHead: "b".repeat(40),
  paths: ["hello.ts"],
  outcome: "merge",
  ticket: "55",
  expiresAt: "2030-01-01T00:00:00Z",
};
const scopes: ReturnType<typeof effectScope>[] = [];
afterEach(() => {
  scopes.splice(0).forEach((scope) => scope.stop());
});
async function setup() {
  const scope = effectScope();
  scopes.push(scope);
  const mergeTeam = vi.fn<DesktopDevWorkbench["mergeTeam"]>().mockResolvedValue(preview);
  const merged = vi.fn();
  const state = scope.run(() =>
    useTeamMerge(
      {
        api: {
          mergeTeam,
          workspaces: async () => [
            workspace("4"),
            workspace("5"),
            workspace("3"),
            workspace("2"),
            workspace("2", "7"),
          ],
        },
        team,
        custom: false,
      },
      merged,
    ),
  )!;
  await state.load();
  return { ...state, mergeTeam, merged, scope };
}
it("只允许团队成员合入另一个成员或同项目主工作树", async () => {
  const s = await setup();
  expect(s.sources.value.map((w) => w.id)).toEqual(["4", "3"]);
  expect(s.targets.value.map((w) => w.id)).toEqual(["2", "3"]);
  s.source.value = "3";
  s.target.value = "5";
  await s.submit();
  expect(s.mergeTeam).not.toHaveBeenCalled();
  s.reset();
  expect([s.source.value, s.target.value]).toEqual(["4", "2"]);
});
it("只在手动核对后核销一次预览，刷新目标工作树", async () => {
  const s = await setup();
  s.source.value = "3";
  await s.submit();
  await s.submit();
  expect(s.mergeTeam).toHaveBeenCalledTimes(1);
  s.approved.value = true;
  s.mergeTeam.mockResolvedValue({
    ...preview,
    revision: 5,
    outcome: "merged",
    ticket: undefined,
    commit: "e".repeat(40),
  });
  await Promise.all([s.submit(), s.submit()]);
  await s.submit();
  expect(s.mergeTeam).toHaveBeenCalledTimes(2);
  expect(s.mergeTeam).toHaveBeenLastCalledWith("1", {
    sourceWorkspaceId: "3",
    targetWorkspaceId: "2",
    action: "merge",
    ticket: "55",
    revision: 4,
    custom: false,
  });
  expect(s.finished.value).toBe(true);
  expect(s.merged).toHaveBeenCalledWith("2");
});
it.each(["conflict", "current"] as const)("遇到 %s 不允许确认", async (outcome) => {
  const s = await setup();
  s.source.value = "3";
  s.mergeTeam.mockResolvedValue({ ...preview, outcome, ticket: undefined, expiresAt: undefined });
  await s.submit();
  s.approved.value = true;
  await s.submit();
  expect(s.preview.value?.outcome).toBe(outcome);
  expect(s.mergeTeam).toHaveBeenCalledTimes(1);
});
it("切换目标和重置都清除确认状态", async () => {
  const s = await setup();
  s.source.value = "3";
  await s.submit();
  s.approved.value = true;
  s.target.value = "4";
  expect(s.preview.value).toBeUndefined();
  expect(s.approved.value).toBe(false);
  s.target.value = "2";
  await s.submit();
  s.reset();
  expect(s.preview.value).toBeUndefined();
});
it("预览失效后不重发合并请求", async () => {
  const s = await setup();
  s.source.value = "3";
  await s.submit();
  s.approved.value = true;
  s.mergeTeam.mockRejectedValueOnce(new Error("已过期"));
  await s.submit();
  expect(s.preview.value).toBeUndefined();
  expect(s.error.value).toContain("目标分支历史");
  await s.submit();
  expect(s.mergeTeam.mock.lastCall?.[1].action).toBe("preview");
  expect(s.merged).not.toHaveBeenCalled();
});
it("窗口关闭后忽略迟到的预览", async () => {
  const s = await setup();
  s.source.value = "3";
  const task = s.submit();
  s.scope.stop();
  await task;
  expect(s.preview.value).toBeUndefined();
});

it("重新预览保留选择，取消旧勾选且不提交合并", async () => {
  const s = await setup();
  s.source.value = "3";
  await s.submit();
  s.approved.value = true;
  s.mergeTeam.mockResolvedValueOnce({ ...preview, ticket: "67" });
  await s.refreshPreview();
  expect(s.mergeTeam.mock.lastCall?.[1]).toMatchObject({
    action: "preview",
    sourceWorkspaceId: "3",
    targetWorkspaceId: "2",
  });
  expect(s.preview.value?.ticket).toBe("67");
  expect(s.approved.value).toBe(false);
  expect(s.disabled.value).toBe(true);
});
