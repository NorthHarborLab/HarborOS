import { createSSRApp, h } from "vue";
import { renderToString } from "vue/server-renderer";
import { describe, expect, it } from "vitest";
import UnifiedDiffViewer from "./components/UnifiedDiffViewer.vue";
import type { DesktopDevGitStatus } from "./definitions/types";
import { categorizeGitFiles, parseUnifiedDiff } from "./helpers/diffParser";

describe("Unified Diff parser, renderer, and Git status categorizer", () => {
  const samplePatch = [
    "diff --git a/src/core/engine.ts b/src/core/engine.ts",
    "index 3b18e51..92d4c8f 100644",
    "--- a/src/core/engine.ts",
    "+++ b/src/core/engine.ts",
    "@@ -10,4 +10,5 @@ export function resolveTimeout()",
    " const MIN_TIMEOUT = 1000;",
    "-const DEFAULT_TIMEOUT = 5000;",
    "+const DEFAULT_TIMEOUT = 15000;",
    "+const MAX_TIMEOUT = 60000;",
    " return DEFAULT_TIMEOUT;",
    "\\ No newline at end of file",
  ].join("\n");

  it("parses multi-line unified diff hunks with accurate old/new line numbers and addition/deletion statistics", () => {
    const parsed = parseUnifiedDiff(samplePatch);
    expect(parsed.isEmpty).toBe(false);
    expect(parsed.additions).toBe(2);
    expect(parsed.deletions).toBe(1);
    expect(parsed.files).toHaveLength(1);
    expect(parsed.files[0]?.oldPath).toBe("src/core/engine.ts");
    expect(parsed.files[0]?.newPath).toBe("src/core/engine.ts");

    const hunkLines = parsed.lines.filter((line) => line.kind !== "meta");
    expect(hunkLines.map((l) => [l.kind, l.oldLine, l.newLine, l.prefix])).toEqual([
      ["hunk", null, null, "@@"],
      ["context", 10, 10, " "],
      ["del", 11, null, "-"],
      ["add", null, 11, "+"],
      ["add", null, 12, "+"],
      ["context", 12, 13, " "],
    ]);
  });

  it("handles empty diff input and untracked /dev/null patches cleanly", () => {
    expect(parseUnifiedDiff("   \n").isEmpty).toBe(true);

    const newFilePatch = [
      "diff --git a/dev/null b/README.md",
      "--- /dev/null",
      "+++ b/README.md",
      "@@ -0,0 +1,2 @@",
      "+# New Project",
      "+Ready.",
    ].join("\n");
    const parsed = parseUnifiedDiff(newFilePatch);
    expect(parsed.files[0]?.oldPath).toBeNull();
    expect(parsed.files[0]?.newPath).toBe("README.md");
    expect(parsed.additions).toBe(2);
    expect(parsed.deletions).toBe(0);
  });

  it("renders UnifiedDiffViewer component with semantic line attributes, line numbers, and stats", async () => {
    const parsed = parseUnifiedDiff(samplePatch);
    const app = createSSRApp({
      render: () =>
        h(UnifiedDiffViewer, {
          target: { path: "src/core/engine.ts", staged: true, section: "staged" },
          diff: {
            workspaceId: "188000000000000202",
            path: "src/core/engine.ts",
            staged: true,
            diff: samplePatch,
            truncated: true,
          },
          parsed,
          loading: false,
          allowExpand: true,
        }),
    });

    const html = await renderToString(app);
    expect(html).toContain("src/core/engine.ts");
    expect(html).toContain("已暂存 Staged");
    expect(html).toContain("+2");
    expect(html).toContain("-1");
    expect(html).toContain('data-kind="add"');
    expect(html).toContain('data-kind="del"');
    expect(html).toContain('data-kind="hunk"');
    expect(html).toContain("const MAX_TIMEOUT = 60000;");
    expect(html).toContain("服务端已按安全阈值截断预览");
  });

  it("categorizes staged, unstaged, dual MM, and untracked Git status entries accurately", () => {
    const status: DesktopDevGitStatus = {
      workspaceId: "188000000000000202",
      worktreePath: "/srv/repos/demo",
      isGitRepository: true,
      branchName: "feat/workbench",
      branch: "feat/workbench",
      upstream: "origin/feat/workbench",
      headOid: "17b4900abcdef",
      ahead: 2,
      behind: 0,
      stashCount: 0,
      isClean: false,
      files: [
        {
          path: "src/staged-only.ts",
          originalPath: null,
          indexStatus: "A",
          worktreeStatus: " ",
          staged: true,
          unstaged: false,
          untracked: false,
          conflicted: false,
        },
        {
          path: "src/both-modified.ts",
          originalPath: null,
          indexStatus: "M",
          worktreeStatus: "M",
          staged: true,
          unstaged: true,
          untracked: false,
          conflicted: false,
        },
        {
          path: "src/new-helper.ts",
          originalPath: null,
          indexStatus: "?",
          worktreeStatus: "?",
          staged: false,
          unstaged: false,
          untracked: true,
          conflicted: false,
        },
      ],
    };

    const groups = categorizeGitFiles(status);
    expect(groups.totalCount).toBe(3);
    expect(groups.stagedFiles.map((f) => [f.path, f.badge, f.stagedQuery])).toEqual([
      ["src/staged-only.ts", "A", true],
      ["src/both-modified.ts", "M", true],
    ]);
    expect(groups.unstagedFiles.map((f) => [f.path, f.badge, f.stagedQuery])).toEqual([
      ["src/both-modified.ts", "M", false],
    ]);
    expect(groups.untrackedFiles.map((f) => [f.path, f.badge, f.stagedQuery])).toEqual([
      ["src/new-helper.ts", "U", false],
    ]);
  });
});
