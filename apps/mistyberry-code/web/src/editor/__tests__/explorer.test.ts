import { expect, it } from "vitest";
import type { DesktopDevGitFileStatus } from "@mistyberry/desktop-sdk";
import type { FlattenedTreeRow } from "../definitions/types";
import { buildGitStatusMap, explorerRows } from "../helpers/explorer";
import { gitStatusTone } from "../definitions/constants";

function row(relativePath: string, depth: number, expanded = false): FlattenedTreeRow {
  return {
    depth,
    expanded,
    loading: false,
    entry: {
      name: relativePath.split("/").pop()!,
      relativePath,
      kind: expanded ? "directory" : "file",
      hasChildren: expanded,
      isIgnored: false,
      gitStatus: null,
      sizeBytes: 0,
      updatedAt: "",
    },
  };
}
function deletion(path: string): DesktopDevGitFileStatus {
  return {
    path,
    originalPath: null,
    indexStatus: " ",
    worktreeStatus: "D",
    staged: false,
    unstaged: true,
    conflicted: false,
    untracked: false,
  };
}
it("按编辑器与 Git 的简码区分修改、新增、未跟踪、冲突和删除", () => {
  expect(["M", "R", "A", "U", "??", "UU", "D", "!!", null].map(gitStatusTone)).toEqual([
    "info",
    "info",
    "success",
    "success",
    "success",
    "warning",
    "danger",
    "neutral",
    "neutral",
  ]);
});
it("删除项跟随父目录展开，目录消失时保留相对路径，已恢复的文件不重复", () => {
  const folder = row("src", 0, true);
  const files = [
    deletion("src/old/index.ts"),
    deletion("src/main.ts"),
    { ...deletion("gone.ts"), indexStatus: "D", worktreeStatus: " " },
  ];
  const rows = explorerRows([folder, row("src/main.ts", 1), row("README", 0)], files);
  expect(rows.map((r) => [r.entry.name, !!r.missing])).toEqual([
    ["src", false],
    ["main.ts", false],
    ["old/index.ts", true],
    ["README", false],
    ["gone.ts", true],
  ]);
  expect(rows[2]?.depth).toBe(1);
  expect(explorerRows([{ ...folder, expanded: false }], files).map((r) => r.entry.name)).toEqual([
    "src",
    "gone.ts",
  ]);
});
it("冲突不标为新增或缺失，不改动原文件记录", () => {
  const item = row("old.ts", 0);
  const [first] = explorerRows([item], [{ ...deletion("old.ts"), conflicted: true }]);
  expect(gitStatusTone(first?.entry.gitStatus)).toBe("warning");
  expect(item.entry.gitStatus).toBeNull();
});
it("将修改、新增、未跟踪和删除状态同步并聚合到文件与父目录", () => {
  const files: DesktopDevGitFileStatus[] = [
    {
      path: "src/app/Main.cs",
      originalPath: null,
      indexStatus: " ",
      worktreeStatus: "M",
      staged: false,
      unstaged: true,
      conflicted: false,
      untracked: false,
    },
    {
      path: "src/new/Added.cs",
      originalPath: null,
      indexStatus: "A",
      worktreeStatus: " ",
      staged: true,
      unstaged: false,
      conflicted: false,
      untracked: false,
    },
    {
      path: "src/new/Untracked.cs",
      originalPath: null,
      indexStatus: "?",
      worktreeStatus: "?",
      staged: false,
      unstaged: false,
      conflicted: false,
      untracked: true,
    },
    deletion("src/removed/Gone.cs"),
  ];
  const map = buildGitStatusMap(files);
  expect(map.get("src/app/Main.cs")).toBe("M");
  expect(map.get("src/app")).toBe("M");
  expect(map.get("src/new/Added.cs")).toBe("A");
  expect(map.get("src/new/Untracked.cs")).toBe("??");
  expect(map.get("src/new")).toBe("A");
  expect(map.get("src/removed")).toBe("D");
  expect(map.get("src")).toBe("M");

  const srcRow = row("src", 0, true);
  const mainRow = row("src/app/Main.cs", 2, false);
  const addedRow = row("src/new/Added.cs", 2, false);
  const result = explorerRows([srcRow, row("src/app", 1, true), mainRow, addedRow], files);
  expect(result.find((r) => r.entry.relativePath === "src")?.entry.gitStatus).toBe("M");
  expect(result.find((r) => r.entry.relativePath === "src/app/Main.cs")?.entry.gitStatus).toBe("M");
  expect(result.find((r) => r.entry.relativePath === "src/new/Added.cs")?.entry.gitStatus).toBe(
    "A",
  );
  expect(result.find((r) => r.entry.relativePath === "src/removed/Gone.cs")?.missing).toBe(true);
  expect(mainRow.entry.gitStatus).toBeNull();
});
