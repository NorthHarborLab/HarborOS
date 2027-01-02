import { createSSRApp, h } from "vue";
import { renderToString } from "vue/server-renderer";
import { describe, expect, it } from "vitest";
import AgentConversationPane from "./components/AgentConversationPane.vue";
import { createDefaultProjectDraft, createDefaultWorkspaceDraft } from "./definitions/constants";
import type { DesktopDevSession } from "./definitions/types";
import {
  buildCreateProjectPayload,
  buildCreateWorkspacePayload,
  buildGenerateSshKeyPayload,
  buildGitCheckoutCreatePayload,
  buildSaveRemotePayload,
  buildUpdateProjectPayload,
  canApprovePendingSession,
  isConflictError,
  isForbiddenError,
  isSessionActive,
  isSessionWaitingApproval,
  validateBranchCreateDraft,
  validateCommitInput,
  validateProjectDraft,
  validateRemoteDraft,
  validateSshKeyGenerateDraft,
  validateWorkspaceDraft,
} from "./helpers/validationAndState";

function createSampleSession(overrides: Partial<DesktopDevSession> = {}): DesktopDevSession {
  return {
    id: "188000000000000303",
    workspaceId: "188000000000000202",
    projectId: "188000000000000101",
    title: "重构服务事务层",
    engine: "codex",
    externalSessionId: "thread_codex_01",
    status: "waiting-approval",
    model: "gpt-5.4",
    effort: "high",
    mode: "plan",
    pendingApproval: {
      approvalId: "approval-42",
      kind: "command",
      title: "请求执行命令: dotnet test MistyBerry.slnx",
      command: "dotnet test MistyBerry.slnx -c Release",
      cwd: "/srv/repos/mistyberry",
      description: "运行集成回归测试以验证重构结果",
      payload: null,
      requestedAt: "2026-12-20T00:15:00Z",
    },
    lastError: null,
    latestSequence: 5,
    lastSequence: 5,
    ownerAccountId: "188000000000000001",
    createdAt: "2026-12-20T00:10:00Z",
    updatedAt: "2026-12-20T00:15:00Z",
    ...overrides,
  };
}

describe("Approval state judgment, form validation, and inline approval rendering", () => {
  it("accurately identifies active sessions, waiting-approval state, and user approval eligibility", () => {
    const waiting = createSampleSession();
    expect(isSessionActive(waiting.status)).toBe(true);
    expect(isSessionActive("running")).toBe(true);
    expect(isSessionActive("completed")).toBe(false);
    expect(isSessionActive("idle")).toBe(false);

    expect(isSessionWaitingApproval(waiting)).toBe(true);
    expect(canApprovePendingSession(waiting, true)).toBe(true);
    expect(canApprovePendingSession(waiting, false)).toBe(false);

    const missingApprovalObj = createSampleSession({ pendingApproval: null });
    expect(isSessionWaitingApproval(missingApprovalObj)).toBe(false);
    expect(canApprovePendingSession(missingApprovalObj, true)).toBe(false);

    const completedWithStaleObj = createSampleSession({ status: "completed" });
    expect(isSessionWaitingApproval(completedWithStaleObj)).toBe(false);
  });

  it("renders inline WaitingApproval card with command details and permission-gated action buttons", async () => {
    const waitingSession = createSampleSession();
    const renderPane = (
      canApproveCurrent: boolean,
      showExtensions = false,
      projectKey = false,
      mcp = false,
      running = true,
      engine: "agy" | "codex" | "custom" = "codex",
      hooks?: "agy" | "codex",
      apiMode: "assistant" | "direct" = "assistant",
    ) =>
      renderToString(
        createSSRApp({
          render: () =>
            h(AgentConversationPane, {
              project: null,
              workspace: {
                id: "188000000000000202",
                projectId: "188000000000000101",
                name: "主工作区",
                branchName: "main",
                worktreePath: "/srv/repos/mistyberry",
                isPrimary: true,
                createdAt: "2026-12-20T00:00:00Z",
              },
              session: waitingSession,
              blocks: [],
              loading: false,
              running,
              mcpApi: mcp
                ? {
                    mcpTools: async () => {
                      throw new Error("项目工具不能自动加载");
                    },
                  }
                : undefined,
              waitingApproval: true,
              canExecuteSession: true,
              canApproveCurrent,
              canListHooks: hooks === "codex",
              canListAgyHooks: hooks === "agy",
              extensionApi: showExtensions
                ? {
                    extensionLifecycle: async () => {
                      throw new Error("扩展不能自动安装或移除");
                    },
                    changeExtension: async () => {
                      throw new Error("扩展不能自动变更");
                    },
                    extensions: async () => {
                      throw new Error("目录不能自动加载");
                    },
                  }
                : undefined,
              sendingTurn: false,
              interrupting: false,
              approving: false,
              promptDraft: "",
              composerParams: {
                projectKey,
                engine,
                apiMode: engine === "custom" ? apiMode : undefined,
                model: "gpt-5.4",
                effort: "high",
                mode: "plan",
              },
              catalogIssue: "",
              catalogLoading: false,
            }),
        }),
      );

    for (const engine of ["agy", "codex"] as const) {
      const visible = await renderPane(false, true, false, false, false, engine, engine);
      const other = await renderPane(
        false,
        true,
        false,
        false,
        false,
        engine,
        engine === "agy" ? "codex" : "agy",
      );
      expect(visible).toContain("MCP、插件与钩子");
      expect(other).not.toContain("MCP、插件与钩子");
      expect(other).toContain("MCP 与插件");
    }
    const custom = await renderPane(false, true, false, false, false, "custom", "agy");
    expect(custom).not.toContain("engine-extensions");
    expect(custom).toContain("MistyBerry 编程助手");
    expect(custom).toContain("最近最多 12 轮完整问答");
    const direct = await renderPane(false, true, false, true, false, "custom", undefined, "direct");
    expect(direct).toContain("API 直连");
    expect(direct).toContain("仅发送本轮原文");
    expect(direct).not.toContain("最近最多 12 轮完整问答");
    expect(direct).not.toContain("dw-template-btn");
    expect(direct).not.toContain("workspace-tools-toggle");
    expect(direct).not.toContain("项目 MCP");
    expect(await renderPane(false, true)).toContain("engine-extensions");
    expect(await renderPane(false, true, true)).not.toContain("engine-extensions");
    const authorizedHtml = await renderPane(true);
    expect(authorizedHtml).not.toContain("engine-extensions");
    expect(authorizedHtml).toContain("WaitingApproval");
    expect(authorizedHtml).toContain("dotnet test MistyBerry.slnx -c Release");
    expect(authorizedHtml).toContain("批准执行");
    expect(authorizedHtml).toContain("拒绝");
    expect(authorizedHtml).not.toContain("未授予");

    const readonlyHtml = await renderPane(false);
    expect(authorizedHtml).not.toContain("项目 MCP");
    expect(await renderPane(true, false, false, true, false)).toContain("项目 MCP");
    expect(await renderPane(true, false, true, true, false)).not.toContain("项目 MCP");
    expect(await renderPane(true, false, false, true, true)).not.toContain("项目 MCP");
    waitingSession.pendingApproval!.kind = "project-mcp";
    expect(await renderPane(true)).toContain("只能拒绝");
    const mcpReview = await renderPane(true, false, false, true);
    expect(mcpReview).toContain("核对工具参数");
    expect(mcpReview).not.toContain("批准执行");
    waitingSession.pendingApproval!.command = "";
    expect(await renderPane(true, false, false, true)).toContain("只能拒绝");
    expect(readonlyHtml).toContain("dev.session/approve");
  });

  it("validates project form fields, path boundaries, and four gitAuthMode credential modes", () => {
    const emptyCheck = validateProjectDraft(createDefaultProjectDraft());
    expect(emptyCheck.valid).toBe(false);
    expect(emptyCheck.errors.name).toBeTruthy();
    expect(emptyCheck.errors.rootPath).toBeTruthy();

    const relativeCheck = validateProjectDraft({
      ...createDefaultProjectDraft(),
      name: "Demo",
      rootPath: "srv/repos/demo",
    });
    expect(relativeCheck.valid).toBe(false);
    expect(relativeCheck.errors.rootPath).toContain("/");

    const rootDirCheck = validateProjectDraft({
      ...createDefaultProjectDraft(),
      name: "Root",
      rootPath: "/",
    });
    expect(rootDirCheck.valid).toBe(false);

    const traversalCheck = validateProjectDraft({
      ...createDefaultProjectDraft(),
      name: "Escape",
      rootPath: "/srv/repos/../etc",
    });
    expect(traversalCheck.valid).toBe(false);

    const validDefaultDraft = {
      ...createDefaultProjectDraft(),
      name: "  MistyBerry Backend  ",
      rootPath: "  /srv/repos/mistyberry  ",
      defaultEngine: "codex" as const,
      defaultModel: "  gpt-5.4  ",
      defaultEffort: "xhigh" as const,
      defaultMode: "auto" as const,
      apiKeySecretReference: "  secrets/ai/openai-prod  ",
      gitAuthMode: "default" as const,
      gitSshKeyName: "should-clear-when-default",
      gitSecretReference: "should-clear-when-default",
    };
    expect(validateProjectDraft(validDefaultDraft).valid).toBe(true);
    expect(buildCreateProjectPayload(validDefaultDraft)).toEqual({
      name: "MistyBerry Backend",
      rootPath: "/srv/repos/mistyberry",
      defaultEngine: "codex",
      defaultModel: "gpt-5.4",
      defaultEffort: "xhigh",
      defaultMode: "auto",
      apiKeySecretReference: "secrets/ai/openai-prod",
      gitAuthMode: "default",
      gitSshKeyName: null,
      gitSecretReference: null,
    });

    // local-ssh-key mode requires gitSshKeyName and strips gitSecretReference
    const missingLocalKey = validateProjectDraft({
      ...validDefaultDraft,
      gitAuthMode: "local-ssh-key",
      gitSshKeyName: "   ",
    });
    expect(missingLocalKey.valid).toBe(false);
    expect(missingLocalKey.errors.gitSshKeyName).toBeTruthy();

    const validLocalKeyDraft = {
      ...validDefaultDraft,
      gitAuthMode: "local-ssh-key" as const,
      gitSshKeyName: "  id_ed25519_mistyberry  ",
      gitSecretReference: "secrets/git/unused",
    };
    expect(validateProjectDraft(validLocalKeyDraft).valid).toBe(true);
    expect(buildUpdateProjectPayload(validLocalKeyDraft, 3)).toMatchObject({
      gitAuthMode: "local-ssh-key",
      gitSshKeyName: "id_ed25519_mistyberry",
      gitSecretReference: null,
      version: 3,
    });

    // secret-ssh-key and secret-https-token require gitSecretReference
    const missingSecretRef = validateProjectDraft({
      ...validDefaultDraft,
      gitAuthMode: "secret-https-token",
      gitSecretReference: "",
    });
    expect(missingSecretRef.valid).toBe(false);
    expect(missingSecretRef.errors.gitSecretReference).toBeTruthy();

    const validSecretHttpsDraft = {
      ...validDefaultDraft,
      gitAuthMode: "secret-https-token" as const,
      gitSshKeyName: "id_ed25519_unused",
      gitSecretReference: "  config:secret/github-pat  ",
    };
    expect(validateProjectDraft(validSecretHttpsDraft).valid).toBe(true);
    expect(buildCreateProjectPayload(validSecretHttpsDraft)).toMatchObject({
      gitAuthMode: "secret-https-token",
      gitSshKeyName: null,
      gitSecretReference: "config:secret/github-pat",
    });
  });

  it("validates Worktree, branch creation, Git remote URLs, SSH key generation, and commit staging", () => {
    for (const badBranch of [
      "",
      "-b",
      "--upload-pack=evil",
      "/leading-slash",
      "trailing/",
      "feat/..escape",
      "feat//double",
      "branch.lock",
      "feat space",
    ]) {
      expect(
        validateWorkspaceDraft({
          ...createDefaultWorkspaceDraft(),
          branchName: badBranch,
        }).valid,
      ).toBe(false);
      expect(validateBranchCreateDraft({ branch: badBranch, startPoint: "" }).valid).toBe(false);
    }

    const goodWs = {
      branchName: "  feat/dev-workbench-ui  ",
      name: "  UI 并行分支  ",
      baseRef: "  main  ",
    };
    expect(validateWorkspaceDraft(goodWs).valid).toBe(true);
    expect(buildCreateWorkspacePayload(goodWs)).toEqual({
      branchName: "feat/dev-workbench-ui",
      name: "UI 并行分支",
      baseRef: "main",
    });

    expect(
      buildGitCheckoutCreatePayload({
        branch: "  feat/git-graph  ",
        startPoint: "  origin/main  ",
      }),
    ).toEqual({
      branch: "feat/git-graph",
      createNew: true,
      startPoint: "origin/main",
    });

    expect(validateRemoteDraft({ name: "-origin", url: "https://github.com/a/b.git" }).valid).toBe(
      false,
    );
    expect(validateRemoteDraft({ name: "origin", url: "invalid-url" }).valid).toBe(false);
    expect(
      validateRemoteDraft({ name: "origin", url: "git@github.com:mistyberry/workbench.git" }).valid,
    ).toBe(true);
    expect(
      buildSaveRemotePayload({
        name: "  origin  ",
        url: "  https://gitlab.example.com/mistyberry/core.git  ",
      }),
    ).toEqual({
      name: "origin",
      url: "https://gitlab.example.com/mistyberry/core.git",
    });

    expect(validateSshKeyGenerateDraft({ name: "../escape", comment: "" }).valid).toBe(false);
    expect(validateSshKeyGenerateDraft({ name: "-bad", comment: "" }).valid).toBe(false);
    expect(
      validateSshKeyGenerateDraft({
        name: "id_ed25519_mistyberry",
        comment: "mistyberry@dev",
      }).valid,
    ).toBe(true);
    expect(
      buildGenerateSshKeyPayload({
        name: "  id_ed25519_mistyberry  ",
        comment: "  mistyberry@dev  ",
      }),
    ).toEqual({
      name: "id_ed25519_mistyberry",
      comment: "mistyberry@dev",
    });

    expect(
      validateCommitInput({
        message: "   ",
        stagedCount: 1,
        totalChangedCount: 1,
        autoStageAll: false,
      }),
    ).toBeTruthy();

    expect(
      validateCommitInput({
        message: "修复工作台会话重连逻辑",
        stagedCount: 0,
        totalChangedCount: 2,
        autoStageAll: false,
      }),
    ).toContain("暂存");

    expect(
      validateCommitInput({
        message: "修复工作台会话重连逻辑",
        stagedCount: 0,
        totalChangedCount: 2,
        autoStageAll: true,
      }),
    ).toBeNull();

    expect(isConflictError({ status: 409 })).toBe(true);
    expect(isForbiddenError({ code: "FORBIDDEN", status: 403 })).toBe(true);
  });
});
