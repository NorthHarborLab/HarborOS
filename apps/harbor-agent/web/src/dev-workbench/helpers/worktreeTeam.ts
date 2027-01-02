import type {
  DesktopDevWorkbench,
  DesktopDevTask,
  DesktopDevGitStatus,
  DesktopDevGoal,
  DesktopDevSession,
} from "@mistyberry/desktop-sdk";
import type { TurnStream } from "./turnSignal";
import { createRequestId } from "./turnSubmission";

export type TeamApi = TurnStream &
  Pick<
    DesktopDevWorkbench,
    "workspaces" | "sessions" | "gitStatus" | "sessionGoal" | "turnQueue" | "advanceGoal"
  >;
export type TeamSlot = Pick<
  DesktopDevTask,
  "projectId" | "workspaceId" | "sessionId" | "engine"
> & { after?: string };
export interface TeamMember {
  slot: TeamSlot;
  session: DesktopDevSession;
  workspace: string;
  git: DesktopDevGitStatus;
  goal: DesktopDevGoal;
  queued: number;
}

export function checkTeam(slots: readonly TeamSlot[]) {
  if (!slots.length || slots.length > 4) throw new Error("每个团队可选择 1 到 4 个会话");
  const seen = new Set<string>();
  const spaces = new Set<string>();
  for (const slot of slots) {
    if (slot.projectId !== slots[0]!.projectId) throw new Error("请选择同一项目中的会话");
    if (seen.has(slot.sessionId) || spaces.has(slot.workspaceId))
      throw new Error("每个工作区只能选择一个会话，请在独立工作树中创建其他成员");
    if (slot.after && !seen.has(slot.after))
      throw new Error("依赖的前置成员已移除，请重新选择依赖");
    seen.add(slot.sessionId);
    spaces.add(slot.workspaceId);
  }
}

export async function readTeam(api: TeamApi, slots: readonly TeamSlot[]): Promise<TeamMember[]> {
  checkTeam(slots);
  const spaces = await api.workspaces(slots[0]!.projectId);
  const paths = new Set<string>();
  return Promise.all(
    slots.map(async (slot) => {
      const workspace = spaces.find(
        (row) => row.id === slot.workspaceId && row.projectId === slot.projectId,
      );
      if (!workspace?.existsOnDisk || !workspace.worktreePath || paths.has(workspace.worktreePath))
        throw new Error("需要存在于磁盘且路径不同的工作树，请核对项目工作区");
      paths.add(workspace.worktreePath);
      const sessions = await api.sessions(slot.workspaceId);
      const session = sessions.find(
        (row) =>
          row.workspaceId === slot.workspaceId &&
          row.projectId === slot.projectId &&
          row.id === slot.sessionId,
      );
      if (!session || session.archived || session.engine !== slot.engine)
        throw new Error("成员会话已变化或不可用，请重新选择");
      const goal = await api.sessionGoal(slot.sessionId, { action: "snapshot" });
      if (goal.sessionId !== slot.sessionId || !goal.objective || !goal.criterion)
        throw new Error("请先为每个成员保存会话目标");
      const [queue, git] = await Promise.all([
        api.turnQueue(slot.sessionId, { action: "snapshot" }),
        api.gitStatus(slot.workspaceId),
      ]);
      if (queue.latestSequence !== goal.latestSequence)
        throw new Error("成员刚有新进展，请刷新后核对");
      if (
        !git.isGitRepository ||
        git.workspaceId !== workspace.id ||
        git.worktreePath !== workspace.worktreePath ||
        !git.branchName ||
        !git.headOid
      )
        throw new Error("成员工作树或分支不可用，请检查 Git 状态");
      return {
        slot: { ...slot },
        session,
        workspace: workspace.name,
        git,
        goal,
        queued: queue.items.length,
      };
    }),
  );
}

export function conflicts(members: readonly TeamMember[]) {
  const branches = new Set<string>();
  const touched = new Map<string, string>();
  const issues = new Set<string>();
  for (const { slot, git } of members) {
    const branch = git.branchName!;
    if (branches.has(branch)) issues.add("分支重复 · " + branch);
    branches.add(branch);
    if (!git.isClean && !git.files.length) issues.add("无法核对修改 · " + branch);
    for (const file of git.files) {
      if (file.conflicted) issues.add("未解决冲突 · " + branch + " · " + file.path);
      for (const path of [file.originalPath, file.path]) {
        if (!path) continue;
        if (touched.has(path) && touched.get(path) !== slot.workspaceId)
          issues.add("多个工作树修改 · " + path);
        touched.set(path, slot.workspaceId);
      }
    }
  }
  return Array.from(issues);
}

export function teamStop(member: TeamMember, members: readonly TeamMember[]) {
  if (members.length < 2) return "再加入一个工作树的会话";
  if (conflicts(members).length) return "先处理工作树冲突";
  if (
    member.slot.after &&
    members.find((row) => row.slot.sessionId === member.slot.after)?.goal.status !== "complete"
  )
    return "等待前置成员确认达标";
  if (member.queued) return "请先处理待发指令";
  if (member.goal.scheduledFor || !["ready", "next", "paused"].includes(member.goal.status))
    return "请在原会话核对进度";
  return "";
}

export function teamSnapshot(members: readonly TeamMember[]) {
  return JSON.stringify(
    members.map(({ slot, goal, session, git, queued }) => [
      slot,
      goal,
      session.ownerAccountId,
      session.externalSessionId,
      session.model,
      session.effort,
      session.status,
      git,
      queued,
    ]),
  );
}

export async function sendTeamTurn(
  api: TeamApi,
  members: readonly TeamMember[],
  id: string,
  active: () => boolean,
  revision: number,
) {
  const selected = members.find((row) => row.slot.sessionId === id);
  if (
    !Number.isInteger(revision) ||
    revision < 1 ||
    !selected ||
    teamStop(selected, members) ||
    !active()
  )
    throw new Error("尚未满足推进条件");
  const latest = await readTeam(
    api,
    members.map((member) => member.slot),
  );
  if (!active() || teamSnapshot(latest) !== teamSnapshot(members))
    throw new Error("授权、成员进度或工作树状态发生变化，请刷新并重新确认");
  return api.advanceGoal(
    id,
    createRequestId(),
    selected.goal.revision,
    selected.goal.latestSequence,
    false,
    revision,
  );
}
