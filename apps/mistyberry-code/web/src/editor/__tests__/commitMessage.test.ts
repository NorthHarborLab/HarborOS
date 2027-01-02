import { describe, it, expect, vi } from "vitest";
import type {
  DesktopDevEngineCatalog,
  DesktopDevGitStatus,
  DesktopDevGitDiffQuery,
} from "@mistyberry/desktop-sdk";
import {
  commitContext,
  commitMessageRequest,
  discoverCommitCatalog,
} from "../helpers/commitMessage";
import { commitSelection, stageSelection } from "../helpers/repositoryActions";
import { categorizeGitFiles } from "../helpers/gitReview";

const file = {
  indexStatus: "M",
  worktreeStatus: " ",
  staged: true,
  unstaged: false,
  conflicted: false,
  untracked: false,
  originalPath: null,
  path: "index.ts",
};
const status: DesktopDevGitStatus = {
  isGitRepository: true,
  workspaceId: "one",
  branchName: "main",
  branch: "main",
  upstream: null,
  headOid: "a1",
  ahead: 0,
  behind: 0,
  stashCount: 0,
  isClean: false,
  files: [
    file,
    {
      ...file,
      path: "private.ts",
      indexStatus: " ",
      worktreeStatus: "M",
      staged: false,
      unstaged: true,
    },
  ],
};
function reader() {
  return {
    gitStatus: async () => status,
    gitDiff: vi.fn(async (_: string, query?: DesktopDevGitDiffQuery) => ({
      staged: !!query?.staged,
      diff: query?.staged ? "staged change" : "private change",
      truncated: false,
      path: null,
    })),
  };
}
describe("AI 提交消息无状态草拟", () => {
  it.each(["agy", "codex", "custom"] as const)(
    "只为 %s 发送暂存区差异和配置的无状态提示词",
    async (engine) => {
      const api = reader();
      const ctx = await commitContext(api, "one", false);
      expect(api.gitDiff).toHaveBeenCalledExactlyOnceWith("one", { staged: true });
      const request = commitMessageRequest(engine, "chosen", "按我的规则概括", ctx);
      expect(request).toMatchObject({ model: "chosen", engine });
      expect(request.prompt).toContain("按我的规则概括");
      expect(request.prompt).toContain("staged change");
      expect(request.prompt).not.toContain("private");
    },
  );
  it("提交全部时分别读取索引和工作树，截断时提示", async () => {
    const api = reader();
    api.gitDiff.mockResolvedValueOnce({
      path: null,
      diff: "a".repeat(30000),
      staged: true,
      truncated: false,
    });
    const ctx = await commitContext(api, "one", true);
    expect(ctx.truncated).toBe(true);
    expect(ctx.patches.join("")).toContain("private change");
    expect(ctx.patches.join("").length).toBeLessThan(20000);
  });
  it("拒绝工作区不匹配、空暂存区和错误的差异来源", async () => {
    const api = reader();
    await expect(commitContext(api, "other", false)).rejects.toThrow();
    await expect(
      commitContext({ ...api, gitStatus: async () => ({ ...status, files: [] }) }, "one", false),
    ).rejects.toThrow();
    expect(api.gitDiff).not.toHaveBeenCalled();
    api.gitDiff.mockResolvedValueOnce({
      path: null,
      diff: "private",
      staged: false,
      truncated: false,
    });
    await expect(commitContext(api, "one", false)).rejects.toThrow();
  });
  it("暂存全部后切换工作区不继续提交", async () => {
    let active = true;
    const api = {
      gitStage: async () => {
        active = false;
        return status;
      },
      gitCommit: vi.fn(),
    };
    await expect(
      commitSelection(api, "one", categorizeGitFiles(status), "提交", true, () => active),
    ).rejects.toThrow();
    expect(api.gitCommit).not.toHaveBeenCalled();
  });
  it("目录暂存超过 500 条时分批，切换后不执行后续批次", async () => {
    let active = true;
    const gitStage = vi.fn(async () => status);
    const paths = Array.from({ length: 505 }, (_, i) => String(i));
    await stageSelection(
      { gitStage },
      "one",
      paths,
      false,
      () => active,
      () => {
        active = false;
      },
    );
    expect(gitStage).toHaveBeenCalledExactlyOnceWith("one", {
      paths: paths.slice(0, 500),
      unstage: false,
    });
  });
});

function createEngineCatalog(
  engine: "agy" | "codex" | "custom",
  modelId: string,
  capturedAt: string,
): DesktopDevEngineCatalog {
  return {
    engine,
    protocol: engine === "agy" ? "acp" : engine === "codex" ? "app-server" : "mistyberry-ai",
    accountType: null,
    models: [
      {
        id: modelId,
        name: modelId,
        isDefault: true,
        efforts: [],
        defaultEffort: null,
        inputs: ["text"],
        serviceTiers: [],
      },
    ],
    modes: ["plan"],
    commands: [],
    quotas: [],
    capturedAt,
    warnings: [],
  };
}

describe("提交消息模型目录委托 MistyBerry.AI 缓存与刷新", () => {
  it("默认查询不携带 refresh，手动刷新向本机 CLI 透传 refresh 标志，并拒绝引擎错位响应", async () => {
    const now = new Date(2026, 11, 24, 9, 0, 0).toISOString();
    const discoverEngine = vi
      .fn()
      .mockResolvedValueOnce(createEngineCatalog("codex", "m1", now))
      .mockResolvedValueOnce(createEngineCatalog("codex", "m2", now))
      .mockResolvedValueOnce(createEngineCatalog("custom", "c1", now))
      .mockResolvedValueOnce(createEngineCatalog("agy", "wrong", now));

    const cached = await discoverCommitCatalog({ discoverEngine }, "ws-1", "codex", false);
    expect(cached.models[0]?.id).toBe("m1");
    expect(discoverEngine).toHaveBeenLastCalledWith("ws-1", "codex");

    const refreshed = await discoverCommitCatalog({ discoverEngine }, "ws-1", "codex", true);
    expect(refreshed.models[0]?.id).toBe("m2");
    expect(discoverEngine).toHaveBeenLastCalledWith("ws-1", "codex", { refresh: true });

    const custom = await discoverCommitCatalog({ discoverEngine }, "ws-1", "custom", true);
    expect(custom.models[0]?.id).toBe("c1");
    expect(discoverEngine).toHaveBeenLastCalledWith("ws-1", "custom");

    await expect(discoverCommitCatalog({ discoverEngine }, "ws-1", "codex", false)).rejects.toThrow(
      "引擎目录与所选引擎不符",
    );
  });
});
