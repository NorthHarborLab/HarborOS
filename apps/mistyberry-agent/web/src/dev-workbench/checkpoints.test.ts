import type { DesktopDevCheckpointPart, DesktopDevGitFileStatus } from "@mistyberry/desktop-sdk";
import { describe, expect, it } from "vitest";
import { changedPaths, checkpointPaths, reviewLayers, versionLabel } from "./helpers/checkpoints";

describe("工作区检查点", () => {
  it("逐行保留中文和空格，拒绝重复、控制字符、绝对路径与超限项", () => {
    expect(checkpointPaths("代码 [1].ts\r\nsrc/a.txt\n")).toEqual(["代码 [1].ts", "src/a.txt"]);
    for (const input of [
      "a\na",
      "/a",
      "../a",
      "b/.git/c",
      "a\0b",
      " x",
      "",
      Array.from({ length: 33 }, (_, i) => String(i)).join("\n"),
    ])
      expect(() => checkpointPaths(input)).toThrow();
  });
  it("重命名时旧路径和新路径分别记录，遇到换行拒绝拆分", () => {
    const item: DesktopDevGitFileStatus = {
      path: "new",
      originalPath: "old",
      conflicted: false,
      staged: true,
      unstaged: false,
      untracked: false,
      indexStatus: "R",
      worktreeStatus: " ",
    };
    expect(changedPaths([item, item])).toBe("new\nold");
    expect(() => changedPaths([{ ...item, path: "one\ntwo" }])).toThrow();
  });
  it("恢复范围分别计算内容、权限、缺失和二进制差异", () => {
    const absent: DesktopDevCheckpointPart = { mode: 0, size: 0, digest: null, text: null };
    const empty = { mode: 420, size: 0, digest: "a", text: "" };
    const data = { ...empty, mode: 100644, text: null, size: 5, digest: "binary" };
    const view = {
      id: "a",
      path: "b",
      revision: "r",
      currentDisk: empty,
      savedDisk: absent,
      currentIndex: absent,
      savedIndex: data,
    };
    expect(reviewLayers(view, "disk")).toMatchObject([{ action: "删除", canCompare: true }]);
    expect(reviewLayers(view, "index")).toMatchObject([{ action: "创建", canCompare: false }]);
    expect(
      reviewLayers({ ...view, savedDisk: { ...empty, mode: 448 }, currentIndex: data }, "both"),
    ).toMatchObject([{ action: "改变权限" }, { changed: false }]);
    expect(versionLabel(empty, false)).toContain("644");
    expect(versionLabel(data, true)).toContain("100644");
  });
});
