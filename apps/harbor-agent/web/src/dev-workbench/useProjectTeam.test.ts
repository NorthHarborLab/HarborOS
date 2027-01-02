import type { DesktopDevTeam } from "@mistyberry/desktop-sdk";
import { effectScope } from "vue";
import { it, expect, vi } from "vitest";
import { useProjectTeam } from "./useProjectTeam";

const slot = { workspaceId: "12", sessionId: "13", engine: "agy" as const };
const original: DesktopDevTeam = {
  projectId: "11",
  revision: 1,
  members: [slot],
  usedTurns: 1,
  maxTurns: 3,
  paused: false,
  unavailable: false,
};
function fixture() {
  const scope = effectScope();
  const projectTeam = vi.fn(async () => original);
  const book = scope.run(() => useProjectTeam({ projectTeam }, () => true))!;
  return { scope, book, projectTeam };
}
it("只保存成员引用与依赖，刷新后重建并恢复共享预算", async () => {
  const { scope, book, projectTeam } = fixture();
  await book.invite({
    projectId: "11",
    sessionId: "23",
    workspaceId: "22",
    engine: "codex",
    after: "13",
  });
  expect(book.dirty.value).toBe(true);
  const next = { workspaceId: "22", sessionId: "23", engine: "codex" as const, after: "13" };
  const stored = { ...original, members: [slot, next], revision: 2 };
  projectTeam.mockResolvedValue(stored);
  await book.change("save");
  expect(projectTeam).toHaveBeenLastCalledWith("11", {
    action: "save",
    revision: 1,
    members: [slot, next],
    maxTurns: 3,
    custom: true,
  });
  book.reset();
  await book.load("11");
  expect(book.slots.value[1]?.after).toBe("13");
  expect(book.dirty.value).toBe(false);
  expect(book.stop.value).toBe("");
  scope.stop();
});
it("另一个窗口写入后保留未保存的修改，明确放弃才恢复", async () => {
  const { scope, book, projectTeam } = fixture();
  await book.load("11");
  book.limit.value = 7;
  projectTeam.mockResolvedValue({ ...original, revision: 3, paused: true });
  await expect(book.load("11")).rejects.toThrow("已变化");
  expect(book.limit.value).toBe(7);
  await expect(book.load("12")).rejects.toThrow("未保存");
  await book.load("11", false);
  expect(book.limit.value).toBe(3);
  expect(book.stop.value).toContain("暂停");
  scope.stop();
});
it("预算耗尽或成员失效时禁止推进", async () => {
  const { scope, book, projectTeam } = fixture();
  projectTeam.mockResolvedValueOnce({ ...original, usedTurns: 3 });
  await book.load("11");
  expect(book.stop.value).toContain("用完");
  book.limit.value = 2;
  await expect(book.change("save")).rejects.toThrow("不能低于");
  projectTeam.mockResolvedValueOnce({ ...original, members: [], unavailable: true });
  await book.load("11", false);
  expect(book.stop.value).toContain("不可用");
  expect(book.slots.value).toHaveLength(0);
  scope.stop();
});
it("撤权或退出后丢弃迟到的读取", async () => {
  const { scope, book } = fixture();
  const pending = book.load("11");
  scope.stop();
  await expect(pending).rejects.toThrow("权限");
  expect(book.saved.value).toBeUndefined();
  expect(book.slots.value).toHaveLength(0);
});
