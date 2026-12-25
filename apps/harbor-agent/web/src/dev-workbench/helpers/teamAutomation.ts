import type { DesktopDevGoal, DesktopDevSession, DesktopDevTeam } from "@harbor/desktop-sdk";
import { createRequestId } from "./turnSubmission";
import { readTeam, teamSnapshot, teamStop, type TeamApi, type TeamMember } from "./worktreeTeam";

interface OnlineRun {
  members: readonly TeamMember[];
  selected: readonly string[];
  limit: number;
  team: DesktopDevTeam;
  signal: AbortSignal;
  reload: () => Promise<DesktopDevTeam | undefined>;
  accepted: (session: DesktopDevSession, count: number) => Promise<void>;
  progress: (member: TeamMember, goal: DesktopDevGoal) => void;
}

export function automaticStop(row: TeamMember, members: readonly TeamMember[]) {
  if (
    members.some(
      ({ session, goal, queued }) =>
        queued ||
        goal.scheduledFor ||
        session.status === "running" ||
        session.status === "waiting-approval" ||
        session.pendingApproval ||
        goal.status === "running" ||
        goal.status === "approval",
    )
  )
    return "团队有在途轮次、待办审批、待发指令或预约";
  if (row.goal.status === "paused") return "目标已暂停，请先手动推进";
  if (!row.session.model) return "请先在会话中明确模型";
  return teamStop(row, members);
}

function checkRoster(team: DesktopDevTeam | undefined, run: OnlineRun, count: number) {
  const expected = run.team;
  if (
    !team ||
    team.unavailable ||
    team.paused ||
    team.projectId !== expected.projectId ||
    team.revision !== expected.revision + count ||
    team.usedTurns !== expected.usedTurns + count ||
    team.maxTurns !== expected.maxTurns ||
    team.usedTurns >= team.maxTurns ||
    team.members.length !== run.members.length ||
    team.members.some((row, index) => {
      const slot = run.members[index]!.slot;
      return (
        slot.projectId !== team.projectId ||
        row.sessionId !== slot.sessionId ||
        row.workspaceId !== slot.workspaceId ||
        row.engine !== slot.engine ||
        row.after !== slot.after
      );
    })
  )
    throw new Error("团队已暂停、已变化或额度不足，请重新核对");
  return team.revision;
}

async function waitForResult(api: TeamApi, row: TeamMember, run: OnlineRun) {
  const { signal } = run;
  for (;;) {
    signal.throwIfAborted();
    const state = await api.sessionGoal(row.slot.sessionId, { action: "snapshot" });
    signal.throwIfAborted();
    if (
      state.sessionId !== row.slot.sessionId ||
      state.revision !== row.goal.revision + 1 ||
      state.usedTurns !== row.goal.usedTurns + 1 ||
      state.latestSequence <= row.goal.latestSequence ||
      state.objective !== row.goal.objective ||
      state.criterion !== row.goal.criterion ||
      state.maxTurns !== row.goal.maxTurns ||
      state.minutes !== row.goal.minutes ||
      (row.goal.deadline && state.deadline !== row.goal.deadline) ||
      state.scheduledFor
    )
      throw new Error("目标或轮次已变化，请重新核对");
    run.progress(row, state);
    if (state.status !== "running") return state;
    if (state.deadline && Date.parse(state.deadline) <= Date.now())
      throw new Error("目标已到截止时间，请在原会话检查在途轮次");
    await new Promise<void>((resolve) => {
      const timer = setTimeout(done, 2500);
      function done() {
        clearTimeout(timer);
        signal.removeEventListener("abort", done);
        resolve();
      }
      signal.addEventListener("abort", done, { once: true });
      if (signal.aborted) done();
    });
  }
}

export async function runOnlineTeam(api: TeamApi, run: OnlineRun) {
  const { team, limit, signal } = run;
  let members = run.members;
  const order = members
    .filter((row) => run.selected.includes(row.slot.sessionId))
    .map((row) => row.slot.sessionId);
  if (
    !Number.isInteger(limit) ||
    limit < 1 ||
    limit > team.maxTurns - team.usedTurns ||
    !order.length ||
    order.length !== run.selected.length ||
    members.some((row) => order.includes(row.slot.sessionId) && automaticStop(row, members))
  )
    throw new Error("请核对可推进的成员和轮次上限");
  const slots = members.map((row) => row.slot);
  let initializing: string | undefined;
  for (let count = 0; count < limit; count++) {
    signal.throwIfAborted();
    const revision = checkRoster(await run.reload(), run, count);
    signal.throwIfAborted();
    const latest = await readTeam(api, slots);
    signal.throwIfAborted();
    if (initializing) {
      const newThread = latest.find((entry) => entry.slot.sessionId === initializing)?.session
        .externalSessionId;
      if (newThread)
        members = members.map((entry) =>
          entry.slot.sessionId === initializing
            ? { ...entry, session: { ...entry.session, externalSessionId: newThread } }
            : entry,
        );
    }
    const id = order[count % order.length]!;
    const row = latest.find((item) => item.slot.sessionId === id);
    if (!row || teamSnapshot(latest) !== teamSnapshot(members) || automaticStop(row, latest))
      throw new Error("成员、模型、目标或 Git 状态已变化，请刷新并重新确认");
    const sent = await api.advanceGoal(
      id,
      createRequestId(),
      row.goal.revision,
      row.goal.latestSequence,
      true,
      revision,
    );
    if (
      sent.id !== id ||
      sent.engine !== row.slot.engine ||
      sent.projectId !== team.projectId ||
      sent.workspaceId !== row.slot.workspaceId ||
      sent.model !== row.session.model ||
      (row.session.externalSessionId && sent.externalSessionId !== row.session.externalSessionId)
    )
      throw new Error("返回的会话不匹配，请核对受理状态");
    await run.accepted(sent, count + 1);
    signal.throwIfAborted();
    if (count + 1 === limit) return;
    const result = await waitForResult(api, row, run);
    if (result.status !== "next") return result.status;
    initializing = !sent.externalSessionId && !row.session.externalSessionId ? id : undefined;
    members = latest.map((item) =>
      item === row
        ? {
            ...item,
            goal: result,
            session: {
              ...item.session,
              status: "completed",
              externalSessionId: sent.externalSessionId ?? item.session.externalSessionId,
            },
          }
        : item,
    );
  }
}
