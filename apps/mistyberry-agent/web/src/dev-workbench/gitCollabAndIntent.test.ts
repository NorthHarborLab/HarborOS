import { encodeAppIntent } from "@mistyberry/desktop-sdk";
import { createSSRApp, h } from "vue";
import { renderToString } from "vue/server-renderer";
import { describe, expect, it } from "vitest";
import GitHistoryGraphTab from "@mistyberry/dev-editor/git-history";
import GitReviewPane from "@mistyberry/dev-editor/git-review";
import type {
  DesktopDevGitCommitItem,
  DesktopDevGitStatus,
  DesktopDevProject,
  DesktopDevWorkspace,
} from "./definitions/types";
import {
  buildCommitGraphLayout,
  COMMIT_GRAPH_LANE_COLORS,
  parseCommitRefBadges,
} from "./helpers/commitGraph";
import { parseUnifiedDiff } from "./helpers/diffParser";
import {
  deriveGitFetchInput,
  deriveGitPullInput,
  deriveGitPushInput,
  deriveProjectPrefillFromPath,
  extractOpenProjectPathIntent,
  filterParsedDiffByFile,
  isSameOrChildPath,
  matchProjectOrWorkspaceByPath,
  shouldAutoSetUpstream,
} from "./helpers/gitSyncAndIntent";

function makeCommit(
  hash: string,
  parents: string[],
  subject: string,
  refs: string[] = [],
): DesktopDevGitCommitItem {
  return {
    hash,
    shortHash: hash.slice(0, 7),
    parents,
    authorName: "Hope",
    authorEmail: "hopeyan788@gmail.com",
    committedAt: "2026-12-20T06:00:00Z",
    subject,
    refs,
  };
}

describe("Commit Graph topological lane layout and CSS variable token compliance", () => {
  it("computes single-lane linear commit topology and parses HEAD, branch, remote, and tag refs", () => {
    const commits: DesktopDevGitCommitItem[] = [
      makeCommit("c333333000", ["c222222000"], "发布 1.1.0 版本", [
        "HEAD -> main",
        "origin/main",
        "tag: v1.1.0",
      ]),
      makeCommit("c222222000", ["c111111000"], "新增 SSH 密钥中心"),
      makeCommit("c111111000", [], "初始化仓库"),
    ];

    const layout = buildCommitGraphLayout(commits);
    expect(layout.maxLanes).toBe(1);
    expect(layout.rows).toHaveLength(3);
    expect(layout.rows[0]!.nodeLane).toBe(0);
    expect(layout.rows[1]!.nodeLane).toBe(0);
    expect(layout.rows[2]!.nodeLane).toBe(0);
    expect(layout.rows[2]!.isRoot).toBe(true);

    const badges = parseCommitRefBadges(commits[0]!.refs);
    expect(badges.map((b) => ({ kind: b.kind, label: b.label }))).toEqual([
      { kind: "head", label: "HEAD" },
      { kind: "branch", label: "main" },
      { kind: "remote", label: "origin/main" },
      { kind: "tag", label: "v1.1.0" },
    ]);
  });

  it("allocates parallel lanes for merge commits and converges branches back into base parent lane", () => {
    // Topological order:
    // M (merge: parents A, F2)
    // F2 (feature commit on lane 1: parent F1)
    // A  (mainline commit on lane 0: parent B)
    // F1 (feature commit on lane 1: parent B -> converges back to lane 0!)
    // B  (shared ancestor on lane 0: root)
    const commits: DesktopDevGitCommitItem[] = [
      makeCommit("m000000000", ["a000000000", "f200000000"], "Merge branch feat/git-graph"),
      makeCommit("f200000000", ["f100000000"], "实现 Commit Graph SVG 组件", ["feat/git-graph"]),
      makeCommit("a000000000", ["b000000000"], "主线并行更新文档"),
      makeCommit("f100000000", ["b000000000"], "提取纯函数拓扑算法"),
      makeCommit("b000000000", [], "基础工程骨架"),
    ];

    const layout = buildCommitGraphLayout(commits);
    expect(layout.maxLanes).toBe(2);

    const [rowM, rowF2, rowA, rowF1, rowB] = layout.rows;
    expect(rowM!.isMerge).toBe(true);
    expect(rowM!.nodeLane).toBe(0);
    // F2 sits on the branched lane 1 while lane 0 passes through toward A
    expect(rowF2!.nodeLane).toBe(1);
    expect(rowA!.nodeLane).toBe(0);
    // F1 sits on lane 1 and its parent B is already tracked on lane 0, so lane 1 curves into lane 0 and releases!
    expect(rowF1!.nodeLane).toBe(1);
    expect(rowF1!.segments.some((s) => s.d.includes("C "))).toBe(true);
    // Shared base B sits cleanly back on lane 0
    expect(rowB!.nodeLane).toBe(0);

    // Every single color token must use semantic CSS custom properties (0 hex/rgb/hsl)
    for (const token of COMMIT_GRAPH_LANE_COLORS) {
      expect(token.startsWith("var(--")).toBe(true);
      expect(token).not.toMatch(/#|rgb\(|hsl\(/i);
    }
    for (const row of layout.rows) {
      expect(row.nodeColorVar.startsWith("var(--")).toBe(true);
      for (const seg of row.segments) {
        expect(seg.colorVar.startsWith("var(--")).toBe(true);
      }
    }
  });

  it("renders GitHistoryGraphTab SVG topology with semantic CSS variables and commit badges", async () => {
    const commits: DesktopDevGitCommitItem[] = [
      makeCommit("9a8b7c6d5e", ["1a2b3c4d5e", "5e4d3c2b1a"], "合入远程同步特性", [
        "HEAD -> main",
        "tag: v1.1.0",
      ]),
      makeCommit("5e4d3c2b1a", ["1a2b3c4d5e"], "新增 SSH 密钥在线生成"),
      makeCommit("1a2b3c4d5e", [], "初始提交", ["origin/main"]),
    ];

    const html = await renderToString(
      createSSRApp({
        render: () =>
          h(GitHistoryGraphTab, {
            commits,
            tracking: { upstream: "origin/main", headOid: commits[0]!.hash, ahead: 2, behind: 0 },
            loading: false,
            selectedCommitHash: "9a8b7c6d5e",
          }),
      }),
    );

    expect(html).toContain("<svg");
    expect(html).toContain("var(--accent)");
    expect(html).toContain("9a8b7c6");
    expect(html).toContain("v1.1.0");
    expect(html).toContain("合入远程同步特性");
    expect(html.match(/class="git-sync-badge git-outgoing"/g)).toHaveLength(2);
    expect(html).toContain("尚未推送到 origin/main");
    expect(html).not.toMatch(/#[0-9a-f]{3,8}/i);
  });
});

describe("Cross-app Intent matching, prefill derivation, and Git sync parameter derivation", () => {
  const sampleProjects: DesktopDevProject[] = [
    {
      id: "proj-1",
      name: "MistyBerry",
      rootPath: "/srv/repos/mistyberry",
      defaultEngine: "agy",
      defaultModel: null,
      defaultEffort: "high",
      defaultMode: "accept-edits",
      apiKeySecretReference: null,
      gitAuthMode: "local-ssh-key",
      gitSshKeyName: "id_ed25519_mistyberry",
      gitSecretReference: null,
      ownerAccountId: "1",
      version: 1,
      createdAt: "2026-12-20T00:00:00Z",
      updatedAt: "2026-12-20T00:00:00Z",
    },
    {
      id: "proj-2",
      name: "MistyBerry Submodule",
      rootPath: "/srv/repos/mistyberry/packages/sub",
      defaultEngine: "codex",
      defaultModel: null,
      defaultEffort: "medium",
      defaultMode: "plan",
      apiKeySecretReference: null,
      gitAuthMode: "default",
      ownerAccountId: "1",
      version: 1,
      createdAt: "2026-12-20T00:00:00Z",
      updatedAt: "2026-12-20T00:00:00Z",
    },
  ];

  const sampleWorkspaces: Record<string, DesktopDevWorkspace[]> = {
    "proj-1": [
      {
        id: "ws-1-main",
        projectId: "proj-1",
        name: "主工作区",
        branchName: "main",
        worktreePath: "/srv/repos/mistyberry",
        isPrimary: true,
        createdAt: "2026-12-20T00:00:00Z",
      },
      {
        id: "ws-1-feat",
        projectId: "proj-1",
        name: "并行特性分支",
        branchName: "feat/ports",
        worktreePath: "/var/mistyberry-worktrees/mistyberry-feat-ports",
        isPrimary: false,
        createdAt: "2026-12-20T00:00:00Z",
      },
    ],
  };

  it("matches exact project/worktree paths, child subdirectories by longest specificity, and parent containers without false prefix hits", () => {
    expect(isSameOrChildPath("/srv/repos/mistyberry", "/srv/repos/mistyberry-other")).toBe(false);
    expect(isSameOrChildPath("/srv/repos/mistyberry", "/srv/repos/mistyberry/src/Program.cs")).toBe(true);

    // Exact match on isolated secondary worktree path
    const wtExact = matchProjectOrWorkspaceByPath(
      "/var/mistyberry-worktrees/mistyberry-feat-ports/",
      sampleProjects,
      sampleWorkspaces,
    );
    expect(wtExact?.project.id).toBe("proj-1");
    expect(wtExact?.workspace?.id).toBe("ws-1-feat");
    expect(wtExact?.relation).toBe("exact");

    // Subdirectory inside nested project picks the more specific proj-2 over proj-1
    const nestedSub = matchProjectOrWorkspaceByPath(
      "/srv/repos/mistyberry/packages/sub/src/index.ts",
      sampleProjects,
      sampleWorkspaces,
    );
    expect(nestedSub?.project.id).toBe("proj-2");
    expect(nestedSub?.relation).toBe("target-inside-candidate");

    // Parent directory containing registered project matches via candidate-inside-target
    const parentMatch = matchProjectOrWorkspaceByPath(
      "/srv/repos",
      sampleProjects,
      sampleWorkspaces,
    );
    expect(parentMatch).not.toBeNull();
    expect(parentMatch?.relation).toBe("candidate-inside-target");

    // Unregistered sibling directory must NOT match /srv/repos/mistyberry
    const unregistered = matchProjectOrWorkspaceByPath(
      "/srv/repos/mistyberry-new-service",
      sampleProjects,
      sampleWorkspaces,
    );
    expect(unregistered).toBeNull();
  });

  it("parses open-project-path intent params and derives new project prefill name & rootPath", () => {
    const encoded = encodeAppIntent({
      intent: "open-project-path",
      rootPath: "  /opt/workspace/ai-gateway/  ",
    });
    const extracted = extractOpenProjectPathIntent(encoded);
    expect(extracted).toBe("/opt/workspace/ai-gateway");

    expect(deriveProjectPrefillFromPath(extracted!)).toEqual({
      rootPath: "/opt/workspace/ai-gateway",
      name: "ai-gateway",
    });

    expect(deriveProjectPrefillFromPath("/")).toBeNull();
    expect(
      extractOpenProjectPathIntent(encodeAppIntent({ intent: "focus-port", port: 8080 })),
    ).toBeNull();
  });

  it("derives Fetch, Pull (--rebase), and Push (auto setUpstream when no upstream) parameters and filters multi-file diff", () => {
    const unboundStatus: DesktopDevGitStatus = {
      isGitRepository: true,
      branchName: "feat/new-branch",
      branch: "feat/new-branch",
      upstream: null,
      headOid: "abcdef1234567",
      ahead: 0,
      behind: 0,
      stashCount: 0,
      isClean: true,
      files: [],
    };

    expect(shouldAutoSetUpstream(unboundStatus)).toBe(true);
    expect(deriveGitPushInput(unboundStatus, false, "origin")).toEqual({
      remoteName: "origin",
      setUpstream: true,
    });

    const boundStatus: DesktopDevGitStatus = {
      ...unboundStatus,
      upstream: "upstream/main",
      ahead: 3,
      behind: 2,
    };
    expect(shouldAutoSetUpstream(boundStatus)).toBe(false);
    expect(deriveGitPushInput(boundStatus, false, "origin")).toEqual({
      remoteName: "upstream",
      setUpstream: false,
    });
    expect(deriveGitPullInput(boundStatus, true, "origin")).toEqual({
      remoteName: "upstream",
      rebase: true,
    });
    expect(deriveGitFetchInput(boundStatus, "origin", true)).toEqual({
      remoteName: "upstream",
      prune: true,
    });

    const multiDiff = parseUnifiedDiff(
      [
        "diff --git a/src/a.ts b/src/a.ts",
        "--- a/src/a.ts",
        "+++ b/src/a.ts",
        "@@ -1,1 +1,2 @@",
        " const a = 1;",
        "+const b = 2;",
        "diff --git a/src/c.ts b/src/c.ts",
        "--- a/src/c.ts",
        "+++ b/src/c.ts",
        "@@ -1,2 +1,1 @@",
        "-const oldVal = true;",
        " export const ok = 1;",
      ].join("\n"),
    );
    const filteredA = filterParsedDiffByFile(multiDiff, "src/a.ts");
    expect(filteredA.files).toHaveLength(1);
    expect(filteredA.additions).toBe(1);
    expect(filteredA.deletions).toBe(0);
  });

  it("renders GitReviewPane sync bar badges, auto setUpstream state, three tabs, and code-studio edit action", async () => {
    const status: DesktopDevGitStatus = {
      isGitRepository: true,
      branchName: "feat/collab",
      branch: "feat/collab",
      upstream: null,
      headOid: "1234567890abcdef",
      ahead: 2,
      behind: 1,
      stashCount: 1,
      isClean: false,
      files: [
        {
          path: "src/App.vue",
          originalPath: null,
          indexStatus: " ",
          worktreeStatus: "M",
          staged: false,
          unstaged: true,
          untracked: false,
          conflicted: false,
        },
      ],
    };

    const html = await renderToString(
      createSSRApp({
        render: () =>
          h(GitReviewPane, {
            checkpointAvailable: true,
            forgeAvailable: true,
            project: null,
            workspace: {
              id: "ws-1",
              branchName: "feat/collab",
              worktreePath: "/srv/repos/mistyberry",
            },
            activeTab: "changes",
            gitStatus: status,
            gitLoading: false,
            gitActionBusy: false,
            syncingOp: null,
            pullRebase: true,
            pushSetUpstream: false,
            canWriteGit: true,
            canManageProject: true,
            stagedFiles: [],
            unstagedFiles: [
              {
                key: "unstaged:src/App.vue",
                section: "unstaged",
                path: "src/App.vue",
                originalPath: null,
                badge: "M",
                tone: "warning",
                stagedQuery: false,
                raw: status.files[0]!,
              },
            ],
            untrackedFiles: [],
            totalCount: 1,
            selectedTarget: null,
            currentDiff: null,
            parsedDiff: { files: [], lines: [], additions: 0, deletions: 0, isEmpty: true },
            diffLoading: false,
            commitMessage: "",
            autoStageAll: true,
            committing: false,
            stashes: [],
            stashLoading: false,
            stashDrawerOpen: false,
            commits: [],
            logLoading: false,
            selectedCommitHash: null,
            branches: [],
            branchesLoading: false,
            remotes: [],
            remotesLoading: false,
            connectionTestResult: null,
            testingConnection: false,
          }),
      }),
    );

    expect(html).toContain("open-checkpoints");
    expect(html).toContain("未绑定上游");
    expect(html).toContain("↓1");
    expect(html).toContain("↑2");
    expect(html).toContain("自动绑定上游 (-u)");
    expect(html).toContain("变更");
    expect(html).toContain("历史");
    expect(html).toContain("分支与远程");
    expect(html).toContain("编辑");
  });
});
