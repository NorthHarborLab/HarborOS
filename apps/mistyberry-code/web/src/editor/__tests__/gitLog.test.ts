import { it, expect } from "vitest";
import { commitWorkspacePaths, ancestors, filePatch, outgoingCommits } from "../helpers/gitLog";
const make = (hash: string, ...parents: string[]) => ({
  hash,
  shortHash: hash,
  parents,
  authorName: "",
  authorEmail: "",
  committedAt: "",
  subject: "",
  refs: [],
});
it("仅显示所选分支可达的提交，保留合并的两个父分支", () => {
  const history = [make("merge", "a1", "b1"), make("a1", "c"), make("b1", "c"), make("c")];
  expect(ancestors(history, "merge")).toEqual(history);
  expect(ancestors(history, "b")).toEqual(history.slice(2));
  expect(ancestors(history, "d")).toEqual([]);
  const mixed = [make("feature", "a1"), ...history];
  expect(ancestors(mixed, "merge")).toEqual(history);
  expect(ancestors(mixed, "")).toEqual([]);
});
it("双击只显示所选文件的补丁，支持空格、重命名和删除", () => {
  const first = "diff --git a/src/a b/file b/src/a b/file\n+++ b/src/a b/file\t\n+text\n";
  const second = "diff --git a/old b/file\n+++ b/file\n+new\n";
  const last = "diff --git a/src/file b/src/file\n+++ /dev/null\n-old\n";
  const diff = first + second + last;
  expect(filePatch(diff, "file")).toBe(second);
  expect(filePatch(diff, "src/a b/file")).toBe(first);
  expect(filePatch(diff, "src/file")).toBe(last);
  expect(filePatch(diff, "missing")).toBe("");
});

const tracking = { upstream: "origin/main", ahead: 1, behind: 0 };
const history = [make("head", "base"), make("base", "root"), make("root")];
it("根据跟踪分支标记未推送的提交，推送后消除标记", () => {
  expect([...outgoingCommits(history, tracking, "bas")]).toEqual(["head"]);
  expect(outgoingCommits(history, { ...tracking, ahead: 0 }, "head").size).toBe(0);
  expect(outgoingCommits(history, { ...tracking, upstream: null }).size).toBe(0);
});
it("上游在合并侧枝之前出现时，不按行数猜测未推送提交", () => {
  const merged = [
    make("merge", "main", "topic"),
    { ...make("main", "root"), refs: ["origin/main"] },
    make("topic", "root"),
    make("root"),
  ];
  expect([...outgoingCommits(merged, { ...tracking, ahead: 2 })]).toEqual(["merge", "topic"]);
});
it("分叉和截断的历史只标记能确定的父链", () => {
  const divergent = { ...tracking, ahead: 2, behind: 1 };
  expect([...outgoingCommits(history, divergent)]).toEqual(["head", "base"]);
  expect([
    ...outgoingCommits([make("merge", "one", "two"), make("one"), make("two")], divergent),
  ]).toEqual(["merge"]);
  expect([...outgoingCommits(history.slice(0, 1), divergent)]).toEqual(["head"]);
});
it("不把上游或空历史误标为未推送", () => {
  expect(outgoingCommits(history, tracking, "head").size).toBe(0);
  expect(outgoingCommits([], tracking).size).toBe(0);
});

it("selects the workspace file in a repository patch and guards outside paths", () => {
  const files = [
    "README.md",
    "other/web/src/App.vue",
    "apps/mistyberry-code/web/src/App.vue",
    "apps/mistyberry-code/server/a.cs",
    "apps/mistyberry-code2/web/src/App.vue",
  ];
  const paths = commitWorkspacePaths(files, "/repo/apps/mistyberry-code", "web/src/App.vue");
  expect(paths.selected).toBe(files[2]);
  expect(paths.toWorkspace(files[2]!)).toBe("web/src/App.vue");
  expect(paths.toWorkspace(files[3]!)).toBe("server/a.cs");
  expect(paths.toWorkspace(files[4]!)).toBeNull();
  expect(paths.toWorkspace("README.md")).toBeNull();
  expect(commitWorkspacePaths(files, "/repo", "README.md").toWorkspace("README.md")).toBe(
    "README.md",
  );
  expect(
    commitWorkspacePaths(files, "/repo/apps/mistyberry-code", "renamed.vue").toWorkspace(files[3]!),
  ).toBe("server/a.cs");
  expect(
    commitWorkspacePaths(files, "/repo/outside", "README.md", "outside/").toWorkspace("README.md"),
  ).toBeNull();
});
