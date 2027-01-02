import { computed, onScopeDispose, ref, shallowRef } from "vue";
import type {
  DesktopDevTeam,
  DesktopDevTeamCommand,
  DesktopDevTeamMember,
  DesktopDevWorkbench,
} from "@mistyberry/desktop-sdk";
import { checkTeam, type TeamSlot } from "./helpers/worktreeTeam";

function members(rows: DesktopDevTeamMember[]): DesktopDevTeamMember[] {
  return rows.map(({ workspaceId, sessionId, engine, after }) => ({
    sessionId,
    workspaceId,
    engine,
    ...(after ? { after } : {}),
  }));
}
export function useProjectTeam(
  api: Pick<DesktopDevWorkbench, "projectTeam">,
  custom: () => boolean,
) {
  const saved = shallowRef<DesktopDevTeam>();
  const slots = shallowRef<TeamSlot[]>([]);
  const limit = ref(4);
  let generation = 0;
  const dirty = computed(() => {
    const source = saved.value;
    if (!source) return slots.value.length > 0;
    return (
      limit.value !== (source.maxTurns || 4) ||
      JSON.stringify(members(slots.value)) !== JSON.stringify(members(source.members))
    );
  });
  const stop = computed(() => {
    if (saved.value?.unavailable) return "成员不可用，请核对权限、归档和会话目标";
    if (dirty.value || !saved.value?.maxTurns) return "请先保存团队";
    if (saved.value.paused) return "团队已暂停";
    if (saved.value.usedTurns >= saved.value.maxTurns) return "团队轮次已用完";
    return "";
  });
  function reset() {
    generation++;
    saved.value = undefined;
    slots.value = [];
    limit.value = 4;
  }
  onScopeDispose(reset);
  async function request(id: string, command: DesktopDevTeamCommand, preserve = false) {
    const token = ++generation;
    const result = await api.projectTeam(id, command);
    if (token !== generation || result.projectId !== id) throw new Error("团队或访问权限已变化");
    if (preserve && saved.value?.projectId === id && dirty.value) {
      if (result.revision !== saved.value.revision || result.unavailable)
        throw new Error("团队已变化，请重新读取已保存的名单");
      return;
    }
    saved.value = result;
    limit.value = result.maxTurns || 4;
    slots.value = result.members.map((row) => ({ ...row, projectId: id }));
  }
  async function load(id: string, preserve = true) {
    if (preserve && dirty.value && saved.value?.projectId !== id)
      throw new Error("当前项目有未保存的团队修改，请先保存或放弃修改");
    await request(id, { action: "snapshot", custom: custom() }, preserve);
  }
  async function invite(slot: TeamSlot) {
    await load(slot.projectId);
    if (saved.value?.unavailable) throw new Error("团队成员不可用，请打开团队核对");
    if (slots.value.some((item) => item.sessionId === slot.sessionId)) return;
    const next = [...slots.value, slot];
    checkTeam(next);
    slots.value = next;
  }
  async function change(action: "save" | "pause" | "resume" | "clear") {
    const snapshot = saved.value;
    if (!snapshot) throw new Error("请先读取项目团队");
    const { revision, projectId } = snapshot;
    const flags = { revision, custom: custom() };
    if (action === "save") {
      checkTeam(slots.value);
      if (
        !Number.isInteger(limit.value) ||
        limit.value < Math.max(1, snapshot.usedTurns) ||
        limit.value > 32
      )
        throw new Error("团队上限应为 1 至 32 的整数，不能低于已用轮次");
      return request(projectId, {
        action,
        ...flags,
        members: members(slots.value),
        maxTurns: limit.value,
      });
    }
    if (action !== "clear" && dirty.value) throw new Error("请先保存或放弃修改");
    return request(projectId, { action, ...flags });
  }
  return { slots, saved, limit, dirty, stop, reset, load, invite, change };
}
export type ProjectTeam = ReturnType<typeof useProjectTeam>;
