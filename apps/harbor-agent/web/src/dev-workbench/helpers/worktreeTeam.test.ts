import { turnSignalFixture } from "./turnSignalFixture";
import type {
  DesktopDevGitStatus,
  DesktopDevSession,
  DesktopDevGoal,
  DesktopDevGitFileStatus,
} from "@mistyberry/desktop-sdk";
import { runOnlineTeam } from "./teamAutomation";
import { effectScope, h, nextTick, type SetupContext, type VNode } from "vue";
import { renderToString } from "vue/server-renderer";
import TeamAutomation from "../components/TeamAutomation.vue";
import { agentFeedback } from "../agentFeedback";
import { useProjectTeam } from "../useProjectTeam";
import { it, expect, vi } from "vitest";
import {
  checkTeam,
  conflicts,
  readTeam,
  sendTeamTurn,
  teamStop,
  type TeamSlot,
  type TeamApi,
} from "./worktreeTeam";
const interact = vi.hoisted(() => vi.fn<(context: SetupContext) => Promise<void>>());
vi.mock("@mistyberry/desktop-sdk/ui/FormModal.vue", () => ({
  default: {
    inheritAttrs: false,
    async setup(_: unknown, context: SetupContext) {
      await interact(context);
      return () => context.slots.default?.();
    },
  },
}));
const slots: TeamSlot[] = [
  { projectId: "11", workspaceId: "21", sessionId: "31", engine: "codex" },
  { projectId: "11", workspaceId: "22", sessionId: "32", engine: "agy", after: "31" },
];
function fixture() {
  const sessions = slots.map(
    (slot) =>
      ({
        ...slot,
        id: slot.sessionId,
        status: "completed",
        model: "base",
        title: "团队",
        externalSessionId: null,
        effort: "low",
        mode: "plan",
        pendingApproval: null,
        lastError: null,
        latestSequence: 7,
        lastSequence: 7,
        ownerAccountId: "91",
        createdAt: "",
        updatedAt: "",
      }) as DesktopDevSession,
  );
  const goals = slots.map(
    (slot, index) =>
      ({
        sessionId: slot.sessionId,
        objective: "任务",
        criterion: "检查",
        revision: 2,
        latestSequence: 7,
        status: index ? "ready" : "complete",
      }) as DesktopDevGoal,
  );
  const workspaces = slots.map((slot, i) => ({
    id: slot.workspaceId,
    projectId: "11",
    existsOnDisk: true,
    worktreePath: "/tmp/" + i,
    name: "分支" + i,
    isPrimary: i === 0,
    branchName: "b" + i,
    createdAt: "",
  }));
  const git = workspaces.map(
    (space) =>
      ({
        workspaceId: space.id,
        branchName: space.branchName,
        worktreePath: space.worktreePath,
        isGitRepository: true,
        headOid: "sha",
        branch: space.branchName,
        upstream: null,
        ahead: 0,
        behind: 0,
        stashCount: 0,
        files: [],
        isClean: true,
      }) as DesktopDevGitStatus,
  );
  const advanceGoal = vi.fn(async () => sessions[1]!);
  const api: TeamApi = {
    ...turnSignalFixture().api,
    sessions: async () => sessions,
    workspaces: async () => workspaces,
    sessionGoal: async (id) => ({ ...goals.find((g) => g.sessionId === id)! }),
    gitStatus: async (id) => structuredClone(git.find((g) => g.workspaceId === id)!),
    advanceGoal,
    turnQueue: async (id) => ({
      revision: 0,
      paused: false,
      items: [],
      status: "completed",
      latestSequence: goals.find((g) => g.sessionId === id)!.latestSequence,
    }),
  };
  return { api, advanceGoal, goals, workspaces, git, sessions };
}
it("按原版本和游标只推进确认过的成员", async () => {
  const { api, advanceGoal } = fixture();
  const team = await readTeam(api, slots);
  await sendTeamTurn(api, team, "32", () => true, 3);
  expect(advanceGoal).toHaveBeenCalledTimes(1);
  expect(advanceGoal).toHaveBeenCalledWith("32", expect.any(String), 2, 7, false, 3);
});
it.each([
  "dependency",
  "approval",
  "queue",
  "budget",
  "permission",
  "stale",
  "git",
  "workspace",
  "archive",
  "custom",
  "changed",
  "scheduled",
])("阻止异常推进 %s", async (reason) => {
  const { api, advanceGoal, goals, workspaces, git, sessions } = fixture();
  if (reason === "dependency") goals[0]!.status = "review";
  if (reason === "approval") goals[1]!.status = "approval";
  if (reason === "budget") goals[1]!.status = "limit";
  if (reason === "scheduled") goals[1]!.scheduledFor = "2028-01-01T12:00:00Z";
  const team = await readTeam(api, slots);
  if (reason === "queue") team[1]!.queued++;
  if (reason === "stale") goals[0]!.revision++;
  if (reason === "changed") sessions[1] = { ...sessions[1]!, model: "other" };
  if (reason === "git") git[1]!.headOid = "changed";
  if (reason === "workspace") workspaces[1]!.worktreePath = workspaces[0]!.worktreePath;
  if (reason === "archive") sessions[1]!.archived = true;
  if (reason === "custom") sessions[1]!.engine = "custom";
  let calls = 0;
  await expect(
    sendTeamTurn(api, team, "32", () => ++calls === 1 || reason !== "permission", 3),
  ).rejects.toThrow();
  expect(advanceGoal).not.toHaveBeenCalled();
});
it("提示重命名源路径以及未解决冲突，处理后解除", async () => {
  const { api, git } = fixture();
  git[0]!.files = [{ path: "a", originalPath: "shared" } as DesktopDevGitFileStatus];
  git[1]!.files = [{ path: "shared", conflicted: true } as DesktopDevGitFileStatus];
  const team = await readTeam(api, slots);
  expect(conflicts(team)).toHaveLength(2);
  expect(teamStop(team[1]!, team)).toContain("冲突");
  git[1]!.files = [];
  expect(conflicts(await readTeam(api, slots))).toEqual([]);
});
it("限制项目、工作树、依赖顺序及人数", () => {
  expect(() => checkTeam([slots[1]!])).toThrow();
  for (const patch of [
    { projectId: "12" },
    { workspaceId: "21" },
    { sessionId: "31" },
    { after: "32" },
  ])
    expect(() => checkTeam([slots[0]!, { ...slots[1]!, ...patch }])).toThrow();
  expect(() => checkTeam(Array(5).fill(slots[0]))).toThrow();
});

async function online() {
  const { api, sessions, goals, git } = fixture();
  const members = slots.map((row) => ({ ...row, after: undefined }));
  for (const goal of goals)
    Object.assign(goal, { status: "ready", maxTurns: 5, usedTurns: 0, minutes: 5, deadline: null });
  const team = {
    projectId: "11",
    revision: 6,
    maxTurns: 6,
    usedTurns: 2,
    members,
    paused: false,
    unavailable: false,
  };
  const current = structuredClone(team);
  const controller = new AbortController();
  const advance = vi.fn<TeamApi["advanceGoal"]>(async (id) => {
    const goal = goals.find((row) => row.sessionId === id)!;
    goal.latestSequence += 4;
    goal.revision++;
    goal.usedTurns++;
    goal.status = "next";
    current.usedTurns++;
    current.revision++;
    return sessions.find((session) => session.id === id)!;
  });
  api.advanceGoal = advance;
  const run = {
    members: await readTeam(api, members),
    team,
    limit: 3,
    selected: ["32", "31"],
    signal: controller.signal,
    reload: async () => structuredClone(current),
    accepted: vi.fn(async () => {}),
    progress: vi.fn(),
  };
  return { run, api, current, goals, advance, sessions, git, controller };
}

it("离线确认时提示并保留选择，恢复联网后仍需手动确认", async () => {
  const { api, run, advance } = await online();
  const scope = effectScope();
  const book = scope.run(() => useProjectTeam({ projectTeam: async () => run.team }, () => false))!;
  await book.load(run.team.projectId);
  const browser = new EventTarget();
  const network = { onLine: false };
  vi.stubGlobal("window", browser);
  vi.stubGlobal("navigator", network);
  vi.stubGlobal("document", { hidden: false });
  const tipWarning = vi.spyOn(agentFeedback.tip, "warning").mockResolvedValue(undefined);
  try {
    interact.mockImplementationOnce(async ({ attrs, slots }) => {
      const confirm = attrs.onConfirm as () => Promise<void>;
      function nodes(items: VNode[]): VNode[] {
        return items.flatMap((item) => [
          item,
          ...(Array.isArray(item.children) ? nodes(item.children as VNode[]) : []),
        ]);
      }
      const fields = nodes(slots.default!()).filter((item) => item.type === "input");
      fields.find((item) => item.props?.type === "number")!.props!["onUpdate:modelValue"](1);
      fields.find((item) => item.props?.value === "32")!.props!["onUpdate:modelValue"](["32"]);
      await confirm();
      expect(tipWarning).toHaveBeenCalledWith(expect.stringContaining("恢复联网后重新确认"));
      network.onLine = true;
      browser.dispatchEvent(new Event("online"));
      await nextTick();
      expect(advance).not.toHaveBeenCalled();
      await confirm();
    });
    await renderToString(
      h(TeamAutomation, {
        api,
        members: run.members,
        team: run.team,
        book,
        automatic: false,
        onSent: vi.fn(),
      }),
    );
    expect(advance).toHaveBeenCalledExactlyOnceWith("32", expect.any(String), 2, 7, true, 6);
  } finally {
    tipWarning.mockRestore();
    scope.stop();
    vi.unstubAllGlobals();
  }
});

it("按名单顺序轮流推进，逐轮使用最新游标和团队版本", async () => {
  const { api, run, advance } = await online();
  await runOnlineTeam(api, run);
  expect(advance.mock.calls).toEqual([
    ["31", expect.any(String), 2, 7, true, 6],
    ["32", expect.any(String), 2, 7, true, 7],
    ["31", expect.any(String), 3, 11, true, 8],
  ]);
  expect(new Set(advance.mock.calls.map((call) => call[1])).size).toBe(3);
  expect(run.accepted).toHaveBeenCalledTimes(3);
});

it("只授权选中成员，首次建立原生会话后可续发", async () => {
  const { api, run, advance, sessions } = await online();
  run.selected = ["31"];
  run.accepted.mockImplementationOnce(async () => {
    sessions[0] = { ...sessions[0]!, externalSessionId: "new" };
  });
  await runOnlineTeam(api, run);
  expect(advance.mock.calls.map((call) => call[0])).toEqual(["31", "31", "31"]);
});

it.each([
  "review",
  "failed",
  "approval",
  "paused",
  "blocked",
  "limit",
  "expired",
  "complete",
] as const)("结果 %s 需要用户核对，不自动切换到下一成员", async (status) => {
  const { api, run, advance, goals } = await online();
  run.accepted.mockImplementationOnce(async () => {
    goals[0]!.status = status;
  });
  expect(await runOnlineTeam(api, run)).toBe(status);
  expect(advance).toHaveBeenCalledTimes(1);
});

it.each([
  "team",
  "pause",
  "revoked",
  "git",
  "goal",
  "model",
  "thread",
  "concurrent",
  "stop",
  "error",
  "approval",
  "scheduled",
  "owner",
])("受理后遇到 %s 停止，不重试", async (reason) => {
  const { api, run, current, goals, git, sessions, controller, advance } = await online();
  run.accepted.mockImplementationOnce(async () => {
    if (reason === "team") current.revision++;
    if (reason === "pause") current.paused = true;
    if (reason === "revoked") current.unavailable = true;
    if (reason === "git") git[1]!.headOid = "new";
    if (reason === "goal") goals[0]!.objective = "another";
    if (reason === "concurrent") goals[0]!.revision++;
    if (reason === "model") sessions[1] = { ...sessions[1]!, model: "new" };
    if (reason === "thread") sessions[1] = { ...sessions[1]!, externalSessionId: "new" };
    if (reason === "owner") sessions[1] = { ...sessions[1]!, ownerAccountId: "new" };
    if (reason === "approval") sessions[1] = { ...sessions[1]!, status: "waiting-approval" };
    if (reason === "scheduled") goals[1]!.scheduledFor = "later";
    if (reason === "stop") controller.abort();
    if (reason === "error") throw new Error("connection lost");
  });
  await expect(runOnlineTeam(api, run)).rejects.toThrow();
  expect(advance).toHaveBeenCalledTimes(1);
});

it.each(["empty", "duplicate", "unknown", "limit", "paused", "peer", "dependency", "cancel"])(
  "启动前拒绝 %s",
  async (reason) => {
    const { api, run, controller, advance } = await online();
    if (reason === "empty") run.selected = [];
    if (reason === "duplicate") run.selected = ["31", "31"];
    if (reason === "unknown") run.selected = ["90"];
    if (reason === "limit") run.limit = 5;
    if (reason === "paused") run.members[0]!.goal.status = "paused";
    if (reason === "peer") run.members[0]!.queued = 1;
    if (reason === "dependency") run.members[1]!.slot.after = "31";
    if (reason === "cancel")
      run.reload = async () => {
        controller.abort();
        return run.team;
      };
    await expect(runOnlineTeam(api, run)).rejects.toThrow();
    expect(advance).not.toHaveBeenCalled();
  },
);

it("等待进行中的目标时可即时停止，既不重试也不发送下一位", async () => {
  const { api, run, advance, controller, goals } = await online();
  run.accepted.mockImplementationOnce(async () => {
    goals[0]!.status = "running";
  });
  run.progress.mockImplementationOnce(() => queueMicrotask(() => controller.abort()));
  await expect(runOnlineTeam(api, run)).rejects.toThrow();
  expect(advance).toHaveBeenCalledTimes(1);
});
