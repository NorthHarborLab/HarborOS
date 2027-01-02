import type { DesktopDevWorkbench } from "@desktop/contracts";
import { describe, expect, it, vi } from "vitest";
import { dispatchDevWorkbench } from "./devWorkbench";
import { createDevWorkbenchClient } from "./devWorkbenchClient";

function service(): DesktopDevWorkbench {
  return {
    engines: vi.fn(),
    maintenanceSettings: vi.fn(),
    updateMaintenanceSettings: vi.fn(),
    mcpTools: vi.fn(),
    handoffSession: vi.fn(),
    approveDocument: vi.fn(),
    approveKnowledge: vi.fn(),
    approveMcp: vi.fn(),
    listWorkflows: vi.fn(),
    previewWorkflow: vi.fn(),
    runWorkflowStep: vi.fn(),
    changeExtension: vi.fn(),
    extensionLifecycle: vi.fn(),
    extensions: vi.fn(),
    discoverEngine: vi.fn(),
    projects: vi.fn(),
    createProject: vi.fn(),
    updateProject: vi.fn(),
    deleteProject: vi.fn(),
    previewIsolatedAgent: vi.fn(),
    runIsolatedAgent: vi.fn(),
    cancelIsolatedAgent: vi.fn(),
    workspaceContainer: vi.fn(),
    containerTerminal: vi.fn(),
    workspaceTerminal: vi.fn(),
    gitCheckpoints: vi.fn(),
    createCheckpoint: vi.fn(),
    previewCheckpoint: vi.fn(),
    restoreCheckpoint: vi.fn(),
    deleteCheckpoint: vi.fn(),
    workspaces: vi.fn(),
    createWorkspace: vi.fn(),
    deleteWorkspace: vi.fn(),
    gitStatus: vi.fn(),
    gitDiff: vi.fn(),
    gitStage: vi.fn(),
    gitDiscard: vi.fn(),
    gitCommit: vi.fn(),
    draftGitCommitMessage: vi.fn(),
    listSshKeys: vi.fn(),
    generateSshKey: vi.fn(),
    gitLog: vi.fn(),
    gitCommitDetail: vi.fn(),
    gitCompare: vi.fn(),
    gitBranches: vi.fn(),
    gitCheckout: vi.fn(),
    gitDeleteBranch: vi.fn(),
    gitRenameBranch: vi.fn(),
    gitMergeBranch: vi.fn(),
    gitRebaseBranch: vi.fn(),
    gitCherryPick: vi.fn(),
    gitRemotes: vi.fn(),
    gitSaveRemote: vi.fn(),
    gitRemoveRemote: vi.fn(),
    testGitConnection: vi.fn(),
    gitFetch: vi.fn(),
    gitPull: vi.fn(),
    gitPush: vi.fn(),
    gitStashes: vi.fn(),
    gitStashPush: vi.fn(),
    gitStashApply: vi.fn(),
    gitStashDrop: vi.fn(),
    sessions: vi.fn(),
    createSession: vi.fn(),
    searchMessages: vi.fn(),
    organizeSession: vi.fn(),
    sourceCandidates: vi.fn(),
    inspectWorkspaceFile: vi.fn(),
    downloadWorkspacePart: vi.fn(),
    previewSource: vi.fn(),
    listAttachments: vi.fn(),
    beginAttachment: vi.fn(),
    uploadAttachmentPart: vi.fn(),
    completeAttachment: vi.fn(),
    downloadAttachmentPart: vi.fn(),
    cancelAttachment: vi.fn(),
    inspectAttachment: vi.fn(),
    previewAttachment: vi.fn(),
    createReview: vi.fn(),
    listReviews: vi.fn(),
    reviewThread: vi.fn(),
    createShare: vi.fn(),
    listShares: vi.fn(),
    viewShare: vi.fn(),
    revokeShare: vi.fn(),
    previewQuote: vi.fn(),
    nativeHistory: vi.fn(),
    previewHistory: vi.fn(),
    connectHistory: vi.fn(),
    compactSession: vi.fn(),
    sessionDetail: vi.fn(),
    sendTurn: vi.fn(),
    mergeTeam: vi.fn(),
    projectTeam: vi.fn(),
    taskCenter: vi.fn(),
    sessionGoal: vi.fn(),
    advanceGoal: vi.fn(),
    turnQueue: vi.fn(),
    dispatchQueuedTurn: vi.fn(),
    answerInput: vi.fn(),
    steerTurn: vi.fn(),
    interruptSession: vi.fn(),
    runBrowser: vi.fn(),
    liveBrowser: vi.fn(),
    liveSessionBrowser: vi.fn(),
    forge: vi.fn(),
    writeForge: vi.fn(),
    projectKnowledge: vi.fn(),
    approveBrowser: vi.fn(),
    previewTask: vi.fn(),
    previewEdit: vi.fn(),
    approveAction: vi.fn(),
    sessionEvents: vi.fn(),
    streamSession: vi.fn(),
    stopSessionStream: vi.fn(),
  };
}

describe("devWorkbench iframe protocol", () => {
  it("binds isolated Agent requests to a reviewed workspace input without launch options", async () => {
    const api = service();
    const calls: (number | undefined)[] = [];
    const client = createDevWorkbenchClient(async (method, params, timeout) => {
      calls.push(timeout);
      return (await dispatchDevWorkbench(method, params, api)) as never;
    });
    const workspaceId = "188000000000000303",
      runId = "a".repeat(32),
      revision = "F".repeat(64);
    const input = {
      runId,
      engine: "agy" as const,
      prompt: "检查\n代码",
      paths: ["src/一.ts", "index.js"],
    };
    await client.previewIsolatedAgent(workspaceId, input);
    await client.runIsolatedAgent(workspaceId, input, revision);
    await client.cancelIsolatedAgent(workspaceId, runId);
    expect(calls).toEqual([30_000, 160_000, 30_000]);
    expect(api.previewIsolatedAgent).toHaveBeenCalledWith(workspaceId, input);
    expect(api.runIsolatedAgent).toHaveBeenCalledWith(workspaceId, input, revision);
    expect(api.cancelIsolatedAgent).toHaveBeenCalledWith(workspaceId, runId);
    const invalid = [
      { runId: "A".repeat(32) },
      { runId: "0".repeat(31) },
      { engine: "custom" },
      { prompt: "" },
      { prompt: "  " },
      { prompt: "\u0000" },
      { prompt: "a".repeat(8001) },
      { paths: [] },
      { paths: ["a", "a"] },
      { paths: Array.from({ length: 17 }, (_, i) => String(i)) },
      { command: "run" },
      { network: "proxy" },
      { credentials: "private" },
      { profile: "any" },
      ...[
        "",
        "/tmp/a",
        "a//b",
        "../x",
        "src/../y",
        "-option",
        "x\\y",
        "x:y",
        ".git/config",
        "src/.env",
        "src/ x",
        "x /y",
        "x ".repeat(129),
        "a".repeat(257),
        "x\u202Ey",
        "a\tb",
        "\ud800",
        "id_rsa",
        "ID_ED25519/path",
        "AUTH.JSON",
        "tmp/credentials.json",
        "file.KEY",
        "a.pem/b",
        "client.pfx",
        "key.p12",
      ].map((path) => ({ paths: [path] })),
    ];
    for (const change of invalid) {
      const value = { workspaceId, input: { ...input, ...change } };
      await expect(
        dispatchDevWorkbench("devWorkbench.previewIsolatedAgent", value, api),
      ).rejects.toMatchObject({ status: 400 });
      await expect(
        dispatchDevWorkbench("devWorkbench.runIsolatedAgent", { ...value, revision }, api),
      ).rejects.toMatchObject({ status: 400 });
    }
    for (const extra of [
      { workspaceId: "../1" },
      { revision: "a".repeat(64) },
      { revision: undefined },
      { args: [] },
    ])
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.runIsolatedAgent",
          { workspaceId, input, revision, ...extra },
          api,
        ),
      ).rejects.toMatchObject({ status: 400 });
    await expect(
      dispatchDevWorkbench(
        "devWorkbench.previewIsolatedAgent",
        { workspaceId, input, revision },
        api,
      ),
    ).rejects.toMatchObject({ status: 400 });
    for (const extra of [{ runId: "" }, { workspaceId: ".." }, { revision }, { command: "run" }])
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.cancelIsolatedAgent",
          { workspaceId, runId, ...extra },
          api,
        ),
      ).rejects.toMatchObject({ status: 400 });
    expect(api.previewIsolatedAgent).toHaveBeenCalledOnce();
    expect(api.runIsolatedAgent).toHaveBeenCalledOnce();
    expect(api.cancelIsolatedAgent).toHaveBeenCalledOnce();
  });

  it("keeps SSH target selection and credentials outside both container requests", async () => {
    const api = service();
    const timeouts: (number | undefined)[] = [];
    const client = createDevWorkbenchClient(async (method, params, timeout) => {
      timeouts.push(timeout);
      return (await dispatchDevWorkbench(method, params, api)) as never;
    });
    const projectId = "188000000000000101",
      workspaceId = "188000000000000202",
      expectedRoot = "/repo";
    const preview = { projectId, workspaceId, expectedRoot };
    const revision = "F".repeat(64);
    await client.workspaceContainer(projectId, workspaceId, expectedRoot);
    await client.containerTerminal(projectId, workspaceId, expectedRoot, revision, 100, 25);
    expect(timeouts).toEqual([65_000, 150_000]);
    for (const extra of [
      { transport: "ssh" },
      { host: "other" },
      { url: "ssh://remote" },
      { credential: "key" },
      { directory: "/other" },
      { sudo: true },
    ]) {
      await expect(
        dispatchDevWorkbench("devWorkbench.workspaceContainer", { ...preview, ...extra }, api),
      ).rejects.toMatchObject({ status: 400 });
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.containerTerminal",
          { ...preview, revision, cols: 100, rows: 25, ...extra },
          api,
        ),
      ).rejects.toMatchObject({ status: 400 });
    }
    expect(api.workspaceContainer).toHaveBeenCalledOnce();
    expect(api.containerTerminal).toHaveBeenCalledOnce();
  });

  it("accepts one reviewed MCP binding without launch parameters", async () => {
    const api = service();
    const client = createDevWorkbenchClient(
      async (method, params) => (await dispatchDevWorkbench(method, params, api)) as never,
    );
    const id = "188000000000000303",
      approvalId = "a".repeat(32);
    const mcpTool = { name: "lookup", revision: "B".repeat(64) };
    await client.mcpTools(id);
    const knowledge = { projectId: id, revision: 1, model: "A".repeat(64), ids: [approvalId] };
    const reference = {
      sessionId: id,
      startSequence: 1,
      endSequence: 2,
      offset: 0,
      length: 4,
      revision: "B".repeat(64),
    };
    const handoff = {
      reference,
      sourceEngine: "agy",
      engine: "codex",
      model: "test",
      prompt: "go",
      clientRequestId: approvalId,
      expectedSequence: 3,
    } as const;
    await client.handoffSession(id, handoff);
    expect(api.handoffSession).toHaveBeenCalledWith(id, handoff);
    for (const extra of [
      { raw: "private" },
      { engine: "agy" },
      { engine: "custom" },
      { expectedSequence: 1 },
      { reference: { ...reference, sessionId: "89" } },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.handoffSession",
          { sessionId: id, input: { ...handoff, ...extra } },
          api,
        ),
      ).rejects.toMatchObject({ status: 400 });
    }
    expect(api.handoffSession).toHaveBeenCalledOnce();
    const review = {
      requestId: approvalId,
      source: { sessionId: id, startSequence: 2, endSequence: 4, ordinal: 1 },
      first: 1,
      last: 2,
      excerpt: "  a\\nb ",
      comment: "ok",
    };
    await client.createReview(review);
    expect(api.createReview).toHaveBeenCalledWith(review);
    await client.listReviews("sent", { source: review.source });
    expect(api.listReviews).toHaveBeenCalledWith("sent", { source: review.source });
    await client.reviewThread("received", id, { action: "reply", revision: 1, comment: "reply" });
    expect(api.reviewThread).toHaveBeenCalledOnce();
    for (const extra of [
      { last: 3 },
      { minutes: 15 },
      { recipientAccountId: id },
      { excerpt: " " },
      { ownerAccountId: id },
      { source: { ...review.source, ordinal: 0 } },
    ]) {
      await expect(
        dispatchDevWorkbench("devWorkbench.createReview", { input: { ...review, ...extra } }, api),
      ).rejects.toMatchObject({ status: 400 });
    }
    for (const input of [
      { action: "resolve", revision: 1 },
      { action: "open", revision: 0 },
      { action: "reply", revision: 1, comment: " " },
      { action: "open", revision: 1, comment: "x" },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.reviewThread",
          { direction: "received", reviewId: id, input },
          api,
        ),
      ).rejects.toMatchObject({ status: 400 });
    }
    expect(api.createReview).toHaveBeenCalledOnce();
    expect(api.reviewThread).toHaveBeenCalledOnce();
    const documentChoice = {
      workspaceId: id,
      model: "C".repeat(64),
      withhold: false as const,
      reference: {
        attachmentId: id,
        kind: "sheet" as const,
        section: "数据",
        cells: "A1:B2",
        revision: "D".repeat(64),
      },
    };
    await client.approveDocument(id, approvalId, documentChoice);
    expect(api.approveDocument).toHaveBeenCalledWith(id, approvalId, documentChoice);
    await client.approveDocument(id, approvalId, {
      workspaceId: id,
      model: documentChoice.model,
      withhold: true,
    });
    for (const extra of [
      { content: "leak" },
      { model: "bad" },
      { withhold: true },
      { reference: null },
      { reference: { ...documentChoice.reference, cells: "bad" } },
      { reference: { ...documentChoice.reference, path: "x" } },
      { reference: { attachmentId: id, kind: "image", revision: "A".repeat(64) } },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.approveDocument",
          { sessionId: id, approvalId, document: { ...documentChoice, ...extra } },
          api,
        ),
      ).rejects.toMatchObject({ status: 400 });
    }
    expect(api.approveDocument).toHaveBeenCalledTimes(2);
    await client.approveKnowledge(id, approvalId, knowledge);
    expect(api.approveKnowledge).toHaveBeenCalledWith(id, approvalId, knowledge);
    for (const extra of [
      { text: "private" },
      { ids: [approvalId, approvalId] },
      { ids: ["bad"] },
      { ids: Array(5).fill(approvalId) },
      { revision: -1 },
      { model: "bad" },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.approveKnowledge",
          { sessionId: id, approvalId, knowledge: { ...knowledge, ...extra } },
          api,
        ),
      ).rejects.toMatchObject({ status: 400 });
    }
    expect(api.approveKnowledge).toHaveBeenCalledOnce();
    await client.approveMcp(id, approvalId);
    expect(api.approveMcp).toHaveBeenCalledWith(id, approvalId);
    const input = {
      native: true,
      clientRequestId: approvalId,
      expectedSequence: 1,
      prompt: "read",
      mcpTool,
    };
    await client.sendTurn(id, input);
    expect(api.sendTurn).toHaveBeenCalledWith(id, input);
    for (const extra of [
      { mcpTool: { ...mcpTool, args: [] } },
      { mode: "auto" },
      { browserPreview: true },
      { native: false },
      { mcpTool: { name: "../x", revision: mcpTool.revision } },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.sendTurn",
          { sessionId: id, input: { ...input, ...extra } },
          api,
        ),
      ).rejects.toThrow();
    }
    expect(api.sendTurn).toHaveBeenCalledTimes(1);
  });
  it("accepts only one reviewed workflow step without inline content", async () => {
    const api = service();
    const client = createDevWorkbenchClient(
      async (method, params) => (await dispatchDevWorkbench(method, params, api)) as never,
    );
    const sessionId = "188000000000000303";
    const input = {
      name: "审查-1",
      revision: "B".repeat(64),
      step: 1,
      expectedSequence: 4,
      clientRequestId: "c".repeat(32),
    };
    await client.listWorkflows(sessionId);
    await client.previewWorkflow(sessionId, input.name);
    await client.runWorkflowStep(sessionId, input);
    expect(api.runWorkflowStep).toHaveBeenCalledWith(sessionId, input);
    for (const extra of [
      { name: "../x" },
      { step: 13 },
      { step: 0 },
      { prompt: "inline" },
      { expectedSequence: -1 },
      { revision: "broken" },
      { clientRequestId: "" },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.runWorkflowStep",
          { sessionId, input: { ...input, ...extra } },
          api,
        ),
      ).rejects.toThrow();
    }
    expect(api.runWorkflowStep).toHaveBeenCalledTimes(1);
  });
  it("limits extension changes to a fixed target and explicit review", async () => {
    const api = service();
    const client = createDevWorkbenchClient(
      async (method, params) => (await dispatchDevWorkbench(method, params, api)) as never,
    );
    const workspaceId = "188000000000000303";
    const name = "sample@local";
    await client.changeExtension(workspaceId, "codex", "plugin", name, true, null);
    expect(api.changeExtension).toHaveBeenCalledWith(
      workspaceId,
      "codex",
      "plugin",
      name,
      true,
      null,
    );
    for (const extra of [
      { name: "--help" },
      { name: "foo.enabled" },
      { args: [] },
      { engine: "custom" },
      { enabled: 0 },
      { reviewId: "" },
      { reviewId: undefined },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.changeExtension",
          {
            workspaceId,
            engine: "codex",
            kind: "plugin",
            name,
            enabled: true,
            reviewId: null,
            ...extra,
          },
          api,
        ),
      ).rejects.toThrow();
    }
    expect(api.changeExtension).toHaveBeenCalledTimes(1);
  });
  it("only forwards lifecycle operations on precisely bound engine identifiers", async () => {
    const api = service();
    const client = createDevWorkbenchClient(async (method, params, timeout) => {
      expect(timeout).toBe(150_000);
      return (await dispatchDevWorkbench(method, params, api)) as never;
    });
    const workspaceId = "188000000000000303",
      ticket = "a".repeat(32);
    const base = {
      workspaceId,
      engine: "codex",
      kind: "plugin",
      name: "sample@local",
      operation: "install",
      reviewId: null,
    };
    for (const change of [
      { name: "sample" },
      { name: "sample@@local" },
      { name: "-sample@local" },
      { name: "sample@--help" },
      { name: "sample@" },
      { name: "@local" },
      { name: "x".repeat(159) + "@y" },
      { engine: "agy" },
      { kind: "mcp" },
      { name: "sample.local@local" },
      { kind: "hook", name: "sample" },
      { engine: "custom" },
      { operation: "enable" },
      { operation: true },
      { reviewId: undefined },
      { reviewId: "" },
      { reviewId: "A".repeat(32) },
      { workspaceId: ".." },
      { args: ["x"] },
      { url: "https://example.invalid" },
      { command: "echo" },
      { enabled: true },
    ]) {
      await expect(
        dispatchDevWorkbench("devWorkbench.extensionLifecycle", { ...base, ...change }, api),
      ).rejects.toThrow();
    }
    expect(api.extensionLifecycle).not.toHaveBeenCalled();
    await client.extensionLifecycle(workspaceId, "codex", "plugin", base.name, "install", null);
    await client.extensionLifecycle(workspaceId, "agy", "mcp", "sample-2", "remove", ticket);
    expect(api.extensionLifecycle).toHaveBeenNthCalledWith(
      1,
      workspaceId,
      "codex",
      "plugin",
      base.name,
      "install",
      null,
    );
    expect(api.extensionLifecycle).toHaveBeenNthCalledWith(
      2,
      workspaceId,
      "agy",
      "mcp",
      "sample-2",
      "remove",
      ticket,
    );
  });
  it("limits extension discovery to fixed engine and catalog choices", async () => {
    const api = service();
    const client = createDevWorkbenchClient(
      async (method, params) => (await dispatchDevWorkbench(method, params, api)) as never,
    );
    const workspaceId = "188000000000000303";
    await client.extensions(workspaceId, "agy", "mcp");
    expect(api.extensions).toHaveBeenCalledWith(workspaceId, "agy", "mcp");
    await client.extensions(workspaceId, "codex", "hook");
    expect(api.extensions).toHaveBeenCalledWith(workspaceId, "codex", "hook");
    await client.extensions(workspaceId, "agy", "hook");
    expect(api.extensions).toHaveBeenCalledWith(workspaceId, "agy", "hook");
    for (const extra of [
      { engine: "agy", kind: "hook", command: "private" },
      { engine: "agy", kind: "hook", includeLifecycle: true },
      { kind: "hook", trustedHash: "x" },
      { kind: "../install" },
      { engine: "custom" },
      { args: [] },
      { workspaceId: 0 },
      { env: "secret" },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.extensions",
          { workspaceId, engine: "codex", kind: "plugin", ...extra },
          api,
        ),
      ).rejects.toThrow();
    }
    expect(api.extensions).toHaveBeenCalledTimes(3);
  });
  it("rejects agy hook changes and lifecycle requests even for valid catalog identifiers", async () => {
    const api = service();
    const hook = {
      workspaceId: "188000000000000303",
      engine: "agy",
      kind: "hook",
      name: "preInvocation-" + "A".repeat(24),
      reviewId: null,
    };
    await expect(
      dispatchDevWorkbench("devWorkbench.changeExtension", { ...hook, enabled: true }, api),
    ).rejects.toThrow();
    for (const operation of ["install", "remove"])
      await expect(
        dispatchDevWorkbench("devWorkbench.extensionLifecycle", { ...hook, operation }, api),
      ).rejects.toThrow();
    expect(api.changeExtension).not.toHaveBeenCalled();
    expect(api.extensionLifecycle).not.toHaveBeenCalled();
  });
  it("keeps credentials and unreviewed payloads outside forge commands", async () => {
    const api = service();
    const client = createDevWorkbenchClient(
      async (method, params) => (await dispatchDevWorkbench(method, params, api)) as never,
    );
    const id = "188000000000000303";
    const target = "github:https://github.com/owner/app";
    await client.forge(id, { kind: "run", target, page: 1 });
    expect(api.forge).toHaveBeenCalledWith(id, { kind: "run", target, page: 1 });
    const run = {
      kind: "run",
      target,
      action: "confirm",
      ticket: "a".repeat(32),
      runId: "9007199254740993",
    } as const;
    for (const extra of [
      { token: "secret" },
      { runId: "1/x" },
      { ticket: "" },
      { title: "x" },
      { action: "preview" },
      { target: "github:https://a@b/owner/app" },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.writeForge",
          { workspaceId: id, command: { ...run, ...extra } },
          api,
        ),
      ).rejects.toThrow();
    }
    expect(api.writeForge).not.toHaveBeenCalled();
    await client.writeForge(id, run);
    expect(api.writeForge).toHaveBeenCalledWith(id, run);
  });

  it("binds knowledge to a reviewed model and rejects embedded content", async () => {
    const api = service();
    const client = createDevWorkbenchClient(
      async (method, params) => (await dispatchDevWorkbench(method, params, api)) as never,
    );
    const id = "188000000000000303";
    const entry = { kind: "memory", text: "a", title: "b", pinned: true } as const;
    await client.projectKnowledge(id, id, { action: "save", revision: 0, item: entry });
    await expect(
      client.projectKnowledge(id, id, {
        action: "save",
        revision: 0,
        item: { ...entry, title: "  " },
      }),
    ).rejects.toThrow();
    await expect(
      client.projectKnowledge(id, id, { action: "delete", revision: 0, id: "x" }),
    ).rejects.toThrow();
    const knowledge = {
      projectId: id,
      revision: 1,
      engine: "agy" as const,
      model: "test",
      ids: ["f".repeat(32)],
    };
    const turn = {
      native: true,
      prompt: "go",
      model: "test",
      clientRequestId: "a".repeat(32),
      knowledge,
    };
    for (const engine of ["opencode", "deepseek-harness", "cursor"] as const) {
      await client.createSession(id, { ...turn, engine, knowledge: { ...knowledge, engine } });
    }
    await client.createSession(id, { ...turn, engine: "agy" });
    await client.sendTurn(id, { ...turn, expectedSequence: 1 });
    await client.turnQueue(id, { action: "enqueue", revision: 0, turn });
    await expect(client.sendTurn(id, turn)).rejects.toThrow();
    await expect(client.createSession(id, { ...turn, engine: "codex" })).rejects.toThrow();
    for (const invalid of [
      { ...knowledge, model: "switched" },
      { ...knowledge, ids: [...knowledge.ids, ...knowledge.ids] },
      { ...knowledge, text: "private" },
    ])
      await expect(
        client.sendTurn(id, { ...turn, expectedSequence: 1, knowledge: invalid }),
      ).rejects.toThrow();
    expect(api.sendTurn).toHaveBeenCalledOnce();
  });
  it("keeps preview opt-in out of queued turns and rejects untrusted tool inputs", async () => {
    const api = service();
    const client = createDevWorkbenchClient(
      async (method, params) => (await dispatchDevWorkbench(method, params, api)) as never,
    );
    const sessionId = "188000000000000303",
      approvalId = "a".repeat(32);
    const input = {
      prompt: "demo",
      native: true,
      clientRequestId: approvalId,
      browserPreview: true,
    } as const;
    await client.createSession(sessionId, { ...input, engine: "agy" });
    await client.sendTurn(sessionId, { ...input, expectedSequence: 0 });
    expect(api.sendTurn).toHaveBeenCalledWith(sessionId, { ...input, expectedSequence: 0 });
    expect(api.createSession).toHaveBeenCalledWith(sessionId, { ...input, engine: "agy" });
    const custom = { ...input, engine: "custom", model: "A".repeat(64), mode: "plan" } as const;
    await client.createSession(sessionId, custom);
    expect(api.createSession).toHaveBeenCalledWith(sessionId, custom);
    await expect(
      client.createSession(sessionId, { ...custom, workspaceTools: true }),
    ).rejects.toThrow();
    await expect(
      client.sendTurn(sessionId, { ...input, expectedSequence: 2, workspaceTools: true }),
    ).rejects.toThrow();
    await expect(client.sendTurn(sessionId, input)).rejects.toThrow();
    await expect(
      client.createSession(sessionId, { ...input, engine: "codex", mode: "auto" }),
    ).rejects.toThrow();
    await expect(
      client.turnQueue(sessionId, { action: "enqueue", revision: 0, turn: input }),
    ).rejects.toThrow();
    const plan = {
      port: 5173,
      path: "/demo",
      screenshot: true,
      steps: [
        { kind: "upload" as const, target: "#file", value: "dGVzdA==", fileName: "demo.xlsx" },
      ],
      postPaths: ["/save"],
    };
    await client.liveBrowser(sessionId, approvalId, { kind: "start", plan });
    const click = { kind: "click", controlId: approvalId, sequence: 1, x: 0, y: 799 } as const;
    await client.liveBrowser(sessionId, approvalId, click);
    expect(api.liveBrowser).toHaveBeenCalledWith(sessionId, approvalId, click);
    await expect(
      client.liveBrowser(sessionId, approvalId, {
        kind: "start",
        plan: { ...plan, screenshot: false },
      }),
    ).rejects.toThrow();
    for (const override of [
      { x: 1280 },
      { y: -1 },
      { sequence: 0 },
      { sequence: 1.5 },
      { controlId: "" },
      { ticket: "secret" },
      { kind: "eval" },
      { text: "extra" },
    ])
      await expect(
        client.liveBrowser(sessionId, approvalId, { ...click, ...override } as typeof click),
      ).rejects.toThrow();
    expect(api.liveBrowser).toHaveBeenCalledTimes(2);
    await client.liveSessionBrowser(sessionId, sessionId, approvalId, click);
    expect(api.liveSessionBrowser).toHaveBeenCalledWith(sessionId, sessionId, approvalId, click);
    await expect(
      client.liveSessionBrowser(sessionId, sessionId, "invalid", click),
    ).rejects.toThrow();
    await expect(
      client.liveSessionBrowser(sessionId, sessionId, approvalId, { ...click, x: -1 }),
    ).rejects.toThrow();
    expect(api.liveSessionBrowser).toHaveBeenCalledOnce();
    await client.runBrowser(sessionId, approvalId, plan);
    expect(api.runBrowser).toHaveBeenCalledWith(sessionId, approvalId, plan);
    await expect(client.runBrowser(sessionId, "wrong", plan)).rejects.toThrow();
    await client.approveBrowser(sessionId, approvalId, plan);
    expect(api.approveBrowser).toHaveBeenCalledWith(sessionId, approvalId, plan);
    const download = { kind: "download", target: "#get" };
    for (const override of [
      { ticket: "test" },
      { path: "//invalid" },
      { port: 8082 },
      { postPaths: ["/save", "/save"] },
      { postPaths: ["/a/../b"] },
      { steps: [download, download] },
      { steps: [{ kind: "script", target: ".test" }] },
      { steps: [{ ...plan.steps[0], fileName: "../x" }] },
      { steps: [{ ...plan.steps[0], target: "body > input" }] },
    ]) {
      await expect(
        client.runBrowser(sessionId, approvalId, { ...plan, ...override } as typeof plan),
      ).rejects.toThrow();
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.approveBrowser",
          { sessionId, approvalId, plan: { ...plan, ...override } },
          api,
        ),
      ).rejects.toThrow();
    }
    expect(api.approveBrowser).toHaveBeenCalledOnce();
    expect(api.runBrowser).toHaveBeenCalledOnce();
  });
  it("forwards typed engines, projects, git worktree, sessions, approvals and stream calls", async () => {
    const capability = service();
    const listeners = new Set<(value: unknown) => void>();
    const client = createDevWorkbenchClient(
      async (method, params) => (await dispatchDevWorkbench(method, params, capability)) as never,
      (_event, listener) => {
        const wrapped = listener as (value: unknown) => void;
        listeners.add(wrapped);
        return () => listeners.delete(wrapped);
      },
    );

    const projectId = "188000000000000101";
    const workspaceId = "188000000000000202";
    const sessionId = "188000000000000303";

    await client.engines();
    expect(capability.engines).toHaveBeenCalledOnce();
    await client.engines({ refresh: true });
    expect(capability.engines).toHaveBeenLastCalledWith({ refresh: true });
    await expect(
      dispatchDevWorkbench("devWorkbench.engines", { refresh: "1" }, capability),
    ).rejects.toMatchObject({ status: 400 });
    await client.discoverEngine(workspaceId, "codex");
    expect(capability.discoverEngine).toHaveBeenCalledWith(workspaceId, "codex");
    await client.discoverEngine(workspaceId, "codex", { refresh: true });
    expect(capability.discoverEngine).toHaveBeenLastCalledWith(workspaceId, "codex", {
      refresh: true,
    });
    await expect(
      dispatchDevWorkbench(
        "devWorkbench.discoverEngine",
        { workspaceId, engine: "codex", refresh: "1" },
        capability,
      ),
    ).rejects.toMatchObject({ status: 400 });
    await expect(
      dispatchDevWorkbench(
        "devWorkbench.discoverEngine",
        { workspaceId, engine: "codex", cwd: "/tmp" },
        capability,
      ),
    ).rejects.toMatchObject({ status: 400 });
    await expect(
      dispatchDevWorkbench(
        "devWorkbench.discoverEngine",
        { workspaceId, engine: "other" },
        capability,
      ),
    ).rejects.toMatchObject({ status: 400 });

    await client.discoverEngine(workspaceId, "custom");
    expect(capability.discoverEngine).toHaveBeenCalledWith(workspaceId, "custom");
    const custom = {
      engine: "custom",
      native: true,
      mode: "plan",
      model: "A".repeat(64),
      initialPrompt: "Hello",
    } as const;
    await client.createSession(workspaceId, custom);
    expect(capability.createSession).toHaveBeenCalledWith(workspaceId, custom);
    const withTools = { ...custom, workspaceTools: true } as const;
    const sandbox = { ...withTools, mode: "sandbox" } as const;
    await client.createSession(workspaceId, sandbox);
    expect(capability.createSession).toHaveBeenCalledWith(workspaceId, sandbox);
    await client.createSession(workspaceId, withTools);
    expect(capability.createSession).toHaveBeenCalledWith(workspaceId, withTools);
    for (const patch of [
      { mode: "accept-edits" },
      { mode: "sandbox" },
      { workspaceTools: "read" },
      { workspaceTools: true, engine: "codex" },
      { mode: "auto" },
      { effort: "medium" },
      { native: false },
      { serviceTier: "fast" },
      { model: "auto" },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.createSession",
          { workspaceId, input: { ...custom, ...patch } },
          capability,
        ),
      ).rejects.toMatchObject({ status: 400 });
    }
    await expect(
      dispatchDevWorkbench(
        "devWorkbench.nativeHistory",
        { workspaceId, engine: "custom" },
        capability,
      ),
    ).rejects.toMatchObject({ status: 400 });
    await client.projects();
    await client.createProject({
      name: "Demo Repo",
      rootPath: "/srv/repos/demo",
      defaultEngine: "agy",
      defaultEffort: "high",
      defaultMode: "accept-edits",
      gitAuthMode: "local-ssh-key",
      gitSshKeyName: "id_ed25519_mistyberry",
      gitSecretReference: null,
    });
    expect(capability.createProject).toHaveBeenCalledOnce();

    await client.updateProject(projectId, {
      name: "Demo Repo v2",
      gitAuthMode: "secret-https-token",
      gitSecretReference: "secrets/git/github-pat",
      version: 1,
    });
    await client.deleteProject(projectId);

    const hash = "F".repeat(64);
    await client.createCheckpoint(workspaceId, "保存", ["src/一.ts"]);
    expect(capability.createCheckpoint).toHaveBeenCalledWith(workspaceId, "保存", ["src/一.ts"]);
    await client.restoreCheckpoint(workspaceId, projectId, hash, "disk");
    for (const paths of [[".."], ["src/../a"], ["/a"], [".git/a"], ["a", "a"], []]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.createCheckpoint",
          { workspaceId, label: "x", paths },
          capability,
        ),
      ).rejects.toMatchObject({ status: 400 });
    }
    for (const extra of [{ scope: "all" }, { path: "other" }, { revision: "x" }, { id: "" }]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.restoreCheckpoint",
          { workspaceId, id: projectId, revision: hash, scope: "index", ...extra },
          capability,
        ),
      ).rejects.toMatchObject({ status: 400 });
    }
    expect(capability.restoreCheckpoint).toHaveBeenCalledOnce();
    const preview = "A".repeat(64);
    await client.workspaceContainer(projectId, workspaceId, "/repo");
    await client.containerTerminal(projectId, workspaceId, "/repo", preview, 100, 25);
    expect(capability.workspaceContainer).toHaveBeenCalledWith(projectId, workspaceId, "/repo");
    expect(capability.containerTerminal).toHaveBeenCalledWith(
      projectId,
      workspaceId,
      "/repo",
      preview,
      100,
      25,
    );
    for (const extra of [
      { user: "root" },
      { containerId: "abc" },
      { shell: "bash" },
      { revision: "" },
      { host: "other" },
      { cols: 0 },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.containerTerminal",
          {
            projectId,
            workspaceId,
            expectedRoot: "/repo",
            revision: preview,
            cols: 100,
            rows: 25,
            ...extra,
          },
          capability,
        ),
      ).rejects.toMatchObject({ status: 400 });
    }
    expect(capability.containerTerminal).toHaveBeenCalledOnce();
    await client.workspaceTerminal(projectId, workspaceId, "/repo", 100, 25);
    expect(capability.workspaceTerminal).toHaveBeenCalledWith(
      projectId,
      workspaceId,
      "/repo",
      100,
      25,
    );
    for (const invalid of [
      { cwd: "/other" },
      { sudo: true },
      { targetKind: "remote" },
      { cols: 1 },
      { rows: 501 },
      { expectedRoot: "relative" },
      { workspaceId: "" },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.workspaceTerminal",
          { projectId, workspaceId, expectedRoot: "/repo", cols: 100, rows: 25, ...invalid },
          capability,
        ),
      ).rejects.toMatchObject({ status: 400 });
    }
    expect(capability.workspaceTerminal).toHaveBeenCalledOnce();
    await client.workspaces(projectId);
    await client.createWorkspace(projectId, { branchName: "feat/ui", name: "UI Worktree" });
    await client.deleteWorkspace(workspaceId);

    await client.gitStatus(workspaceId);
    await client.gitDiff(workspaceId, { path: "src/index.ts", staged: true });
    await client.gitStage(workspaceId, { paths: ["src/index.ts"] });
    await client.gitDiscard(workspaceId, { paths: ["src/temp.ts"], includeUntracked: true });
    await client.gitCommit(workspaceId, { message: "feat: initial commit" });

    await client.listSshKeys();
    await client.generateSshKey({ name: "mistyberry_deploy", comment: "hope@mistyberry" });
    expect(capability.generateSshKey).toHaveBeenCalledExactlyOnceWith({
      name: "mistyberry_deploy",
      comment: "hope@mistyberry",
    });

    await client.gitLog(workspaceId, 50);
    expect(capability.gitLog).toHaveBeenCalledExactlyOnceWith(workspaceId, 50);
    await client.gitCommitDetail(workspaceId, "fa2d73d");
    await client.gitBranches(workspaceId);
    await client.gitCheckout(workspaceId, { branch: "feat/ide", createNew: true });
    await client.gitRemotes(projectId);
    await client.gitSaveRemote(projectId, {
      name: "origin",
      url: "git@github.com:hope/mistyberry.git",
    });
    await client.gitRemoveRemote(projectId, "upstream");
    await client.testGitConnection(projectId, { remoteName: "origin" });
    await client.gitFetch(workspaceId, { remoteName: "origin", prune: true });
    await client.gitPull(workspaceId, { remoteName: "origin", rebase: true });
    await client.gitPush(workspaceId, { remoteName: "origin", setUpstream: true });
    await client.gitStashes(workspaceId);
    await client.gitStashPush(workspaceId, { message: "wip", includeUntracked: true });
    await client.gitStashApply(workspaceId, { index: 0, pop: true });
    await client.gitStashDrop(workspaceId, { index: 0 });

    await client.sessions(workspaceId);
    await client.createSession(workspaceId, {
      engine: "codex",
      effort: "xhigh",
      mode: "plan",
      initialPrompt: "Inspect architecture",
    });
    await client.sessionDetail(sessionId);
    const target = { path: "src/main.ts", kind: "file", startLine: 3, endLine: 6 } as const;
    const reference = { ...target, revision: "A".repeat(64) };
    await client.sourceCandidates(workspaceId, "main", true);
    await client.previewSource(workspaceId, target);
    expect(capability.sourceCandidates).toHaveBeenCalledWith(workspaceId, "main", true);
    expect(capability.previewSource).toHaveBeenCalledWith(workspaceId, target);
    await client.sendTurn(sessionId, { native: true, prompt: "review", references: [reference] });
    expect(capability.sendTurn).toHaveBeenCalledWith(sessionId, {
      native: true,
      prompt: "review",
      references: [reference],
    });
    await client.organizeSession(sessionId, { revision: 0, field: "title", value: " 研发记录 " });
    expect(capability.organizeSession).toHaveBeenCalledWith(sessionId, {
      revision: 0,
      field: "title",
      value: "研发记录",
    });
    await client.searchMessages(workspaceId, " 提交记录 ", sessionId);
    expect(capability.searchMessages).toHaveBeenCalledWith(workspaceId, "提交记录", sessionId);
    await client.sendTurn(sessionId, { prompt: "Implement unit tests" });
    const actionId = "b".repeat(32);
    const turnId = "188000000000000404";
    await client.answerInput(sessionId, actionId, [["A", "B"], ["  keep  "]]);
    expect(capability.answerInput).toHaveBeenCalledWith(sessionId, actionId, [
      ["A", "B"],
      ["  keep  "],
    ]);
    const queue = {
      action: "enqueue",
      revision: 2,
      turn: { prompt: "Next", clientRequestId: actionId, native: true },
    } as const;
    const source = { externalId: "cli-1", cursor: "page_2" };
    await client.nativeHistory(workspaceId, "agy", "page_2");
    await client.previewHistory(workspaceId, "agy", source);
    const branch = {
      ...source,
      action: "fork",
      revision: "B".repeat(64),
      clientRequestId: actionId,
      throughTurnId: "turn-1",
    } as const;
    await client.connectHistory(workspaceId, "codex", branch);
    await client.compactSession(sessionId, actionId, 8);
    expect(capability.nativeHistory).toHaveBeenCalledWith(workspaceId, "agy", "page_2");
    expect(capability.previewHistory).toHaveBeenCalledWith(workspaceId, "agy", source);
    expect(capability.connectHistory).toHaveBeenCalledWith(workspaceId, "codex", branch);
    expect(capability.compactSession).toHaveBeenCalledWith(sessionId, actionId, 8);
    const goal = {
      action: "save" as const,
      revision: 0,
      objective: "检查",
      criterion: "无错误",
      maxTurns: 3,
      minutes: 15,
    };
    const member = { workspaceId, sessionId, engine: "codex" as const };
    const teamCommand = {
      action: "save" as const,
      revision: 0,
      custom: false,
      members: [member],
      maxTurns: 3,
    };
    await client.projectTeam(workspaceId, teamCommand);
    expect(capability.projectTeam).toHaveBeenCalledWith(workspaceId, teamCommand);
    const merge = {
      action: "preview",
      revision: 3,
      custom: false,
      sourceWorkspaceId: workspaceId,
      targetWorkspaceId: sessionId,
    } as const;
    await client.mergeTeam(workspaceId, merge);
    expect(capability.mergeTeam).toHaveBeenCalledWith(workspaceId, merge);
    const confirm = { ...merge, action: "merge", ticket: "77" } as const;
    await client.mergeTeam(workspaceId, confirm);
    expect(capability.mergeTeam).toHaveBeenCalledWith(workspaceId, confirm);
    for (const bad of [
      { ...merge, targetWorkspaceId: workspaceId },
      { ...merge, ticket: "77" },
      { ...merge, action: "merge" },
      { ...merge, revision: 0 },
      { ...confirm, branch: "main" },
      { ...confirm, ticket: "../bad" },
    ]) {
      await expect(client.mergeTeam(workspaceId, bad as never)).rejects.toThrow();
    }
    for (const members of [
      [member, member],
      [{ ...member, after: sessionId }],
      [{ ...member, prompt: "bad" }],
      [],
    ]) {
      await expect(client.projectTeam(workspaceId, { ...teamCommand, members })).rejects.toThrow();
    }
    await expect(client.advanceGoal(sessionId, actionId, 2, 47, true, 0)).rejects.toThrow();
    await client.advanceGoal(sessionId, actionId, 2, 47, true, 7);
    expect(capability.advanceGoal).toHaveBeenCalledWith(sessionId, actionId, 2, 47, true, 7);
    await client.advanceGoal(sessionId, actionId, 2, 47, false, 7);
    expect(capability.advanceGoal).toHaveBeenCalledWith(sessionId, actionId, 2, 47, false, 7);
    const taskQuery = {
      scope: "active" as const,
      page: 1,
      pageSize: 20,
      goals: true,
      custom: false,
    };
    await client.taskCenter(taskQuery);
    expect(capability.taskCenter).toHaveBeenCalledWith(taskQuery);
    await expect(client.taskCenter({ ...taskQuery, page: 0 })).rejects.toThrow();
    await expect(
      client.taskCenter({ ...taskQuery, scope: "complete", goals: false }),
    ).rejects.toThrow();
    const noticeQuery = { ...taskQuery, scope: "notice" as const, noticeEventId: sessionId };
    await client.taskCenter(noticeQuery);
    expect(capability.taskCenter).toHaveBeenLastCalledWith(noticeQuery);
    await expect(client.taskCenter({ ...taskQuery, scope: "notice" })).rejects.toThrow();
    await expect(client.taskCenter({ ...taskQuery, noticeEventId: sessionId })).rejects.toThrow();
    await expect(
      client.taskCenter({ ...noticeQuery, noticeEventId: "../../bad" }),
    ).rejects.toThrow();
    expect(capability.taskCenter).toHaveBeenCalledTimes(2);
    const plan = {
      action: "schedule" as const,
      revision: 1,
      expectedSequence: 0,
      delaySeconds: 30,
    };
    await client.sessionGoal(sessionId, plan);
    expect(capability.sessionGoal).toHaveBeenLastCalledWith(sessionId, plan);
    const offline = { ...plan, offline: true };
    await client.sessionGoal(sessionId, offline);
    expect(capability.sessionGoal).toHaveBeenLastCalledWith(sessionId, offline);
    await expect(
      client.sessionGoal(sessionId, { ...offline, offline: "true" } as never),
    ).rejects.toThrow();
    await expect(
      client.sessionGoal(sessionId, { ...goal, offline: true } as never),
    ).rejects.toThrow();

    for (const bad of [
      { revision: 0 },
      { expectedSequence: -1 },
      { delaySeconds: 9 },
      { delaySeconds: 604801 },
      { delaySeconds: 1.2 },
    ]) {
      await expect(client.sessionGoal(sessionId, { ...plan, ...bad })).rejects.toThrow();
    }
    await client.sessionGoal(sessionId, goal);
    expect(capability.sessionGoal).toHaveBeenCalledWith(sessionId, goal);
    await client.advanceGoal(sessionId, actionId, 2, 47, true);
    expect(capability.advanceGoal).toHaveBeenCalledWith(sessionId, actionId, 2, 47, true);
    await client.turnQueue(sessionId, queue);
    expect(capability.turnQueue).toHaveBeenCalledWith(sessionId, queue);
    await client.dispatchQueuedTurn(sessionId, actionId, 3, 47);
    expect(capability.dispatchQueuedTurn).toHaveBeenCalledWith(sessionId, actionId, 3, 47);
    await client.steerTurn(sessionId, turnId, actionId, "focus tests");
    expect(capability.steerTurn).toHaveBeenCalledWith(sessionId, turnId, actionId, "focus tests");
    await client.interruptSession(sessionId);
    await client.createSession(workspaceId, { ...withTools, mode: "accept-edits" });
    await client.previewTask(sessionId, "a".repeat(32));
    expect(capability.previewTask).toHaveBeenCalledWith(sessionId, "a".repeat(32));
    const review = { revision: "F".repeat(64), shareOutput: false };
    await client.approveAction(sessionId, "a".repeat(32), true, undefined, undefined, review);
    expect(capability.approveAction).toHaveBeenCalledWith(
      sessionId,
      "a".repeat(32),
      true,
      undefined,
      undefined,
      review,
    );
    await client.previewEdit(sessionId, "a".repeat(32));
    expect(capability.previewEdit).toHaveBeenCalledWith(sessionId, "a".repeat(32));
    await client.approveAction(sessionId, "a".repeat(32), true, undefined, "B".repeat(64));
    expect(capability.approveAction).toHaveBeenCalledWith(
      sessionId,
      "a".repeat(32),
      true,
      undefined,
      "B".repeat(64),
    );
    vi.mocked(capability.approveAction).mockClear();
    await client.approveAction(sessionId, "approval-42", true);
    expect(capability.approveAction).toHaveBeenCalledExactlyOnceWith(
      sessionId,
      "approval-42",
      true,
    );

    await client.sessionEvents(sessionId, 10);
    expect(capability.sessionEvents).toHaveBeenCalledExactlyOnceWith(sessionId, 10);

    await client.streamSession(sessionId, 0, "stream-1");
    await client.stopSessionStream("stream-1");

    const received: unknown[] = [];
    const unsubscribe = client.onSessionStream((ev) => received.push(ev));
    listeners.forEach((fn) => fn({ streamId: "stream-1", sessionId, type: "done" }));
    expect(received).toHaveLength(1);
    unsubscribe();
  });

  it("passes a stable turn identity and the last sequence to the session bridge", async () => {
    const capability = service();
    const id = "188000000000000101";
    const clientRequestId = "a".repeat(32);
    const initial = { initialPrompt: "hello", clientRequestId };
    const input = { prompt: "continue", clientRequestId, expectedSequence: 12 };
    await dispatchDevWorkbench(
      "devWorkbench.createSession",
      { workspaceId: id, input: initial },
      capability,
    );
    await dispatchDevWorkbench("devWorkbench.sendTurn", { sessionId: id, input }, capability);
    expect(capability.createSession).toHaveBeenCalledWith(id, initial);
    expect(capability.sendTurn).toHaveBeenCalledWith(id, input);
  });

  it("rejects malformed interactive replies without submitting them", async () => {
    const capability = service();
    const sessionId = "188000000000000101";
    const inputId = "a".repeat(32);
    for (const answers of [
      null,
      {},
      [null],
      ["a"],
      [[]],
      [[" "]],
      [["a", "a"]],
      [["a".repeat(4097)]],
      Array(17).fill(["x"]),
      Array(5).fill(["a".repeat(4096)]),
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.answerInput",
          { sessionId, inputId, answers },
          capability,
        ),
      ).rejects.toMatchObject({ status: 400 });
    }
    await expect(
      dispatchDevWorkbench(
        "devWorkbench.answerInput",
        { sessionId, inputId, answers: [], approved: true },
        capability,
      ),
    ).rejects.toMatchObject({ status: 400 });
    await expect(
      dispatchDevWorkbench(
        "devWorkbench.steerTurn",
        { sessionId, turnId: "bad", clientRequestId: inputId, prompt: "ok" },
        capability,
      ),
    ).rejects.toMatchObject({ status: 400 });
    expect(capability.answerInput).not.toHaveBeenCalled();
    expect(capability.steerTurn).not.toHaveBeenCalled();
    for (const command of [
      { action: "snapshot", prompt: "extra" },
      { action: "enqueue", revision: 0, turn: { prompt: "test" } },
      { action: "resume", revision: 1 },
      { action: "cancel", revision: 1, clientRequestId: "bad" },
      { action: "up", revision: -1, clientRequestId: inputId },
    ]) {
      await expect(
        dispatchDevWorkbench("devWorkbench.turnQueue", { sessionId, command }, capability),
      ).rejects.toMatchObject({ status: 400 });
    }
    await expect(
      dispatchDevWorkbench(
        "devWorkbench.dispatchQueuedTurn",
        {
          sessionId,
          clientRequestId: inputId,
          queueRevision: 1,
          expectedSequence: 1,
          prompt: "extra",
        },
        capability,
      ),
    ).rejects.toMatchObject({ status: 400 });
    expect(capability.turnQueue).not.toHaveBeenCalled();
    expect(capability.dispatchQueuedTurn).not.toHaveBeenCalled();
    await dispatchDevWorkbench(
      "devWorkbench.answerInput",
      { sessionId, inputId, answers: [] },
      capability,
    );
    expect(capability.answerInput).toHaveBeenCalledWith(sessionId, inputId, []);
  });

  it("requires a single typed session edit and a workspace-scoped search cursor", async () => {
    const capability = service();
    const id = "188000000000000313";
    for (const change of [
      { field: "favorite", value: 1, revision: 0 },
      { field: "title", value: " ", revision: 0 },
      { field: "archived", value: true, revision: -1 },
      { field: "ownerAccountId", value: "2", revision: 0 },
      { field: "title", value: "x", revision: 1, archived: true },
    ]) {
      await expect(
        dispatchDevWorkbench("devWorkbench.organizeSession", { sessionId: id, change }, capability),
      ).rejects.toMatchObject({ status: 400 });
    }
    for (const query of [
      { query: " " },
      { query: "a".repeat(121) },
      { query: "a", beforeSessionId: "../bad" },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.searchMessages",
          { workspaceId: id, ...query },
          capability,
        ),
      ).rejects.toMatchObject({ status: 400 });
    }
    expect(capability.organizeSession).not.toHaveBeenCalled();
    expect(capability.searchMessages).not.toHaveBeenCalled();
  });

  it("restricts workspace exports to relative files and reviewed versions", async () => {
    const capability = service(),
      workspaceId = "188000000000000313",
      path = "输出/report.pdf",
      sha256 = "E".repeat(64);
    await dispatchDevWorkbench(
      "devWorkbench.inspectWorkspaceFile",
      { workspaceId, path, openRevision: sha256 },
      capability,
    );
    expect(capability.inspectWorkspaceFile).toHaveBeenCalledWith(workspaceId, path, sha256);
    const input = { workspaceId, path, index: 1, sha256 };
    await dispatchDevWorkbench("devWorkbench.downloadWorkspacePart", input, capability);
    expect(capability.downloadWorkspacePart).toHaveBeenCalledWith(workspaceId, path, 1, sha256);
    for (const edit of [
      { path: "/tmp/a" },
      { path: "a/../b" },
      { path: ".git/config" },
      { index: 128 },
      { sha256: "0" },
      { target: "host-terminal" },
    ])
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.downloadWorkspacePart",
          { ...input, ...edit },
          capability,
        ),
      ).rejects.toMatchObject({ status: 400 });
  });
  it("keeps only document coordinates in reviewed inputs", async () => {
    const capability = service(),
      workspaceId = "188000000000000313",
      attachmentId = "188000000000000314";
    await dispatchDevWorkbench(
      "devWorkbench.inspectAttachment",
      { workspaceId, attachmentId },
      capability,
    );
    expect(capability.inspectAttachment).toHaveBeenCalledWith(workspaceId, attachmentId);
    const target = { attachmentId, kind: "sheet", section: "Sheet 1", cells: "A2:AA10" };
    for (const value of [
      target,
      { attachmentId, kind: "archive", section: "src/代码.ts" },
      { attachmentId, kind: "word" },
      { attachmentId, kind: "pdf", startLine: 1, endLine: 2 },
    ]) {
      await dispatchDevWorkbench(
        "devWorkbench.previewAttachment",
        { workspaceId, target: value },
        capability,
      );
      expect(capability.previewAttachment).toHaveBeenLastCalledWith(workspaceId, value);
    }
    for (const edit of [
      { cells: "A0" },
      { cells: "B1,A9" },
      { section: "" },
      { startLine: 1 },
      { content: "x" },
      { kind: "word" },
      { kind: "pdf" },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.previewAttachment",
          { workspaceId, target: { ...target, ...edit } },
          capability,
        ),
      ).rejects.toMatchObject({ status: 400 });
    }
    const input = {
      native: true,
      prompt: "test",
      attachments: [{ ...target, revision: "A".repeat(64) }],
    };
    await dispatchDevWorkbench("devWorkbench.createSession", { workspaceId, input }, capability);
    expect(capability.createSession).toHaveBeenCalledWith(workspaceId, input);
  });
  it("validates transfer receipts and reviewed attachments", async () => {
    const capability = service(),
      workspaceId = "188000000000000313",
      attachmentId = "188000000000000314";
    const part = { workspaceId, attachmentId, index: 0, content: "AQ==" };
    await dispatchDevWorkbench("devWorkbench.uploadAttachmentPart", part, capability);
    expect(capability.uploadAttachmentPart).toHaveBeenCalledWith(
      workspaceId,
      attachmentId,
      0,
      "AQ==",
    );
    for (const value of [
      { index: 128 },
      { content: "a".repeat(349532) },
      { content: "!" },
      { extra: true },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.uploadAttachmentPart",
          { ...part, ...value },
          capability,
        ),
      ).rejects.toMatchObject({ status: 400 });
    }
    const ref = { attachmentId, kind: "image", revision: "A".repeat(64) };
    const input = { native: true, prompt: "image", attachments: [ref] };
    await dispatchDevWorkbench("devWorkbench.createSession", { workspaceId, input }, capability);
    expect(capability.createSession).toHaveBeenCalledWith(workspaceId, input);
    for (const value of [
      { native: false },
      { attachments: [{ ...ref, content: "abc" }] },
      { attachments: [{ ...ref, startLine: 1, endLine: 3 }] },
      { attachments: Array(5).fill(ref) },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.createSession",
          { workspaceId, input: { ...input, ...value } },
          capability,
        ),
      ).rejects.toMatchObject({ status: 400 });
    }
  });
  it("accepts only review-bound account shares with a known direction and expiry", async () => {
    const capability = service(),
      recipientAccountId = "188000000000000313",
      sessionId = "188000000000000314";
    const reference = {
      sessionId,
      startSequence: 1,
      endSequence: 2,
      offset: 1,
      length: 4,
      revision: "A".repeat(64),
    };
    const input = { requestId: "f".repeat(32), minutes: 15, recipientAccountId, reference };
    await dispatchDevWorkbench("devWorkbench.createShare", { input }, capability);
    expect(capability.createShare).toHaveBeenCalledWith(input);
    for (const patch of [
      { minutes: 0 },
      { minutes: 16 },
      { requestId: "x" },
      { recipientAccountId: "" },
      { content: "raw" },
      { reference: { ...reference, content: "inject" } },
      { reference: { ...reference, revision: undefined } },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.createShare",
          { input: { ...input, ...patch } },
          capability,
        ),
      ).rejects.toMatchObject({ status: 400 });
    }
    expect(capability.createShare).toHaveBeenCalledTimes(1);
    await dispatchDevWorkbench(
      "devWorkbench.listShares",
      { direction: "received", beforeShareId: sessionId },
      capability,
    );
    expect(capability.listShares).toHaveBeenCalledWith("received", sessionId);
    await dispatchDevWorkbench(
      "devWorkbench.viewShare",
      { direction: "sent", shareId: sessionId },
      capability,
    );
    expect(capability.viewShare).toHaveBeenCalledWith("sent", sessionId);
    await dispatchDevWorkbench("devWorkbench.revokeShare", { shareId: sessionId }, capability);
    expect(capability.revokeShare).toHaveBeenCalledWith(sessionId);
    await expect(
      dispatchDevWorkbench(
        "devWorkbench.viewShare",
        { direction: "all", shareId: sessionId },
        capability,
      ),
    ).rejects.toMatchObject({ status: 400 });
    await expect(
      dispatchDevWorkbench(
        "devWorkbench.revokeShare",
        { shareId: sessionId, recipientAccountId },
        capability,
      ),
    ).rejects.toMatchObject({ status: 400 });
  });
  it("requires reviewed native quotes and never forwards message bodies", async () => {
    const capability = service(),
      workspaceId = "188000000000000313",
      sessionId = "188000000000000314";
    const target = { sessionId, startSequence: 2, endSequence: 4, offset: 1, length: 3 };
    const quote = { ...target, revision: "A".repeat(64) };
    await dispatchDevWorkbench("devWorkbench.previewQuote", { workspaceId, target }, capability);
    expect(capability.previewQuote).toHaveBeenCalledWith(workspaceId, target);
    const input = { native: true, prompt: "test", quotes: [quote] };
    await dispatchDevWorkbench("devWorkbench.sendTurn", { sessionId, input }, capability);
    expect(capability.sendTurn).toHaveBeenCalledWith(sessionId, input);
    for (const invalid of [
      { ...input, native: false },
      { ...input, quotes: [target] },
      { ...input, quotes: [{ ...quote, content: "inject" }] },
      { ...input, quotes: [{ ...quote, endSequence: 1 }] },
      { ...input, quotes: Array(5).fill(quote) },
    ]) {
      await expect(
        dispatchDevWorkbench("devWorkbench.sendTurn", { sessionId, input: invalid }, capability),
      ).rejects.toMatchObject({ status: 400 });
    }
  });
  it("binds references to reviewed paths and native prompts only", async () => {
    const capability = service();
    const workspaceId = "188000000000000313";
    const base = { kind: "file", path: "README.md", revision: "A".repeat(64) };
    for (const ref of [
      { ...base, path: "../config" },
      { ...base, path: "/etc/passwd" },
      { ...base, path: ".git/config" },
      { ...base, startLine: 3, endLine: 1 },
      { ...base, content: "fake" },
      { ...base, revision: "x" },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.createSession",
          { workspaceId, input: { native: true, initialPrompt: "test", references: [ref] } },
          capability,
        ),
      ).rejects.toMatchObject({ status: 400 });
    }
    await expect(
      dispatchDevWorkbench(
        "devWorkbench.sendTurn",
        { sessionId: workspaceId, input: { native: false, prompt: "test", references: [base] } },
        capability,
      ),
    ).rejects.toMatchObject({ status: 400 });
    await expect(
      dispatchDevWorkbench(
        "devWorkbench.turnQueue",
        {
          sessionId: workspaceId,
          command: {
            action: "enqueue",
            revision: 0,
            turn: {
              native: true,
              prompt: "test",
              clientRequestId: "a".repeat(32),
              references: Array(9).fill(base),
            },
          },
        },
        capability,
      ),
    ).rejects.toMatchObject({ status: 400 });
    expect(capability.createSession).not.toHaveBeenCalled();
  });
  it("limits native history inputs to opaque ids, reviewed revisions and supported branch points", async () => {
    const capability = service();
    const workspaceId = "188000000000000313";
    const base = {
      action: "import",
      externalId: "native-1",
      revision: "A".repeat(64),
      clientRequestId: "a".repeat(32),
    };
    for (const input of [
      { ...base, cwd: "/tmp" },
      { ...base, externalId: "../foreign" },
      { ...base, revision: "stale" },
      { ...base, throughTurnId: "turn" },
      { ...base, action: "fork", throughTurnId: "turn" },
    ]) {
      await expect(
        dispatchDevWorkbench(
          "devWorkbench.connectHistory",
          { workspaceId, engine: "agy", input },
          capability,
        ),
      ).rejects.toMatchObject({ status: 400 });
    }
    await expect(
      dispatchDevWorkbench(
        "devWorkbench.compactSession",
        {
          sessionId: workspaceId,
          expectedSequence: 1,
          clientRequestId: base.clientRequestId,
          prompt: "extra",
        },
        capability,
      ),
    ).rejects.toMatchObject({ status: 400 });
    expect(capability.connectHistory).not.toHaveBeenCalled();
    expect(capability.compactSession).not.toHaveBeenCalled();
  });

  it("rejects relative project paths, git path traversal, invalid branches and unknown engines", async () => {
    const capability = service();
    const validId = "188000000000000101";
    for (const [method, params] of [
      ["devWorkbench.createProject", { input: { name: "Bad", rootPath: "relative/path" } }],
      [
        "devWorkbench.createProject",
        { input: { name: "Bad", rootPath: "/srv/demo", defaultEngine: "unknown" } },
      ],
      [
        "devWorkbench.createWorkspace",
        { projectId: validId, input: { branchName: "--upload-pack=evil" } },
      ],
      [
        "devWorkbench.createWorkspace",
        { projectId: validId, input: { branchName: "feat/..escape" } },
      ],
      ["devWorkbench.gitDiff", { workspaceId: validId, query: { path: "../outside.txt" } }],
      ["devWorkbench.gitStage", { workspaceId: validId, input: {} }],
      ["devWorkbench.sendTurn", { sessionId: validId, input: { prompt: "   " } }],
      [
        "devWorkbench.createSession",
        { workspaceId: validId, input: { clientRequestId: "a".repeat(32) } },
      ],
      [
        "devWorkbench.sendTurn",
        { sessionId: validId, input: { prompt: "go", clientRequestId: "x" } },
      ],
      [
        "devWorkbench.sendTurn",
        { sessionId: validId, input: { prompt: "go", expectedSequence: -1 } },
      ],
      [
        "devWorkbench.sendTurn",
        { sessionId: validId, input: { prompt: "go", expectedSequence: 1.5 } },
      ],
      ["devWorkbench.sendTurn", { sessionId: validId, input: { prompt: "x".repeat(64001) } }],
      ["devWorkbench.previewTask", { sessionId: validId, approvalId: "bad" }],
      [
        "devWorkbench.approveAction",
        {
          sessionId: validId,
          approvalId: "a".repeat(32),
          approved: true,
          task: { revision: "F".repeat(64), shareOutput: "yes" },
        },
      ],
      [
        "devWorkbench.approveAction",
        {
          sessionId: validId,
          approvalId: "a".repeat(32),
          approved: false,
          task: { revision: "F".repeat(64), shareOutput: false },
        },
      ],
      ["devWorkbench.previewEdit", { sessionId: validId, approvalId: "no" }],
      [
        "devWorkbench.approveAction",
        { sessionId: validId, approvalId: "a".repeat(32), approved: true, editRevision: "bad" },
      ],
      ["devWorkbench.approveAction", { sessionId: validId, approvalId: "bad id", approved: true }],
      [
        "devWorkbench.createProject",
        {
          input: {
            name: "Bad",
            rootPath: "/srv/demo",
            gitAuthMode: "local-ssh-key",
            gitSshKeyName: "../id_rsa",
          },
        },
      ],
      ["devWorkbench.generateSshKey", { input: { name: "../evil_key" } }],
      [
        "devWorkbench.gitSaveRemote",
        { projectId: validId, input: { name: "-oProxyCommand", url: "https://example.com/a.git" } },
      ],
      [
        "devWorkbench.gitSaveRemote",
        { projectId: validId, input: { name: "origin", url: "--upload-pack=evil" } },
      ],
      ["devWorkbench.gitCommitDetail", { workspaceId: validId, commitHash: "../HEAD" }],
      [
        "devWorkbench.gitPush",
        { workspaceId: validId, input: { remoteName: "origin", force: true } },
      ],
    ] as const) {
      await expect(dispatchDevWorkbench(method as never, params, capability)).rejects.toMatchObject(
        {
          code: "INVALID_ARGUMENT",
          status: 400,
        },
      );
    }
    for (const fn of Object.values(capability)) expect(fn).not.toHaveBeenCalled();
  });

  it("fails closed when devWorkbench capability is not bound", async () => {
    await expect(dispatchDevWorkbench("devWorkbench.engines", {}, undefined)).rejects.toMatchObject(
      {
        code: "FORBIDDEN",
        status: 403,
      },
    );
  });

  it("validates stateless git commit message drafting requests", async () => {
    const capability = service();
    const workspaceId = "257324193587204001";
    await dispatchDevWorkbench(
      "devWorkbench.draftGitCommitMessage",
      {
        workspaceId,
        input: { engine: "agy", model: "gemini-2.5-pro", prompt: "请使用中文草拟提交说明" },
      },
      capability,
    );
    expect(capability.draftGitCommitMessage).toHaveBeenCalledWith(workspaceId, {
      engine: "agy",
      model: "gemini-2.5-pro",
      prompt: "请使用中文草拟提交说明",
    });
    await expect(
      dispatchDevWorkbench(
        "devWorkbench.draftGitCommitMessage",
        { workspaceId, input: { engine: "shell", model: "m", prompt: "p" } },
        capability,
      ),
    ).rejects.toMatchObject({ status: 400 });
  });
});
