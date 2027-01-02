import type { DesktopDevSessionStreamEvent } from "@desktop/contracts";
import type { AppManifest } from "@desktop/core";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type * as AuthApi from "../auth/api";
import { request, requestStream } from "../auth/api";
import { canUseDevWorkbench, createDevWorkbenchBridge, devWorkbenchMediaPolicy } from "./bridge";
import { parseDevGoal, parseExtensions } from "./json";

vi.mock("../auth/api", async (importOriginal) => ({
  ...(await importOriginal<typeof AuthApi>()),
  request: vi.fn(),
  requestStream: vi.fn(),
}));

it("保留服务端单轮离线授权并拒绝缺少预约时间的回应", () => {
  const scheduledFor = "2026-12-22T02:03:04Z";
  const plan = {
    sessionId: "1",
    revision: 2,
    latestSequence: 0,
    objective: "检查",
    criterion: "结果",
    maxTurns: 2,
    minutes: 30,
    usedTurns: 0,
    deadline: null,
    status: "scheduled",
    scheduledFor,
  };
  expect(parseDevGoal(plan, "1").offline).toBeUndefined();
  expect(parseDevGoal({ ...plan, offline: true }, "1").offline).toBe(true);
  expect(() => parseDevGoal({ ...plan, offline: "true" }, "1")).toThrow();
  expect(() =>
    parseDevGoal({ ...plan, status: "ready", scheduledFor: null, offline: true }, "1"),
  ).toThrow();
});
const readProject = "dev.project/read";
const manageProject = "dev.project/manage";
const executeSession = "dev.session/execute";
const approveSession = "dev.session/approve";

const app: AppManifest = {
  id: "dev-workbench",
  name: "AI 研发工作台",
  description: "接入 agy 与 codex 的多工作树研发工作台",
  icon: "Code2",
  version: "1.0.0",
  entryUrl: "http://10.99.0.5:8081/packages/dev-workbench/1.0.0/index.html",
  protocolVersion: 1,
  permissions: [readProject],
  optionalPermissions: [manageProject, "dev.session/read", executeSession, approveSession],
  devWorkbench: true,
  defaultSize: { width: 1360, height: 840 },
  minSize: { width: 960, height: 600 },
};

beforeEach(() => vi.resetAllMocks());

describe("devWorkbench shell bridge", () => {
  it("delegates local capture to the matching workbench origin only with all current grants", () => {
    const media = "dev.session/media";
    const active = { ...app, optionalPermissions: [...app.optionalPermissions!, media] };
    const granted = [readProject, executeSession, "dev.session/read", media];
    const none = "microphone 'none'; on-device-speech-recognition 'none'";
    expect(devWorkbenchMediaPolicy(active, active, granted)).toBe(
      "microphone 'src'; on-device-speech-recognition 'src'",
    );
    for (const value of granted)
      expect(
        devWorkbenchMediaPolicy(
          active,
          active,
          granted.filter((row) => row !== value),
        ),
      ).toBe(none);
    expect(devWorkbenchMediaPolicy(active, app, granted)).toBe(none);
    expect(devWorkbenchMediaPolicy(app, active, granted)).toBe(none);
    expect(devWorkbenchMediaPolicy(active, undefined, granted)).toBe(none);
    expect(
      devWorkbenchMediaPolicy(active, { ...active, entryUrl: "https://example.org/new/" }, granted),
    ).toBe(none);
    expect(devWorkbenchMediaPolicy(active, { ...active, devWorkbench: false }, granted)).toBe(none);
    expect(
      devWorkbenchMediaPolicy({ ...active, id: "code-studio" }, active, granted),
    ).toBeUndefined();
  });
  it("isolates incoming shares from session access and checks grants again after delivery", async () => {
    const permissions = new Set(["dev.share/read"]);
    const bridge = createDevWorkbenchBridge({
      active: () => true,
      can: (p) => permissions.has(p),
      signal: new AbortController().signal,
    });
    const shareId = "188000000000000313",
      recipientAccountId = "188000000000000314";
    const item = {
      shareId,
      ownerAccountId: "188000000000000315",
      recipientAccountId,
      expiresAt: "2031-06-15T00:00:00.0000000+00:00",
    };
    const excerpt = { ...item, content: "<only this>" };
    const reference = {
      sessionId: "188000000000000316",
      startSequence: 1,
      endSequence: 2,
      offset: 1,
      length: 11,
      revision: "A".repeat(64),
    };
    const input = {
      requestId: "f".repeat(32),
      minutes: 15 as const,
      recipientAccountId,
      reference,
    };
    const base = "/api/dev-agent/shares";
    let revoke = false;
    let leaking = false;
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(init?.method).toBe("POST");
      if (path === base) {
        expect(JSON.parse(String(init?.body))).toEqual(input);
        if (revoke) permissions.delete(executeSession);
        return parse!(JSON.stringify(item));
      }
      if (path === base + "/received" || path === base + "/sent") {
        expect(JSON.parse(String(init?.body))).toEqual({});
        return parse!(JSON.stringify({ items: [leaking ? excerpt : item], beforeShareId: null }));
      }
      if (path === base + "/" + shareId + "/revoke") return parse!(JSON.stringify(item));
      if (revoke) permissions.delete("dev.share/read");
      return parse!(JSON.stringify(excerpt));
    });
    expect((await bridge.listShares("received")).items).toEqual([item]);
    leaking = true;
    await expect(bridge.listShares("received")).rejects.toThrow();
    leaking = false;
    await expect(bridge.viewShare("received", item.ownerAccountId)).rejects.toThrow();
    expect(await bridge.viewShare("received", shareId)).toEqual(excerpt);
    await expect(bridge.revokeShare(shareId)).rejects.toMatchObject({ status: 403 });
    revoke = true;
    await expect(bridge.viewShare("received", shareId)).rejects.toMatchObject({ status: 403 });
    revoke = false;
    permissions.add("dev.share/manage");
    expect((await bridge.listShares("sent")).items).toEqual([item]);
    expect(await bridge.revokeShare(shareId)).toEqual(item);
    await expect(bridge.viewShare("sent", shareId)).rejects.toMatchObject({ status: 403 });
    permissions.add("dev.session/read");
    expect(await bridge.viewShare("sent", shareId)).toEqual(excerpt);
    await expect(bridge.createShare(input)).rejects.toMatchObject({ status: 403 });
    permissions.add(executeSession);
    expect(await bridge.createShare(input)).toEqual(item);
    revoke = true;
    await expect(bridge.createShare(input)).rejects.toMatchObject({ status: 403 });
  });
  it("checks notice targets and permissions before returning a session", async () => {
    const perms = new Set([readProject, executeSession, "dev.session/read"]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const query = {
      scope: "notice" as const,
      goals: false,
      custom: false,
      noticeEventId: "188000000000000303",
      page: 1,
      pageSize: 1,
    };
    const row = {
      sessionId: "188000000000000304",
      workspaceId: "188000000000000305",
      projectId: "188000000000000306",
      projectName: "",
      workspaceName: "",
      title: "",
      engine: "codex",
      status: "completed",
      queued: 0,
      paused: false,
      goal: null,
      noticeSequence: 7,
    };
    let revoke = false;
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(path).toBe("/api/dev-agent/tasks/search");
      expect(JSON.parse(String(init?.body))).toEqual(query);
      if (revoke) perms.delete(executeSession);
      return parse!(JSON.stringify({ total: 1, items: [row] }));
    });
    await expect(bridge.taskCenter(query)).resolves.toEqual({ total: 1, items: [row] });
    row.noticeSequence = -1;
    await expect(bridge.taskCenter(query)).rejects.toThrow();
    row.noticeSequence = 7;
    revoke = true;
    await expect(bridge.taskCenter(query)).rejects.toMatchObject({ status: 403 });
  });
  it("核对来源和目标工作树、确认凭据及合并期间撤权", async () => {
    const projectId = "188000000000000306";
    const perms = new Set([
      "dev.project/read",
      "dev.project/manage",
      "dev.session/read",
      "dev.session/execute",
      "dev.session/goal",
    ]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const command = {
      sourceWorkspaceId: "33",
      targetWorkspaceId: "44",
      action: "preview" as const,
      custom: false,
      revision: 1,
    };
    const preview = {
      projectId,
      sourceWorkspaceId: "33",
      targetWorkspaceId: "44",
      revision: 1,
      outcome: "merge",
      sourceBranch: "topic",
      targetBranch: "main",
      sourceHead: "a".repeat(40),
      targetHead: "b".repeat(40),
      paths: ["说明.md"],
      ticket: "55",
      expiresAt: "2026-12-21T00:00:00Z",
    };
    let revoke = false;
    let response: unknown = preview;
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(path).toBe("/api/dev-agent/projects/" + projectId + "/team/merge");
      expect(JSON.parse(String(init?.body)).sourceWorkspaceId).toBe("33");
      if (revoke) perms.delete("dev.project/manage");
      return parse!(JSON.stringify(response));
    });
    await expect(bridge.mergeTeam(projectId, command)).resolves.toEqual(preview);
    for (const invalid of [
      { ticket: null },
      { paths: ["../x"] },
      { targetWorkspaceId: "33" },
      { outcome: "conflict" },
      { revision: 2 },
      { sourceHead: "short" },
    ]) {
      response = { ...preview, ...invalid };
      await expect(bridge.mergeTeam(projectId, command)).rejects.toThrow();
    }
    const apply = { ...command, action: "merge" as const, ticket: "55" };
    response = {
      ...preview,
      ticket: null,
      expiresAt: null,
      outcome: "merged",
      revision: 2,
      commit: "c".repeat(40),
    };
    await expect(bridge.mergeTeam(projectId, apply)).resolves.toMatchObject({ outcome: "merged" });
    await expect(bridge.mergeTeam(projectId, { ...command, custom: true })).rejects.toMatchObject({
      status: 403,
    });
    revoke = true;
    await expect(bridge.mergeTeam(projectId, apply)).rejects.toMatchObject({ status: 403 });
  });
  it("checks team scope, dependencies and access after reading", async () => {
    const projectId = "188000000000000306";
    const perms = new Set([
      "dev.project/read",
      "dev.session/read",
      "dev.session/execute",
      "dev.session/goal",
    ]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const command = { action: "snapshot" as const, custom: false };
    const member = {
      workspaceId: "188000000000000305",
      sessionId: "188000000000000304",
      engine: "agy",
    };
    const team = {
      projectId,
      revision: 2,
      maxTurns: 3,
      usedTurns: 1,
      paused: false,
      unavailable: false,
      members: [member],
    };
    let revoke = false;
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(path).toBe("/api/dev-agent/projects/" + projectId + "/team");
      expect(JSON.parse(String(init?.body))).toEqual(command);
      if (revoke) perms.delete("dev.session/goal");
      return parse!(JSON.stringify(team));
    });
    await expect(bridge.projectTeam(projectId, command)).resolves.toEqual(team);
    team.members.push(member);
    await expect(bridge.projectTeam(projectId, command)).rejects.toThrow();
    team.members.pop();
    revoke = true;
    await expect(bridge.projectTeam(projectId, command)).rejects.toMatchObject({ status: 403 });
  });
  it("binds document disclosure to the original session, workspace, model and active permissions", async () => {
    const id = "188000000000000303",
      approval = "a".repeat(32);
    const choice = {
      workspaceId: "99",
      model: "C".repeat(64),
      withhold: false as const,
      reference: {
        kind: "word" as const,
        attachmentId: "22",
        revision: "B".repeat(64),
        startLine: 2,
        endLine: 3,
      },
    };
    const perms = new Set([
      "dev.project/read",
      "dev.session/read",
      "dev.session/execute",
      "dev.session/approve",
      "dev.session/custom",
    ]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const run = () => bridge.approveDocument(id, approval, choice);
    await expect(run()).rejects.toMatchObject({ status: 403 });
    expect(request).not.toHaveBeenCalled();
    perms.add("dev.editor/read");
    let workspaceId = "99",
      revoke = false;
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(path).toBe("/api/dev-agent/sessions/" + id + "/approvals/" + approval);
      expect(JSON.parse(String(init?.body))).toEqual({ approved: true, document: choice });
      if (revoke) perms.delete("dev.session/custom");
      return parse!(
        JSON.stringify({
          id,
          engine: "custom",
          workspaceId,
          status: "running",
          model: choice.model,
        }),
      );
    });
    expect((await run()).id).toBe(id);
    workspaceId = "11";
    await expect(run()).rejects.toThrow("接收方");
    revoke = true;
    await expect(run()).rejects.toMatchObject({ status: 403 });
  });
  it("rechecks private knowledge access and validates the approved recipient", async () => {
    const id = "188000000000000303",
      approval = "a".repeat(32);
    const knowledge = { projectId: "99", revision: 1, model: "C".repeat(64), ids: [approval] };
    const perms = new Set([
      "dev.project/read",
      "dev.session/read",
      "dev.session/execute",
      "dev.session/approve",
      "dev.session/custom",
      "dev.editor/read",
    ]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const run = () => bridge.approveKnowledge(id, approval, knowledge);
    await expect(run()).rejects.toMatchObject({ status: 403 });
    expect(request).not.toHaveBeenCalled();
    perms.add("dev.project/knowledge");
    let model = knowledge.model,
      revoked = false;
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(path).toBe("/api/dev-agent/sessions/" + id + "/approvals/" + approval);
      expect(JSON.parse(String(init?.body))).toEqual({ approved: true, knowledge });
      if (revoked) perms.delete("dev.editor/read");
      return parse!(
        JSON.stringify({ id, engine: "custom", workspaceId: "99", status: "running", model }),
      );
    });
    expect((await run()).id).toBe(id);
    model = "D".repeat(64);
    await expect(run()).rejects.toThrow("知识审批接收方");
    revoked = true;
    await expect(run()).rejects.toMatchObject({ status: 403 });
  });
  it("checks handoff permission on both sides of the request", async () => {
    const id = "188000000000000303";
    const input = {
      reference: {
        sessionId: id,
        startSequence: 1,
        endSequence: 1,
        offset: 0,
        length: 3,
        revision: "B".repeat(64),
      },
      sourceEngine: "codex",
      engine: "custom",
      model: "C".repeat(64),
      prompt: "go",
      clientRequestId: "a".repeat(32),
      expectedSequence: 3,
    } as const;
    const perms = new Set(["dev.session/read", "dev.session/execute"]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const run = () => bridge.handoffSession(id, input);
    await expect(run()).rejects.toMatchObject({ status: 403 });
    expect(request).not.toHaveBeenCalled();
    perms.add("dev.session/custom");
    let revoked = false;
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(path).toBe("/api/dev-agent/sessions/" + id + "/handoff");
      expect(JSON.parse(String(init?.body))).toEqual(input);
      if (revoked) perms.delete("dev.session/execute");
      return parse!(
        JSON.stringify({
          id,
          engine: "custom",
          workspaceId: "99",
          status: "running",
          model: input.model,
        }),
      );
    });
    expect((await run()).id).toBe(id);
    revoked = true;
    await expect(run()).rejects.toMatchObject({ status: 403 });
  });
  it("rechecks recipient review grants and rejects a different thread", async () => {
    const id = "188000000000000303",
      recipient = "188000000000000302";
    const perms = new Set(["dev.share/read"]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const run = () => bridge.reviewThread("received", id, { action: "open", revision: 1 });
    await expect(run()).rejects.toMatchObject({ status: 403 });
    expect(request).not.toHaveBeenCalled();
    perms.add("dev.share/review");
    let reviewId = id,
      revoked = false;
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(path).toBe("/api/dev-agent/shares/reviews/" + id + "/received");
      expect(JSON.parse(String(init?.body))).toEqual({ action: "open", revision: 1 });
      if (revoked) perms.delete("dev.share/read");
      const expiresAt = new Date(Date.now() + 30000).toISOString();
      return parse!(
        JSON.stringify({
          reviewId,
          ownerAccountId: id,
          recipientAccountId: recipient,
          expiresAt,
          first: 1,
          last: 1,
          kind: "代码",
          revision: 1,
          resolved: false,
          revoked: false,
          excerpt: "ok",
          comments: [{ authorId: id, text: "thanks", createdAt: expiresAt }],
        }),
      );
    });
    expect((await run()).excerpt).toBe("ok");
    reviewId = recipient;
    await expect(run()).rejects.toThrow("审阅记录不匹配");
    reviewId = id;
    revoked = true;
    await expect(run()).rejects.toMatchObject({ status: 403 });
  });
  it("protects MCP choices and approval even when the directory is already visible", async () => {
    const perms = new Set([
      "dev.session/read",
      "dev.session/approve",
      "dev.session/execute",
      "dev.session/extensions",
    ]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const workspaceId = "188000000000000303";
    const item = { name: "lookup", description: "test", revision: "C".repeat(64) };
    let revoke = false;
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(path).toBe("/api/dev-agent/workspaces/" + workspaceId + "/mcp-tools");
      if (revoke) perms.delete("dev.session/mcp");
      return parse!(JSON.stringify({ workspaceId, items: [{ ...item, executable: "hidden" }] }));
    });
    await expect(bridge.approveMcp(workspaceId, "a".repeat(32))).rejects.toMatchObject({
      status: 403,
    });
    await expect(bridge.mcpTools(workspaceId)).rejects.toMatchObject({ status: 403 });
    expect(request).not.toHaveBeenCalled();
    perms.add("dev.session/mcp");
    await expect(bridge.mcpTools(workspaceId)).resolves.toEqual([item]);
    revoke = true;
    await expect(bridge.mcpTools(workspaceId)).rejects.toMatchObject({ status: 403 });
  });
  it("checks workflow permission, session identity and preview limits", async () => {
    const permissions = new Set([
      "dev.session/workflow",
      "dev.session/read",
      "dev.session/execute",
      "dev.editor/read",
    ]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => permissions.has(p),
    });
    const sessionId = "188000000000000303",
      name = "review";
    const preview = {
      sessionId,
      name,
      engine: "codex",
      model: null,
      completed: 0,
      sequence: 1,
      revision: "B".repeat(64),
      steps: ["one", "two"],
    };
    let revoke = false;
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(init?.method).toBe("POST");
      if (revoke) permissions.delete("dev.session/workflow");
      return parse!(
        JSON.stringify(
          path.endsWith("/preview")
            ? { ...preview, private: "hidden" }
            : { sessionId, names: [name] },
        ),
      );
    });
    await expect(bridge.listWorkflows(sessionId)).resolves.toEqual([name]);
    await expect(bridge.previewWorkflow(sessionId, name)).resolves.toEqual(preview);
    await expect(bridge.previewWorkflow(sessionId, "changed")).rejects.toThrow();
    preview.completed = 3;
    await expect(bridge.previewWorkflow(sessionId, name)).rejects.toThrow();
    preview.completed = 1;
    revoke = true;
    await expect(bridge.previewWorkflow(sessionId, name)).rejects.toMatchObject({ status: 403 });
    await expect(bridge.listWorkflows(sessionId)).rejects.toMatchObject({ status: 403 });
  });
  it("binds extension changes to permission, scope and review phase", async () => {
    const perms = new Set(["dev.session/read", "dev.session/execute", "dev.session/extensions"]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const workspaceId = "188000000000000303";
    const ticket = "a".repeat(32);
    const result = {
      workspaceId,
      engine: "agy",
      kind: "mcp",
      name: "sample",
      enabled: true,
      reviewId: ticket as string | null,
    };
    let revoke = false;
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(path).toBe(
        "/api/dev-agent/workspaces/" + workspaceId + "/engines/agy/extensions/mcp/change",
      );
      expect(init?.method).toBe("POST");
      if (revoke) perms.delete("dev.session/extensions-manage");
      return parse!(JSON.stringify(result));
    });
    const change = (id: string | null) =>
      bridge.changeExtension(workspaceId, "agy", "mcp", "sample", true, id);
    await expect(change(null)).rejects.toMatchObject({ status: 403 });
    expect(request).not.toHaveBeenCalled();
    perms.add("dev.session/extensions-manage");
    await expect(change(null)).resolves.toBe(ticket);
    await expect(change(ticket)).rejects.toThrow();
    result.reviewId = null;
    result.enabled = false;
    await expect(change(ticket)).rejects.toThrow();
    result.enabled = true;
    await expect(change(ticket)).resolves.toBeNull();
    revoke = true;
    await expect(change(ticket)).rejects.toMatchObject({ status: 403 });
  });
  it("requests installation candidates only with both extra permissions and checks projected items", async () => {
    const perms = new Set(["dev.session/read", "dev.session/execute", "dev.session/extensions"]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const workspaceId = "188000000000000303",
      engine = "agy",
      kind = "mcp";
    const url = "/api/dev-agent/workspaces/" + workspaceId + "/engines/agy/extensions/mcp";
    const candidate = { name: "demo", transport: "stdio", enabled: false, lifecycle: "install" };
    const installed = {
      name: "installed",
      transport: "stdio",
      enabled: true,
      lifecycle: "remove",
      manageable: true,
    };
    let items: object[] = [];
    let revoke = false;
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      const allowed =
        perms.has("dev.session/extensions-manage") && perms.has("dev.session/extensions-install");
      expect(path).toBe(url + (allowed ? "?includeLifecycle=true" : ""));
      expect(init?.method).toBe("POST");
      if (revoke) perms.delete("dev.session/extensions-install");
      return parse!(JSON.stringify({ workspaceId, engine, kind, items }));
    });
    const read = () => bridge.extensions(workspaceId, engine, kind);
    await expect(read()).resolves.toEqual({ workspaceId, engine, kind, items: [] });
    items = [candidate];
    for (const extra of ["dev.session/extensions-install", "dev.session/extensions-manage"]) {
      perms.add(extra);
      await expect(read()).rejects.toThrow("扩展安装或移除条目无效");
      perms.delete(extra);
    }
    perms.add("dev.session/extensions-manage");
    perms.add("dev.session/extensions-install");
    items = [
      { ...candidate, command: "private", args: ["private"] },
      { ...installed, source: "private" },
    ];
    await expect(read()).resolves.toEqual({
      workspaceId,
      engine,
      kind,
      items: [candidate, installed],
    });
    for (const invalid of [
      { enabled: true },
      { manageable: true },
      { transport: "http" },
      { lifecycle: "update" },
      { name: "flag@market" },
    ]) {
      items = [{ ...candidate, ...invalid }];
      await expect(read()).rejects.toThrow("扩展安装或移除条目无效");
    }
    items = [candidate];
    revoke = true;
    await expect(read()).rejects.toMatchObject({ status: 403 });
  });
  it.each(["mcp", "plugin"] as const)(
    "only projects removal for manageable %s entries using their native transport",
    async (kind) => {
      const bridge = createDevWorkbenchBridge({
        signal: new AbortController().signal,
        active: () => true,
        can: () => true,
      });
      const workspaceId = "188000000000000303",
        engine = "codex";
      const row = {
        name: kind === "mcp" ? "sample" : "sample@local",
        transport: kind === "mcp" ? "stdio" : "plugin",
        lifecycle: "remove",
        enabled: false,
        manageable: true,
      };
      let item: object = row;
      vi.mocked(request).mockImplementation(async (path, _init, parse) => {
        expect(path).toBe(
          "/api/dev-agent/workspaces/" +
            workspaceId +
            "/engines/codex/extensions/" +
            kind +
            "?includeLifecycle=true",
        );
        return parse!(JSON.stringify({ workspaceId, engine, kind, items: [item] }));
      });
      const read = () => bridge.extensions(workspaceId, engine, kind);
      await expect(read()).resolves.toEqual({ workspaceId, engine, kind, items: [row] });
      for (const invalid of [
        { manageable: false },
        { manageable: undefined },
        { manageable: "true" },
        { transport: "http" },
        { transport: "sse" },
        { transport: kind === "mcp" ? "plugin" : "stdio" },
      ]) {
        item = { ...row, ...invalid };
        await expect(read()).rejects.toThrow("扩展安装或移除条目无效");
      }
    },
  );
  it("validates lifecycle scope, permissions, ticket phase and outgoing body", async () => {
    const required = [
      "dev.session/read",
      "dev.session/execute",
      "dev.session/extensions",
      "dev.session/extensions-manage",
      "dev.session/extensions-install",
    ];
    const perms = new Set(required);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const workspaceId = "188000000000000303",
      engine = "codex",
      kind = "plugin",
      name = "sample@local",
      ticket = "a".repeat(32);
    const base = { workspaceId, engine, kind, name, operation: "install", reviewId: ticket };
    let response: object = base;
    let reviewId: string | null = null;
    let operation: "install" | "remove" = "install";
    let revoke = "";
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(path).toBe(
        "/api/dev-agent/workspaces/" + workspaceId + "/engines/codex/extensions/plugin/lifecycle",
      );
      expect(init?.method).toBe("POST");
      expect(JSON.parse(String(init?.body))).toEqual({ name, operation, reviewId });
      if (revoke) perms.delete(revoke);
      return parse!(JSON.stringify(response));
    });
    const change = () =>
      bridge.extensionLifecycle(workspaceId, engine, kind, name, operation, reviewId);
    for (const permission of required) {
      perms.delete(permission);
      await expect(change()).rejects.toMatchObject({ status: 403 });
      perms.add(permission);
    }
    for (const invalid of ["sample", "--help@local", "demo@--help", "demo@local@host"]) {
      await expect(
        bridge.extensionLifecycle(workspaceId, engine, kind, invalid, operation, reviewId),
      ).rejects.toThrow();
    }
    expect(request).not.toHaveBeenCalled();
    await expect(change()).resolves.toBe(ticket);
    for (const mismatch of [
      { operation: "remove" },
      { workspaceId: "1" },
      { engine: "agy" },
      { kind: "mcp" },
      { name: "other" },
      { reviewId: null },
      { reviewId: "invalid" },
    ]) {
      response = { ...base, ...mismatch };
      await expect(change()).rejects.toThrow("扩展变更");
    }
    operation = "remove";
    response = { ...base, operation };
    await expect(change()).resolves.toBe(ticket);
    reviewId = ticket;
    await expect(change()).rejects.toThrow("扩展变更结果不匹配");
    response = { ...base, operation, reviewId: null };
    await expect(change()).resolves.toBeNull();
    for (const permission of required) {
      revoke = permission;
      await expect(change()).rejects.toMatchObject({ status: 403 });
      perms.add(permission);
    }
  });
  it("requires hook access before and after requests and strips native payloads", async () => {
    const perms = new Set([
      "dev.session/read",
      "dev.session/execute",
      "dev.session/extensions",
      "dev.session/extensions-manage",
      "dev.session/extensions-install",
    ]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const workspaceId = "188000000000000303";
    const name = "sessionStart-" + "A".repeat(24);
    const hook = {
      eventName: "sessionStart",
      handlerType: "command",
      source: "user",
      trustStatus: "trusted",
      managed: false,
      displayOrder: 0,
    };
    const row = { name, transport: "hook", enabled: true, manageable: true };
    let revoke = false;
    vi.mocked(request).mockImplementation(async (path, _init, parse) => {
      expect(path).toBe(
        "/api/dev-agent/workspaces/" + workspaceId + "/engines/codex/extensions/hook",
      );
      if (revoke) perms.delete("dev.session/hooks");
      return parse!(
        JSON.stringify({
          workspaceId,
          engine: "codex",
          kind: "hook",
          items: [{ ...row, hook: { ...hook, command: "private" }, key: "private" }],
        }),
      );
    });
    const read = () => bridge.extensions(workspaceId, "codex", "hook");
    await expect(read()).rejects.toMatchObject({ status: 403 });
    await expect(
      bridge.changeExtension(workspaceId, "codex", "hook", name, false, null),
    ).rejects.toMatchObject({ status: 403 });
    expect(request).not.toHaveBeenCalled();
    perms.add("dev.session/hooks");
    await expect(read()).resolves.toEqual({
      workspaceId,
      engine: "codex",
      kind: "hook",
      items: [{ ...row, hook }],
    });
    hook.trustStatus = "unknown";
    await expect(read()).rejects.toThrow();
    hook.trustStatus = "trusted";
    hook.managed = true;
    await expect(read()).rejects.toThrow();
    hook.managed = false;
    hook.eventName = "private";
    await expect(read()).rejects.toThrow();
    hook.eventName = "sessionStart";
    revoke = true;
    await expect(read()).rejects.toMatchObject({ status: 403 });
  });

  it("requires separate agy hook access, rechecks grants and never requests lifecycle data", async () => {
    const required = [
      "dev.session/read",
      "dev.session/execute",
      "dev.session/extensions",
      "dev.session/agy-hooks",
    ];
    const perms = new Set([
      ...required,
      "dev.session/extensions-manage",
      "dev.session/extensions-install",
    ]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const workspaceId = "188000000000000303";
    const items = [
      "sessionStart",
      "preToolUse",
      "postToolUse",
      "preInvocation",
      "postInvocation",
      "stop",
    ].map((eventName, displayOrder) => ({
      name: eventName + "-" + "ABC012".repeat(4),
      enabled: displayOrder % 2 === 0,
      transport: "hook",
      hook: {
        eventName,
        handlerType: "command",
        source: ["user", "project", "plugin"][displayOrder % 3],
        trustStatus: "unknown",
        managed: false,
        displayOrder,
      },
    }));
    const catalog = { workspaceId, engine: "agy", kind: "hook", items };
    let revoke = "";
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(path).toBe(
        "/api/dev-agent/workspaces/" + workspaceId + "/engines/agy/extensions/hook",
      );
      expect(init?.method).toBe("POST");
      if (revoke) perms.delete(revoke);
      return parse!(
        JSON.stringify({
          ...catalog,
          items: items.map((item) => ({
            ...item,
            path: "private",
            hook: { ...item.hook, command: "private", args: ["private"] },
          })),
        }),
      );
    });
    const read = () => bridge.extensions(workspaceId, "agy", "hook");
    await expect(bridge.extensions(workspaceId, "codex", "hook")).rejects.toMatchObject({
      status: 403,
    });
    perms.add("dev.session/hooks");
    for (const permission of required) {
      perms.delete(permission);
      await expect(read()).rejects.toMatchObject({ status: 403 });
      perms.add(permission);
    }
    await expect(
      bridge.changeExtension(workspaceId, "agy", "hook", items[0]!.name, true, null),
    ).rejects.toThrow();
    await expect(
      Reflect.apply(bridge.extensionLifecycle, bridge, [
        workspaceId,
        "agy",
        "hook",
        items[0]!.name,
        "remove",
        null,
      ]),
    ).rejects.toThrow();
    expect(request).not.toHaveBeenCalled();
    perms.delete("dev.session/hooks");
    await expect(read()).resolves.toEqual(catalog);
    for (const permission of required) {
      revoke = permission;
      await expect(read()).rejects.toMatchObject({ status: 403 });
      perms.add(permission);
    }
  });

  it("rejects malformed or writable agy hook rows even if lifecycle access is present", () => {
    const workspaceId = "188000000000000303";
    const hook = {
      eventName: "stop",
      handlerType: "command",
      source: "user",
      trustStatus: "unknown",
      managed: false,
      displayOrder: 0,
    };
    const row = { name: "stop-" + "F".repeat(24), enabled: true, transport: "hook", hook };
    const read = (item: object) =>
      parseExtensions(
        { workspaceId, engine: "agy", kind: "hook", items: [item] },
        workspaceId,
        "agy",
        "hook",
        true,
      );
    expect(read(row).items).toEqual([row]);
    for (const extra of [
      { name: "stop-" + "f".repeat(24) },
      { name: "stop-" + "A".repeat(25) },
      { name: "preInvocation-" + "F".repeat(24) },
      { name: "sessionEnd-" + "F".repeat(24), hook: { ...hook, eventName: "sessionEnd" } },
      { transport: "stdio" },
      { enabled: 1 },
      { manageable: true },
      { lifecycle: "remove" },
      { lifecycle: "install" },
    ])
      expect(() => read({ ...row, ...extra })).toThrow();
    for (const extra of [
      { source: "system" },
      { handlerType: "prompt" },
      { trustStatus: "trusted" },
      { managed: true },
      { displayOrder: -1 },
      { displayOrder: 1.5 },
      { displayOrder: "0" },
      { displayOrder: Number.MAX_SAFE_INTEGER + 1 },
    ])
      expect(() => read({ ...row, hook: { ...hook, ...extra } })).toThrow();
  });

  it("limits extension data and rechecks current permissions and catalog scope", async () => {
    const perms = new Set(["dev.session/read", "dev.session/execute"]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const workspaceId = "188000000000000303";
    const row = { name: "example", transport: "stdio", enabled: true };
    const catalog = { workspaceId, engine: "agy", kind: "mcp", items: [{ ...row, env: "secret" }] };
    let revoke = false;
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(path).toBe("/api/dev-agent/workspaces/" + workspaceId + "/engines/agy/extensions/mcp");
      expect(init?.method).toBe("POST");
      if (revoke) perms.delete("dev.session/extensions");
      return parse!(JSON.stringify(catalog));
    });
    const load = () => bridge.extensions(workspaceId, "agy", "mcp");
    await expect(load()).rejects.toMatchObject({ status: 403 });
    expect(request).not.toHaveBeenCalled();
    perms.add("dev.session/extensions");
    await expect(load()).resolves.toEqual({ ...catalog, items: [row] });
    catalog.engine = "codex";
    await expect(load()).rejects.toThrow();
    catalog.engine = "agy";
    catalog.items[0]!.name = "https://x";
    await expect(load()).rejects.toThrow();
    catalog.items[0]!.name = "example";
    revoke = true;
    await expect(load()).rejects.toMatchObject({ status: 403 });
  });
  it("enforces repository scope, operation and current forge grants", async () => {
    const perms = new Set(["dev.project/read", "dev.project/forge"]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const workspaceId = "188000000000000303";
    const target = "github:https://github.com/org/app";
    const repo = {
      id: target,
      provider: "github",
      repository: "https://github.com/org/app",
      writable: true,
    };
    const item = { number: "7", runId: "7", branch: null, title: "build", state: "failed" };
    let revoke = false;
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      const command = JSON.parse(String(init?.body));
      if (path === "/api/dev-agent/workspaces/" + workspaceId + "/forge/write") {
        if (revoke) perms.delete("dev.project/forge-write");
        return parse!(JSON.stringify({ target, number: "7" }));
      }
      expect(command.kind).toBe("run");
      return parse!(
        JSON.stringify({ workspaceId, targets: [repo], items: [item], mayHaveMore: false }),
      );
    });
    const confirm = () =>
      bridge.writeForge(workspaceId, {
        kind: "run",
        target,
        action: "confirm",
        ticket: "a".repeat(32),
        runId: "7",
      });
    await expect(confirm()).rejects.toMatchObject({ status: 403 });
    expect(request).not.toHaveBeenCalled();
    const load = () => bridge.forge(workspaceId, { kind: "run", target, page: 1 });
    await expect(load()).resolves.toMatchObject({ items: [item] });
    item.runId = "8";
    await expect(load()).rejects.toThrow();
    perms.add("dev.project/forge-write");
    await expect(confirm()).resolves.toMatchObject({ target, number: "7" });
    revoke = true;
    await expect(confirm()).rejects.toMatchObject({ status: 403 });
  });

  it("binds project knowledge to the current workspace and permissions", async () => {
    const perms = new Set(["dev.project/read"]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const workspaceId = "188000000000000303",
      projectId = "188000000000000305";
    const item = {
      id: "a".repeat(32),
      kind: "memory",
      title: "plan",
      text: "private",
      pinned: false,
    };
    const value = { workspaceId, projectId, revision: 1, items: [item] };
    let revoke = false;
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(path).toBe(`/api/dev-agent/workspaces/${workspaceId}/knowledge`);
      expect(JSON.parse(String(init?.body))).toEqual({ action: "read" });
      if (revoke) perms.delete("dev.project/knowledge");
      return parse!(JSON.stringify(value));
    });
    const run = () => bridge.projectKnowledge(workspaceId, projectId, { action: "read" });
    await expect(run()).rejects.toMatchObject({ status: 403 });
    expect(request).not.toHaveBeenCalled();
    perms.add("dev.project/knowledge");
    await expect(run()).resolves.toEqual(value);
    value.items.push(item);
    await expect(run()).rejects.toThrow();
    value.items.pop();
    value.projectId = workspaceId;
    await expect(run()).rejects.toThrow();
    value.projectId = projectId;
    revoke = true;
    await expect(run()).rejects.toMatchObject({ status: 403 });
  });
  it("binds session controls to approvals, workspace, session and current custom access", async () => {
    const perms = new Set([
      "dev.session/read",
      "dev.session/browser",
      executeSession,
      approveSession,
      "host.ports/preview",
    ]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const workspaceId = "188000000000000303",
      sessionId = "188000000000000304",
      clientRequestId = "b".repeat(32),
      controlId = "c".repeat(32);
    const frame = { completed: 0, total: 1, paused: true, image: null, rejected: false };
    const browser = { workspaceId, clientRequestId, controlId, sequence: 2, frame };
    const response = { sessionId, engine: "custom", browser };
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(path).toBe(`/api/dev-agent/sessions/${sessionId}/browser-live`);
      expect(JSON.parse(String(init?.body))).toEqual({
        kind: "pause",
        controlId,
        clientRequestId,
        sequence: 1,
      });
      return parse!(JSON.stringify(response));
    });
    const run = () =>
      bridge.liveSessionBrowser(sessionId, workspaceId, clientRequestId, {
        kind: "pause",
        controlId,
        sequence: 1,
      });
    await expect(run()).rejects.toMatchObject({ status: 403 });
    perms.add("dev.session/custom");
    await expect(run()).resolves.toMatchObject({ frame, sequence: 2 });
    response.sessionId = workspaceId;
    await expect(run()).rejects.toThrow();
    response.sessionId = sessionId;
    browser.workspaceId = sessionId;
    await expect(run()).rejects.toThrow();
    perms.delete(approveSession);
    await expect(run()).rejects.toMatchObject({ status: 403 });
    expect(request).toHaveBeenCalledTimes(4);
  });
  it("isolates live frames and rejects stale, private or revoked responses", async () => {
    const perms = new Set(["dev.project/read", "dev.project/browser", "host.ports/preview"]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const workspaceId = "188000000000000303",
      clientRequestId = "b".repeat(32),
      controlId = "c".repeat(32);
    const frame = { completed: 0, total: 1, paused: false, image: "/9j//9k=", rejected: false };
    const response = { workspaceId, clientRequestId, controlId, sequence: 2, frame };
    let mode = "";
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(path).toBe(`/api/dev-agent/workspaces/${workspaceId}/browser-live`);
      const body = JSON.parse(String(init?.body));
      expect(body).toEqual({ kind: "frame", controlId, clientRequestId, sequence: 1 });
      if (mode === "revoke") perms.delete("host.ports/preview");
      return parse!(JSON.stringify(response));
    });
    const run = () =>
      bridge.liveBrowser(workspaceId, clientRequestId, { kind: "frame", controlId, sequence: 1 });
    expect((await run()).frame).toEqual(frame);
    response.sequence = 1;
    await expect(run()).rejects.toThrow();
    response.sequence = 2;
    response.controlId = clientRequestId;
    await expect(run()).rejects.toThrow();
    response.controlId = controlId;
    frame.paused = true;
    await expect(run()).rejects.toThrow();
    frame.paused = false;
    mode = "revoke";
    await expect(run()).rejects.toMatchObject({ status: 403 });
  });
  it("binds independent reports to the original preview without granting any AI access", async () => {
    const perms = new Set(["dev.project/read", "host.ports/preview"]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const workspaceId = "188000000000000303",
      clientRequestId = "c".repeat(32);
    const plan = { port: 5173, path: "/demo", steps: [], postPaths: [], screenshot: false };
    const run = () => bridge.runBrowser(workspaceId, clientRequestId, plan);
    await expect(run()).rejects.toMatchObject({ status: 403 });
    expect(request).not.toHaveBeenCalled();
    let revoke = "ticket";
    const report = {
      steps: 0,
      version: "159",
      network: { requests: 1, errors: 0, blocked: 0, bytes: 20 },
      console: { errors: 0, warnings: 0 },
      screenshot: null,
      download: null,
    };
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(init?.method).toBe("POST");
      if (path === "/api/host/ports/5173/preview-ticket") {
        if (revoke === "ticket") perms.delete("dev.project/browser");
        return parse!(
          JSON.stringify({
            port: 5173,
            targetPath: "/demo",
            ticket: "private",
            bootstrapUrl: "http://localhost/bootstrap",
            previewOrigin: "http://localhost",
            expiresAt: "soon",
          }),
        );
      }
      expect(path).toBe(`/api/dev-agent/workspaces/${workspaceId}/browser-preview`);
      expect(JSON.parse(String(init?.body))).toEqual({
        clientRequestId,
        browser: { ...plan, ticket: "private" },
      });
      if (revoke === "report") perms.delete("dev.project/read");
      return parse!(
        JSON.stringify({
          workspaceId: revoke === "workspace" ? "1" : workspaceId,
          clientRequestId: revoke === "id" ? "2" : clientRequestId,
          report,
        }),
      );
    });
    perms.add("dev.project/browser");
    await expect(run()).rejects.toMatchObject({ status: 403 });
    expect(request).toHaveBeenCalledTimes(1);
    perms.add("dev.project/browser");
    for (revoke of ["workspace", "id"]) await expect(run()).rejects.toThrow();
    revoke = "report";
    await expect(run()).rejects.toMatchObject({ status: 403 });
    perms.add("dev.project/read");
    revoke = "";
    expect(await run()).toEqual(report);
    const trace = [
      "authorize",
      "driver",
      "launch",
      "context",
      "navigate",
      "capture",
      "cleanup",
    ].map((name) => ({ name, micros: 1 }));
    Object.assign(report, { trace });
    expect(await run()).toEqual(report);
    for (const invalid of [
      { name: "https://private" },
      { name: "click" },
      { micros: -1 },
      { micros: 0.25 },
      { micros: 210_000_000 },
      { url: "private" },
    ]) {
      Object.assign(report, { trace: [{ ...trace[0], ...invalid }, ...trace.slice(1)] });
      await expect(run()).rejects.toThrow();
    }
    Object.assign(report, { trace: trace.slice(1) });
    await expect(run()).rejects.toThrow();
  });
  it("exchanges the preview ticket inside Shell and isolates the private report", async () => {
    const perms = new Set([
      "dev.session/read",
      executeSession,
      approveSession,
      "dev.session/browser",
    ]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const id = "188000000000000303",
      approval = "a".repeat(32);
    const plan = { port: 5173, path: "/demo", steps: [], postPaths: [], screenshot: false };
    const run = () => bridge.approveBrowser(id, approval, plan);
    await expect(run()).rejects.toMatchObject({ status: 403 });
    await expect(
      bridge.sendTurn(id, { prompt: "go", native: true, browserPreview: true }),
    ).rejects.toMatchObject({ status: 403 });
    expect(request).not.toHaveBeenCalled();
    perms.add("host.ports/preview");
    let revoke = "ticket";
    const report = {
      steps: 0,
      version: "159",
      network: { requests: 2, errors: 0, blocked: 0, bytes: 543 },
      console: { errors: 0, warnings: 0 },
      screenshot: null,
      download: null,
    };
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      expect(init?.method).toBe("POST");
      if (path === "/api/host/ports/5173/preview-ticket") {
        expect(JSON.parse(String(init?.body))).toEqual({ path: "/demo" });
        if (revoke === "ticket") perms.delete("dev.session/browser");
        return parse!(
          JSON.stringify({
            port: 5173,
            targetPath: revoke === "scope" ? "/wrong" : "/demo",
            ticket: "private",
            bootstrapUrl: "http://localhost/bootstrap",
            previewOrigin: "http://localhost",
            expiresAt: "soon",
          }),
        );
      }
      expect(path).toBe(`/api/dev-agent/sessions/${id}/approvals/${approval}`);
      expect(JSON.parse(String(init?.body))).toEqual({
        approved: true,
        browser: { ...plan, ticket: "private" },
      });
      if (revoke === "report") perms.delete("dev.session/browser");
      return parse!(
        JSON.stringify({
          id: revoke === "mismatch" ? "1" : id,
          engine: revoke === "custom" ? "custom" : "agy",
          workspaceId: "99",
          status: "running",
          browserResult: report,
        }),
      );
    });
    await expect(run()).rejects.toMatchObject({ status: 403 });
    perms.add("dev.session/browser");
    revoke = "scope";
    await expect(run()).rejects.toThrow();
    expect(request).toHaveBeenCalledTimes(2);
    revoke = "report";
    await expect(run()).rejects.toMatchObject({ status: 403 });
    perms.add("dev.session/browser");
    revoke = "mismatch";
    await expect(run()).rejects.toThrow();
    revoke = "";
    const result = await run();
    expect(result.report).toEqual(report);
    expect(result.session).not.toHaveProperty("browserResult");
    revoke = "custom";
    await expect(run()).rejects.toMatchObject({ status: 403 });
    perms.add("dev.session/custom");
    expect((await run()).session.engine).toBe("custom");

    expect(JSON.stringify(result)).not.toContain("private");
  });
  it("requires fresh checkpoint permissions and sends only the reviewed id and scope", async () => {
    const perms = new Set([readProject, "dev.editor/read"]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
    });
    const revision = "D".repeat(64);
    const run = () => bridge.restoreCheckpoint("51", "23", revision, "both");
    await expect(run()).rejects.toMatchObject({ status: 403 });
    perms.add("dev.editor/write");
    await expect(run()).rejects.toMatchObject({ status: 403 });
    perms.add(executeSession);
    expect(request).not.toHaveBeenCalled();
    vi.mocked(request).mockImplementationOnce(async (path, init, parse) => {
      expect(path).toBe("/api/dev-agent/workspaces/51/git/checkpoints/restore");
      expect(JSON.parse(String(init?.body))).toEqual({ id: "23", revision, scope: "both" });
      perms.delete("dev.editor/write");
      return parse!(JSON.stringify({ items: [] }));
    });
    await expect(run()).rejects.toMatchObject({ status: 403 });
    vi.mocked(request).mockImplementationOnce(async (_path, _init, parse) =>
      parse!(
        JSON.stringify({
          items: [
            {
              id: "23",
              groupId: "77",
              label: "t",
              path: "a",
              head: "HEAD",
              createdAt: "now",
              indexMode: 100644,
              diskMode: 420,
              size: 8,
            },
          ],
        }),
      ),
    );
    expect(await bridge.gitCheckpoints("51")).toMatchObject([{ id: "23", path: "a" }]);
    vi.mocked(request).mockImplementationOnce(async (_path, _init, parse) =>
      parse!(
        JSON.stringify({ id: "23", path: "a", revision, currentDisk: { mode: 420, size: 3 } }),
      ),
    );
    await expect(bridge.previewCheckpoint("51", "23")).rejects.toThrow();
  });
  it("pins the preview, checks all grants and discards a changed Docker ticket", async () => {
    const projectId = "188000000000000101",
      workspaceId = "188000000000000202";
    const target = {
      projectId,
      workspaceId,
      root: "/repo",
      host: "build-1",
      containerId: "a".repeat(64),
      directory: "/src",
      user: "1000:1000",
      revision: "A".repeat(64),
    };
    const perms = new Set([
      readProject,
      "host.terminal/read",
      "host.terminal/connect",
      "host.docker/read",
      "dev.project/container",
    ]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => perms.has(p),
      origin: () => "https://mistyberry.example",
    });
    const issue = () =>
      bridge.containerTerminal(projectId, workspaceId, target.root, target.revision, 80, 24);
    let user = target.user,
      changed = false,
      revoke = false,
      issued = 0,
      kind = "docker-exec";
    vi.mocked(request).mockImplementation(async (path, init, parse) => {
      if (path === "/api/dev-agent/workspaces/" + workspaceId + "/container") {
        expect(init?.method).toBe("POST");
        return parse!(
          JSON.stringify({
            ...target,
            user,
            revision: changed && issued ? "B".repeat(64) : target.revision,
            env: "private",
          }),
        );
      }
      expect(path).toBe("/api/host/docker/containers/" + target.containerId + "/exec-ticket");
      expect(JSON.parse(String(init?.body))).toEqual({
        cols: 80,
        rows: 24,
        shell: "/bin/sh",
        cwd: "/src",
        user: target.user,
        workspace: { host: target.host, source: target.root, revision: target.revision },
      });
      issued++;
      if (revoke) perms.delete("dev.project/container");
      return parse!(
        JSON.stringify({
          title: "workspace:" + target.revision,
          targetKind: kind,
          wsPath: "/api/host/terminal/ws/one",
          expiresAt: "later",
        }),
      );
    });
    await expect(bridge.workspaceContainer(projectId, workspaceId, target.root)).resolves.toEqual(
      target,
    );
    await expect(issue()).rejects.toMatchObject({ status: 403 });
    perms.add("host.docker/manage");
    user = "0:0";
    await expect(issue()).rejects.toMatchObject({ status: 409 });
    user = target.user;
    expect(issued).toBe(0);
    changed = true;
    await expect(issue()).rejects.toMatchObject({ status: 409 });
    expect(issued).toBe(1);
    changed = false;
    await expect(issue()).resolves.toEqual({
      wsUrl: "wss://mistyberry.example/api/host/terminal/ws/one",
    });
    kind = "local";
    await expect(issue()).rejects.toThrow("容器终端票据无效");
    revoke = true;
    await expect(issue()).rejects.toMatchObject({ status: 403 });
  });

  it("issues only a local terminal from a fresh project workspace and enforces both host grants", async () => {
    const projectId = "188000000000000101",
      workspaceId = "188000000000000202";
    const permissions = new Set([readProject, "host.terminal/connect"]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => permissions.has(p),
      origin: () => "https://mistyberry.example",
    });
    const issue = () => bridge.workspaceTerminal(projectId, workspaceId, "/repo", 80, 24);
    await expect(issue()).rejects.toMatchObject({ status: 403 });
    permissions.add("host.terminal/read");
    permissions.delete("host.terminal/connect");
    await expect(issue()).rejects.toMatchObject({ status: 403 });
    expect(request).not.toHaveBeenCalled();
    permissions.add("host.terminal/connect");
    const row = {
      projectId,
      id: workspaceId,
      name: "repo",
      branchName: "main",
      worktreePath: "/repo",
    };
    const list = () =>
      vi
        .mocked(request)
        .mockImplementationOnce(async (_path, _init, parse) =>
          parse!(JSON.stringify({ items: [row] })),
        );
    list();
    await expect(
      bridge.workspaceTerminal(projectId, workspaceId, "/other", 80, 24),
    ).rejects.toMatchObject({ status: 409 });
    expect(request).toHaveBeenCalledOnce();
    list();
    vi.mocked(request).mockImplementationOnce(async (path, options, parse) => {
      expect(path).toBe("/api/host/terminal/tickets");
      expect(JSON.parse(String(options?.body))).toEqual({
        targetKind: "local",
        cwd: "/repo",
        cols: 80,
        rows: 24,
      });
      return parse!(
        JSON.stringify({
          targetKind: "local",
          wsPath: "/api/host/terminal/ws/v1_temp",
          expiresAt: "later",
        }),
      );
    });
    expect(await issue()).toEqual({ wsUrl: "wss://mistyberry.example/api/host/terminal/ws/v1_temp" });
    list();
    vi.mocked(request).mockImplementationOnce(async (_path, _init, parse) => {
      permissions.delete("host.terminal/read");
      return parse!(
        JSON.stringify({
          targetKind: "local",
          wsPath: "/api/host/terminal/ws/v1_temp",
          expiresAt: "later",
        }),
      );
    });
    await expect(issue()).rejects.toMatchObject({ status: 403 });
  });
  it("requires custom, read and execute for model discovery and verifies the protocol", async () => {
    const granted = new Set([readProject, executeSession, "dev.session/read"]);
    const bridge = createDevWorkbenchBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => granted.has(p),
    });
    const id = "188000000000000202";
    await expect(bridge.discoverEngine(id, "custom")).rejects.toMatchObject({ status: 403 });
    await expect(bridge.createSession(id, { engine: "custom" })).rejects.toMatchObject({
      status: 403,
    });
    expect(request).not.toHaveBeenCalled();
    granted.add("dev.session/custom");
    const input = {
      workspaceTools: true,
      mode: "plan",
      native: true,
      model: "F".repeat(64),
      prompt: "read",
    } as const;
    await expect(bridge.createSession(id, { ...input, engine: "custom" })).rejects.toMatchObject({
      status: 403,
    });
    granted.add("dev.editor/read");
    await expect(bridge.sendTurn(id, input)).rejects.toMatchObject({ status: 403 });
    await expect(
      bridge.turnQueue(id, {
        action: "enqueue",
        revision: 0,
        turn: { ...input, clientRequestId: "a".repeat(32) },
      }),
    ).rejects.toMatchObject({ status: 403 });
    expect(request).not.toHaveBeenCalled();
    granted.add(approveSession);
    const approval = "a".repeat(32);
    const edit = {
      path: "src/test.txt",
      startLine: 1,
      endLine: 2,
      before: "first",
      after: "second",
      revision: "B".repeat(64),
    };
    await expect(bridge.sendTurn(id, { ...input, mode: "accept-edits" })).rejects.toMatchObject({
      status: 403,
    });
    await expect(bridge.previewEdit(id, approval)).rejects.toMatchObject({ status: 403 });
    await expect(
      bridge.approveAction(id, approval, true, undefined, edit.revision),
    ).rejects.toMatchObject({ status: 403 });
    expect(request).not.toHaveBeenCalled();
    const task = {
      revision: edit.revision,
      command: "dotnet build",
      files: ["app.csproj"],
      bytes: 64,
      exitCode: null,
      output: null,
    };
    vi.mocked(request).mockImplementationOnce(async (_path, _options, parse) =>
      parse!(JSON.stringify(task)),
    );
    expect(await bridge.previewTask(id, approval)).toEqual(task);
    vi.mocked(request).mockImplementationOnce(async (_path, _options, parse) =>
      parse!(JSON.stringify({ ...task, output: "no status" })),
    );
    await expect(bridge.previewTask(id, approval)).rejects.toThrow();
    vi.mocked(request).mockImplementationOnce(async (_path, _options, parse) => {
      granted.delete("dev.editor/read");
      return parse!(JSON.stringify(task));
    });
    await expect(bridge.previewTask(id, approval)).rejects.toMatchObject({ status: 403 });
    await expect(
      bridge.approveAction(id, approval, true, undefined, undefined, {
        revision: edit.revision,
        shareOutput: false,
      }),
    ).rejects.toMatchObject({ status: 403 });
    granted.add("dev.editor/read");
    granted.add("dev.editor/write");
    vi.mocked(request).mockImplementationOnce(async (_path, _options, parse) =>
      parse!(JSON.stringify(edit)),
    );
    expect(await bridge.previewEdit(id, approval)).toEqual(edit);
    vi.mocked(request).mockImplementationOnce(async (_path, _options, parse) => {
      granted.delete("dev.editor/write");
      return parse!(JSON.stringify(edit));
    });
    await expect(bridge.previewEdit(id, approval)).rejects.toMatchObject({ status: 403 });
    let protocol = "mistyberry-ai";
    vi.mocked(request).mockImplementation(async (path, _options, parse) => {
      if (String(path).includes("includeCustom=true"))
        return parse!(JSON.stringify({ engines: [{ engine: "custom", available: true }] }));
      return parse!(
        JSON.stringify({
          protocol,
          capturedAt: "2026-12-20",
          engine: "custom",
          models: [
            {
              name: "Example",
              workspaceTools: true,
              isDefault: false,
              id: "A".repeat(64),
              inputs: ["text"],
              efforts: [],
              serviceTiers: [],
            },
          ],
          modes: ["plan"],
          commands: [],
          warnings: [],
          quotas: [],
        }),
      );
    });
    expect((await bridge.engines()).engines[0]?.engine).toBe("custom");
    expect((await bridge.discoverEngine(id, "custom")).models[0]?.name).toBe("Example");
    expect((await bridge.discoverEngine(id, "custom")).models[0]?.workspaceTools).toBe(true);
    protocol = "app-server";
    await expect(bridge.discoverEngine(id, "custom")).rejects.toThrow("协议");
  });
  it("checks the devWorkbench capability and app grant", async () => {
    expect(canUseDevWorkbench(app, app, [readProject], readProject)).toBe(true);
    expect(canUseDevWorkbench(app, app, [readProject], executeSession)).toBe(true);
    expect(canUseDevWorkbench(app, app, [readProject, executeSession], executeSession)).toBe(true);
    expect(canUseDevWorkbench(app, app, [readProject, approveSession], approveSession)).toBe(true);

    const signal = new AbortController().signal;
    const granted = new Set<string>([readProject]);
    const streamed: DesktopDevSessionStreamEvent[] = [];
    const bridge = createDevWorkbenchBridge({
      signal,
      active: () => true,
      can: (p) => granted.has(p),
      emitStream: (ev) => streamed.push(ev),
    });

    await expect(
      bridge.createProject({ name: "MistyBerry", rootPath: "/srv/mistyberry" }),
    ).rejects.toMatchObject({ code: "FORBIDDEN", status: 403 });
    await expect(bridge.sendTurn("188000000000000303", { prompt: "hi" })).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
    await expect(bridge.approveAction("188000000000000303", "ap-1", true)).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });

    const projectId = "188000000000000101";
    const workspaceId = "188000000000000202";
    const sessionId = "188000000000000303";

    const inputId = "a".repeat(32);
    const turnId = "188000000000000404";
    await expect(bridge.answerInput(sessionId, inputId, [])).rejects.toMatchObject({ status: 403 });
    await expect(bridge.steerTurn(sessionId, turnId, inputId, "continue")).rejects.toMatchObject({
      status: 403,
    });
    await expect(bridge.turnQueue(sessionId, { action: "snapshot" })).rejects.toMatchObject({
      status: 403,
    });
    await expect(bridge.dispatchQueuedTurn(sessionId, inputId, 1, 0)).rejects.toMatchObject({
      status: 403,
    });
    await expect(bridge.nativeHistory(workspaceId, "agy")).rejects.toMatchObject({ status: 403 });
    await expect(bridge.compactSession(sessionId, inputId, 1)).rejects.toMatchObject({
      status: 403,
    });
    const edit = { field: "favorite", value: true, revision: 0 } as const;
    await expect(bridge.organizeSession(sessionId, edit)).rejects.toMatchObject({ status: 403 });
    await expect(bridge.searchMessages(workspaceId, "确实")).rejects.toMatchObject({ status: 403 });
    const quoteTarget = { sessionId, startSequence: 3, endSequence: 4, offset: 0, length: 2 };
    const quote = { ...quoteTarget, revision: "A".repeat(64) };
    const target = { path: "src/test.ts", kind: "file", startLine: 1, endLine: 2 } as const;
    const reference = { ...target, revision: "A".repeat(64) };
    const sampleSession = {
      id: sessionId,
      projectId,
      workspaceId,
      title: "Refactor Service",
      status: "WaitingApproval",
      engine: "codex",
      externalSessionId: "thread_abc",
      model: "gpt-5.4",
      effort: "high",
      mode: "plan",
      pendingApproval: {
        approvalId: "ap-1",
        kind: "command",
        command: "git status",
      },
      lastError: null,
      latestSequence: 3,
      ownerAccountId: "188000000000000001",
      createdAt: "2026-12-19T12:00:00Z",
      updatedAt: "2026-12-19T12:01:00Z",
    };

    const attachment = {
      attachmentId: turnId,
      ready: true,
      relativePath: "a.png",
      size: 2,
      partSize: 262144,
      uploaded: [0],
      expiresAt: "2026-12-20T15:20:22Z",
      sha256: "A".repeat(64),
    };
    vi.mocked(request).mockImplementation(async (path, options, parser) => {
      if (path === `/api/dev-agent/sessions/${sessionId}/organize`) {
        expect(options?.method).toBe("POST");
        expect(JSON.parse(String(options?.body))).toEqual({ revision: 0, favorite: true });
        return parser!(
          JSON.stringify({
            ...sampleSession,
            favorite: true,
            archived: false,
            organizationRevision: 1,
            organizationEdits: ["title", "favorite"],
          }),
        ) as never;
      }
      if (path === `/api/dev-agent/workspaces/${workspaceId}/sessions/search`) {
        expect(options?.method).toBe("POST");
        expect(JSON.parse(String(options?.body))).toEqual({ query: "确实" });
        return parser!(
          JSON.stringify({
            items: [{ sessionId, sequence: 17, excerpt: "确实可以" }],
            beforeSessionId: null,
          }),
        ) as never;
      }
      if (path === `/api/dev-agent/workspaces/${workspaceId}/sources/file`)
        return parser!(
          JSON.stringify({
            relativePath: "a.png",
            size: 12,
            partSize: 262144,
            sha256: attachment.sha256,
            hashes: [attachment.sha256],
          }),
        ) as never;
      if (path === `/api/dev-agent/workspaces/${workspaceId}/sources/search`) {
        expect(JSON.parse(String(options?.body))).toEqual({ query: "test", changedOnly: true });
        return parser!(
          JSON.stringify({
            items: [{ kind: "file", path: target.path, changed: true }],
            truncated: false,
          }),
        ) as never;
      }
      if (
        path ===
        "/api/dev-agent/workspaces/" + workspaceId + "/attachments/" + turnId + "/inspect"
      ) {
        return parser!(JSON.stringify({ kind: "sheet", sections: ["Sheet 1"], count: 1 })) as never;
      }
      if (path === "/api/dev-agent/workspaces/" + workspaceId + "/attachments/mine") {
        expect(options?.method).toBe("POST");
        return parser!(JSON.stringify({ items: [attachment] })) as never;
      }
      if (path === `/api/dev-agent/workspaces/${workspaceId}/quotes/preview`) {
        expect(JSON.parse(String(options?.body))).toEqual(quoteTarget);
        return parser!(
          JSON.stringify({ reference: quote, role: "assistant", content: "ok", engine: "codex" }),
        ) as never;
      }
      if (path === `/api/dev-agent/workspaces/${workspaceId}/engines/codex/discover?refresh=true`) {
        return parser!(
          JSON.stringify({
            engine: "codex",
            protocol: "app-server",
            accountType: null,
            models: [
              {
                id: "m1",
                name: "Model 1",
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
            capturedAt: "2026-12-23T09:00:00Z",
            warnings: [],
          }),
        ) as never;
      }
      if (path === `/api/dev-agent/workspaces/${workspaceId}/sources/preview`) {
        expect(JSON.parse(String(options?.body))).toEqual(target);
        return parser!(JSON.stringify({ reference, content: "one\ntwo", lineCount: 3 })) as never;
      }
      if (path === "/api/dev-agent/engines" || path === "/api/dev-agent/engines?refresh=true") {
        return parser!(
          JSON.stringify({
            engines: [
              {
                engine: "agy",
                displayName: "Antigravity CLI",
                available: true,
                executablePath: "/home/hope/.local/bin/agy",
                version: "1.4.2",
                supportedModes: ["plan", "accept-edits", "auto"],
                supportedEfforts: ["low", "medium", "high", "xhigh"],
              },
            ],
            secretReferences: ["secrets/ai/openai"],
          }),
        ) as never;
      }
      if (path === "/api/dev-agent/projects" && options?.method === "GET") {
        return parser!(
          JSON.stringify({
            items: [
              {
                id: projectId,
                name: "Demo",
                rootPath: "/srv/demo",
                defaultEngine: "agy",
                defaultModel: null,
                defaultEffort: "high",
                defaultMode: "accept-edits",
                apiKeySecretReference: null,
                ownerAccountId: "188000000000000001",
                workspacesCount: 1,
                version: 1,
                createdAt: "2026-12-19T12:00:00Z",
                updatedAt: "2026-12-19T12:00:00Z",
              },
            ],
            total: 1,
          }),
        ) as never;
      }
      if (path === `/api/dev-agent/workspaces/${workspaceId}/git/status`) {
        return parser!(
          JSON.stringify({
            workspaceId,
            worktreePath: "/srv/demo",
            isGitRepository: true,
            branchName: "main",
            upstream: "origin/main",
            headOid: "fa2d73d",
            ahead: 0,
            behind: 0,
            isClean: false,
            files: [
              {
                path: "src/app.ts",
                originalPath: null,
                indexStatus: "M",
                worktreeStatus: " ",
                staged: true,
                unstaged: false,
                untracked: false,
                conflicted: false,
              },
            ],
          }),
        ) as never;
      }
      if (
        path === `/api/dev-agent/workspaces/${workspaceId}/sessions` &&
        options?.method === "POST"
      ) {
        expect(options.body).toBe('{"engine":"codex","initialPrompt":"Hello"}');
        return parser!(JSON.stringify(sampleSession)) as never;
      }
      if (path === `/api/dev-agent/workspaces/${workspaceId}/engines/codex/history/list`) {
        expect(options?.method).toBe("POST");
        expect(options?.body).toBe('{"cursor":"more"}');
        return parser!(
          JSON.stringify({
            items: [{ externalId: "original", title: "topic", path: "private" }],
            canFork: true,
            canLoad: true,
          }),
        ) as never;
      }
      if (path === `/api/dev-agent/sessions/${sessionId}/queue` && options?.method === "POST") {
        expect(options.body).toBe('{"action":"snapshot"}');
        return parser!(
          JSON.stringify({
            revision: 1,
            paused: false,
            latestSequence: 5,
            status: "Completed",
            items: [
              {
                clientRequestId: inputId,
                prompt: "test",
                model: "x",
                effort: "high",
                mode: "plan",
                native: true,
              },
            ],
          }),
        ) as never;
      }
      if (path === `/api/dev-agent/sessions/${sessionId}/turns` && options?.method === "POST") {
        expect(options.body).toBe(
          JSON.stringify({ clientRequestId: inputId, queueRevision: 1, expectedSequence: 5 }),
        );
        return parser!(
          JSON.stringify({ ...sampleSession, status: "Running", pendingApproval: null }),
        ) as never;
      }
      if (
        path === `/api/dev-agent/sessions/${sessionId}/inputs/${inputId}` &&
        options?.method === "POST"
      ) {
        expect(options.body).toBe('{"answers":[["A","B"]]}');
        return parser!(
          JSON.stringify({ ...sampleSession, status: "Running", pendingApproval: null }),
        ) as never;
      }
      if (
        path === `/api/dev-agent/sessions/${sessionId}/turns/${turnId}/steer` &&
        options?.method === "POST"
      ) {
        expect(options.body).toBe(JSON.stringify({ clientRequestId: inputId, prompt: "continue" }));
        return parser!(
          JSON.stringify({ ...sampleSession, status: "Running", pendingApproval: null }),
        ) as never;
      }
      if (
        path === `/api/dev-agent/sessions/${sessionId}/approvals/ap-1` &&
        options?.method === "POST"
      ) {
        expect(options.body).toBe('{"approved":true}');
        return parser!(
          JSON.stringify({ ...sampleSession, status: "Running", pendingApproval: null }),
        ) as never;
      }
      if (path === `/api/dev-agent/sessions/${sessionId}/events?afterSeq=0`) {
        return parser!(
          JSON.stringify({
            sessionId,
            status: "Running",
            pendingApproval: null,
            latestSequence: 4,
            items: [
              {
                id: "188000000000000901",
                sessionId,
                sequence: 4,
                kind: "assistant",
                content: "All checks passed.",
                payload: { tokens: 42 },
                createdAt: "2026-12-19T12:02:00Z",
              },
            ],
          }),
        ) as never;
      }
      throw new Error(`Unexpected request: ${options?.method} ${path}`);
    });

    const engines = await bridge.engines();
    expect(engines.engines[0]?.executablePath).toBe("/home/hope/.local/bin/agy");
    await bridge.engines({ refresh: true });
    expect(
      vi.mocked(request).mock.calls.some(([url]) => url === "/api/dev-agent/engines?refresh=true"),
    ).toBe(true);

    const projects = await bridge.projects();
    expect(projects[0]?.id).toBe(projectId);

    const gitStatus = await bridge.gitStatus(workspaceId);
    expect(gitStatus.branchName).toBe("main");
    expect(gitStatus.files[0]?.staged).toBe(true);

    granted.add(executeSession);
    await expect(bridge.sourceCandidates(workspaceId, "test", true)).rejects.toMatchObject({
      status: 403,
    });
    await expect(
      bridge.sendTurn(sessionId, { prompt: "go", native: true, references: [reference] }),
    ).rejects.toMatchObject({ status: 403 });
    granted.add("dev.editor/read");
    expect((await bridge.sourceCandidates(workspaceId, "test", true)).items[0]?.changed).toBe(true);
    expect((await bridge.previewSource(workspaceId, target)).reference).toEqual(reference);
    await bridge.discoverEngine(workspaceId, "codex", { refresh: true });
    expect(
      vi
        .mocked(request)
        .mock.calls.some(
          ([url]) =>
            url === `/api/dev-agent/workspaces/${workspaceId}/engines/codex/discover?refresh=true`,
        ),
    ).toBe(true);
    await expect(bridge.inspectWorkspaceFile(workspaceId, "a.png")).rejects.toMatchObject({
      status: 403,
    });
    granted.add("dev.session/read");
    expect((await bridge.inspectWorkspaceFile(workspaceId, "a.png")).hashes).toEqual([
      attachment.sha256,
    ]);
    granted.delete("dev.editor/read");
    await expect(
      bridge.downloadWorkspacePart(workspaceId, "a.png", 0, attachment.sha256),
    ).rejects.toMatchObject({ status: 403 });
    granted.delete("dev.session/read");
    await expect(bridge.listAttachments(workspaceId)).rejects.toMatchObject({ status: 403 });
    await expect(
      bridge.sendTurn(sessionId, {
        native: true,
        prompt: "hi",
        attachments: [{ attachmentId: turnId, kind: "image", revision: attachment.sha256 }],
      }),
    ).rejects.toMatchObject({ status: 403 });
    await expect(bridge.previewQuote(workspaceId, quoteTarget)).rejects.toMatchObject({
      status: 403,
    });
    await expect(
      bridge.sendTurn(sessionId, { native: true, quotes: [quote], prompt: "hi" }),
    ).rejects.toMatchObject({ status: 403 });
    await expect(bridge.organizeSession(sessionId, edit)).rejects.toMatchObject({ status: 403 });
    granted.add("dev.session/read");
    expect(await bridge.inspectAttachment(workspaceId, turnId)).toEqual({
      kind: "sheet",
      sections: ["Sheet 1"],
      count: 1,
    });
    expect(await bridge.listAttachments(workspaceId)).toEqual([attachment]);
    expect((await bridge.previewQuote(workspaceId, quoteTarget)).reference).toEqual(quote);
    expect(await bridge.organizeSession(sessionId, edit)).toMatchObject({
      favorite: true,
      archived: false,
      organizationRevision: 1,
      organizationEdits: ["title", "favorite"],
    });
    expect((await bridge.searchMessages(workspaceId, "确实")).items).toEqual([
      { sessionId, sequence: 17, excerpt: "确实可以" },
    ]);
    const createdSession = await bridge.createSession(workspaceId, {
      engine: "codex",
      prompt: "Hello",
    });
    expect(createdSession.status).toBe("waiting-approval");
    expect(createdSession.pendingApproval?.approvalId).toBe("ap-1");

    expect((await bridge.answerInput(sessionId, inputId, [["A", "B"]])).status).toBe("running");
    expect((await bridge.steerTurn(sessionId, turnId, inputId, "continue")).status).toBe("running");
    expect((await bridge.nativeHistory(workspaceId, "codex", "more")).items).toEqual([
      { externalId: "original", title: "topic", updatedAt: null },
    ]);
    const queue = await bridge.turnQueue(sessionId, { action: "snapshot" });
    expect(queue.items[0]?.clientRequestId).toBe(inputId);
    expect(
      (await bridge.dispatchQueuedTurn(sessionId, inputId, queue.revision, queue.latestSequence))
        .status,
    ).toBe("running");
    granted.add(approveSession);
    const approved = await bridge.approveAction(sessionId, "ap-1", true);
    expect(approved.status).toBe("running");

    const events = await bridge.sessionEvents(sessionId, 0);
    expect(events.nextSeq).toBe(4);
    expect(events.events[0]?.content).toBe("All checks passed.");

    vi.mocked(requestStream).mockImplementation(async (path, _opts, consume) => {
      expect(path).toBe(`/api/dev-agent/sessions/${sessionId}/stream?afterSeq=4`);
      const encoder = new TextEncoder();
      const body = new ReadableStream<Uint8Array>({
        start(controller) {
          controller.enqueue(
            encoder.encode(
              `event: message\ndata: ${JSON.stringify({
                sequence: 5,
                kind: "thinking",
                content: "Verifying workspace...",
                createdAt: "2026-12-19T12:02:05Z",
              })}\n\n`,
            ),
          );
          controller.close();
        },
      });
      return consume(body) as never;
    });

    const { streamId } = await bridge.streamSession(sessionId, 4, "stream-test-1");
    expect(streamId).toBe("stream-test-1");
    await vi.waitFor(() => {
      expect(streamed.some((ev) => ev.type === "done")).toBe(true);
    });
    expect(streamed[0]).toMatchObject({
      streamId: "stream-test-1",
      sessionId,
      type: "event",
      event: { sequence: 5, kind: "thinking", content: "Verifying workspace..." },
    });
  });

  it("supports Git lifecycle remotes, branches, log, stashes, fetch/pull/push and SSH keys with granular permissions", async () => {
    const signal = new AbortController().signal;
    const granted = new Set<string>([readProject]);
    const bridge = createDevWorkbenchBridge({
      signal,
      active: () => true,
      can: (p) => granted.has(p),
    });

    const projectId = "188000000000000101";
    const workspaceId = "188000000000000202";

    await expect(bridge.generateSshKey({ name: "mistyberry_ed25519" })).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
    await expect(
      bridge.gitSaveRemote(projectId, { name: "origin", url: "git@github.com:hope/mistyberry.git" }),
    ).rejects.toMatchObject({ code: "FORBIDDEN", status: 403 });
    await expect(bridge.gitPush(workspaceId, { setUpstream: true })).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });

    vi.mocked(request).mockImplementation(async (path, options, parser) => {
      if (path === "/api/dev-agent/ssh-keys" && options?.method === "GET") {
        return parser!(
          JSON.stringify({
            sshDirectory: "/home/hope/.ssh",
            items: [
              {
                name: "id_ed25519",
                algorithm: "ED25519",
                fingerprint: "SHA256:keyfp",
                comment: "hope@mistyberry",
                publicKey: "ssh-ed25519 AAAAC3Nza hope@mistyberry",
                hasPrivateKey: true,
                updatedAt: "2026-12-20T00:00:00Z",
              },
            ],
            total: 1,
          }),
        ) as never;
      }
      if (path === "/api/dev-agent/ssh-keys" && options?.method === "POST") {
        return parser!(
          JSON.stringify({
            name: "mistyberry_ed25519",
            algorithm: "ED25519",
            fingerprint: "SHA256:newfp",
            comment: "deploy",
            publicKey: "ssh-ed25519 AAAAC3NzaNew deploy",
            hasPrivateKey: true,
            updatedAt: "2026-12-20T00:05:00Z",
          }),
        ) as never;
      }
      if (
        path === `/api/dev-agent/workspaces/${workspaceId}/git/log?limit=20` &&
        options?.method === "GET"
      ) {
        return parser!(
          JSON.stringify({
            branch: "main",
            upstream: "origin/main",
            ahead: 1,
            behind: 0,
            items: [
              {
                hash: "fa2d73d111111111111111111111111111111111",
                shortHash: "fa2d73d",
                parents: [],
                authorName: "hope",
                authorEmail: "hopeyan788@gmail.com",
                committedAt: "2026-12-20T00:00:00Z",
                subject: "初始化提交",
                refs: ["HEAD -> main", "origin/main"],
              },
            ],
          }),
        ) as never;
      }
      if (
        path === `/api/dev-agent/workspaces/${workspaceId}/git/commits/fa2d73d` &&
        options?.method === "GET"
      ) {
        return parser!(
          JSON.stringify({
            hash: "fa2d73d111111111111111111111111111111111",
            shortHash: "fa2d73d",
            parents: [],
            authorName: "hope",
            authorEmail: "hopeyan788@gmail.com",
            committedAt: "2026-12-20T00:00:00Z",
            subject: "初始化提交",
            body: "",
            filesChanged: ["README.md"],
            diff: "diff --git a/README.md b/README.md",
            truncated: false,
          }),
        ) as never;
      }
      if (
        path === `/api/dev-agent/workspaces/${workspaceId}/git/branches` &&
        options?.method === "GET"
      ) {
        return parser!(
          JSON.stringify({
            current: "main",
            items: [
              {
                name: "main",
                isCurrent: true,
                isRemote: false,
                upstream: "origin/main",
                commitShortHash: "fa2d73d",
                checkedOutWorkspacePath: "/srv/demo",
              },
            ],
          }),
        ) as never;
      }
      if (
        path === `/api/dev-agent/workspaces/${workspaceId}/git/checkout` &&
        options?.method === "POST"
      ) {
        return parser!(
          JSON.stringify({
            isGitRepository: true,
            branchName: "feat/git",
            upstream: null,
            headOid: "fa2d73d",
            ahead: 0,
            behind: 0,
            stashCount: 1,
            isClean: true,
            files: [],
          }),
        ) as never;
      }
      if (path === `/api/dev-agent/projects/${projectId}/git/remotes`) {
        return parser!(
          JSON.stringify({
            items: [
              {
                name: "origin",
                fetchUrl: "git@github.com:hope/mistyberry.git",
                pushUrl: "git@github.com:hope/mistyberry.git",
              },
            ],
          }),
        ) as never;
      }
      if (
        path === `/api/dev-agent/projects/${projectId}/git/remotes/upstream` &&
        options?.method === "DELETE"
      ) {
        return parser!(JSON.stringify({ items: [] })) as never;
      }
      if (
        path === `/api/dev-agent/projects/${projectId}/git/test-connection` &&
        options?.method === "POST"
      ) {
        return parser!(
          JSON.stringify({
            reachable: true,
            remoteName: "origin",
            remoteUrl: "git@github.com:hope/mistyberry.git",
            authMode: "local-ssh-key",
            defaultBranch: "main",
            headCount: 3,
            latencyMs: 85,
            message: "连接成功",
          }),
        ) as never;
      }
      if (
        (path === `/api/dev-agent/workspaces/${workspaceId}/git/fetch` ||
          path === `/api/dev-agent/workspaces/${workspaceId}/git/pull` ||
          path === `/api/dev-agent/workspaces/${workspaceId}/git/push`) &&
        options?.method === "POST"
      ) {
        const op = path.split("/").at(-1);
        return parser!(
          JSON.stringify({
            operation: op,
            remoteName: "origin",
            branch: "main",
            summary: "Already up to date.",
            status: {
              isGitRepository: true,
              branchName: "main",
              upstream: "origin/main",
              headOid: "fa2d73d",
              ahead: 0,
              behind: 0,
              stashCount: 0,
              isClean: true,
              files: [],
            },
          }),
        ) as never;
      }
      if (path.startsWith(`/api/dev-agent/workspaces/${workspaceId}/git/stashes`)) {
        return parser!(
          JSON.stringify({
            items: [
              {
                index: 0,
                stashRef: "stash@{0}",
                branch: "main",
                message: "WIP on main",
                createdAt: "2026-12-20T00:10:00Z",
              },
            ],
          }),
        ) as never;
      }
      throw new Error(`Unexpected request: ${options?.method} ${path}`);
    });

    const keys = await bridge.listSshKeys();
    expect(keys.items[0]?.name).toBe("id_ed25519");

    const log = await bridge.gitLog(workspaceId, 20);
    expect(log.ahead).toBe(1);
    expect(log.items[0]?.shortHash).toBe("fa2d73d");

    const detail = await bridge.gitCommitDetail(workspaceId, "fa2d73d");
    expect(detail.filesChanged).toEqual(["README.md"]);

    const branches = await bridge.gitBranches(workspaceId);
    expect(branches.current).toBe("main");

    const remotes = await bridge.gitRemotes(projectId);
    expect(remotes.items[0]?.name).toBe("origin");

    const conn = await bridge.testGitConnection(projectId, { remoteName: "origin" });
    expect(conn.reachable).toBe(true);
    expect(conn.authMode).toBe("local-ssh-key");

    const stashes = await bridge.gitStashes(workspaceId);
    expect(stashes.items[0]?.stashRef).toBe("stash@{0}");

    granted.add(executeSession);
    const checkedOut = await bridge.gitCheckout(workspaceId, {
      branch: "feat/git",
      createNew: true,
    });
    expect(checkedOut.branchName).toBe("feat/git");
    expect(checkedOut.stashCount).toBe(1);

    expect((await bridge.gitFetch(workspaceId, { prune: true })).operation).toBe("fetch");
    expect((await bridge.gitPull(workspaceId, { rebase: true })).operation).toBe("pull");
    expect((await bridge.gitPush(workspaceId, { setUpstream: true })).operation).toBe("push");
    expect((await bridge.gitStashPush(workspaceId, { message: "WIP" })).items).toHaveLength(1);
    expect((await bridge.gitStashApply(workspaceId, { index: 0, pop: true })).items).toHaveLength(
      1,
    );
    expect((await bridge.gitStashDrop(workspaceId, { index: 0 })).items).toHaveLength(1);

    granted.add(manageProject);
    const generated = await bridge.generateSshKey({ name: "mistyberry_ed25519", comment: "deploy" });
    expect(generated.fingerprint).toBe("SHA256:newfp");
    expect(
      (
        await bridge.gitSaveRemote(projectId, {
          name: "origin",
          url: "git@github.com:hope/mistyberry.git",
        })
      ).items,
    ).toHaveLength(1);
    expect((await bridge.gitRemoveRemote(projectId, "upstream")).items).toHaveLength(0);
  });
});
