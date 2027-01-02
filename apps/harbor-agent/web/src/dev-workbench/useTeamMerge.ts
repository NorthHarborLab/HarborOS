import { computed, onScopeDispose, ref, shallowRef, watch } from "vue";
import type {
  DesktopDevMerge,
  DesktopDevTeam,
  DesktopDevWorkbench,
  DesktopDevWorkspace,
} from "@mistyberry/desktop-sdk";
import { formatErrorMessage } from "./helpers/validationAndState";

export interface MergeOptions {
  api: Pick<DesktopDevWorkbench, "workspaces" | "mergeTeam">;
  team: DesktopDevTeam;
  custom: boolean;
}

export function useTeamMerge(
  { api, team, custom }: MergeOptions,
  merged: (workspaceId: string) => void,
) {
  const sources = shallowRef<DesktopDevWorkspace[]>([]);
  const spaces = shallowRef<DesktopDevWorkspace[]>([]);
  const source = ref("");
  const target = ref("");
  const targets = computed(() => spaces.value.filter((w) => w.id !== source.value));
  const preview = shallowRef<DesktopDevMerge>();
  const approved = ref(false);
  const busy = ref(false);
  const error = ref("");
  const finished = computed(() => preview.value?.outcome === "merged");
  const valid = computed(
    () =>
      sources.value.some((row) => row.id === source.value) &&
      targets.value.some((row) => row.id === target.value),
  );
  const disabled = computed(
    () =>
      busy.value || !valid.value || (!!preview.value && (!preview.value.ticket || !approved.value)),
  );
  let generation = 0;
  onScopeDispose(() => {
    generation++;
  });
  function forget() {
    generation++;
    preview.value = undefined;
    approved.value = false;
    error.value = "";
  }
  watch(
    source,
    () => {
      if (!targets.value.some((row) => row.id === target.value))
        target.value = targets.value[0]?.id ?? "";
    },
    { flush: "sync" },
  );
  watch([source, target], forget, { flush: "sync" });
  function reset() {
    if (busy.value || finished.value) return;
    forget();
    source.value = (sources.value.find((w) => !w.isPrimary) ?? sources.value[0])?.id ?? "";
    target.value = targets.value[0]?.id ?? "";
  }
  async function load() {
    if (busy.value || finished.value) return;
    forget();
    const token = generation;
    busy.value = true;
    try {
      const rows = await api.workspaces(team.projectId);
      if (token !== generation) return;
      const ids = new Set(team.members.map((row) => row.workspaceId));
      const available = rows.filter(
        (w) => w.projectId === team.projectId && w.existsOnDisk && w.worktreePath,
      );
      sources.value = available.filter((w) => ids.has(w.id));
      spaces.value = available
        .filter((w) => w.isPrimary || ids.has(w.id))
        .sort((a, b) => Number(b.isPrimary) - Number(a.isPrimary));
      busy.value = false;
      reset();
      if (!valid.value) error.value = "请先为团队添加另一个可用的 Git 工作树。";
    } catch (e) {
      if (token === generation) error.value = formatErrorMessage(e, "无法读取项目工作树");
    } finally {
      busy.value = false;
    }
  }
  function refreshPreview() {
    if (busy.value || finished.value || !valid.value) return;
    forget();
    return submit();
  }
  async function submit() {
    if (disabled.value) return;
    const token = generation;
    const ticket = preview.value?.ticket;
    const pair = {
      sourceWorkspaceId: source.value,
      targetWorkspaceId: target.value,
      revision: team.revision,
      custom,
    };
    busy.value = true;
    error.value = "";
    approved.value = false;
    try {
      const result = await api.mergeTeam(
        team.projectId,
        ticket ? { ...pair, action: "merge", ticket } : { ...pair, action: "preview" },
      );
      if (token !== generation) return;
      if (
        result.projectId !== team.projectId ||
        result.sourceWorkspaceId !== pair.sourceWorkspaceId ||
        result.targetWorkspaceId !== pair.targetWorkspaceId ||
        result.revision !== team.revision + (ticket ? 1 : 0) ||
        (result.outcome === "merged") !== !!ticket
      )
        throw new Error("团队版本或合并目标已变化");
      preview.value = result;
      if (ticket) merged(result.targetWorkspaceId);
    } catch (e) {
      if (token !== generation) return;
      preview.value = undefined;
      error.value =
        formatErrorMessage(e, "无法核对分支") +
        (ticket ? "。请检查目标分支历史和工作区状态，再返回团队刷新。" : "");
    } finally {
      busy.value = false;
    }
  }
  return {
    sources,
    source,
    target,
    targets,
    preview,
    approved,
    finished,
    busy,
    error,
    disabled,
    reset,
    refreshPreview,
    submit,
    load,
  };
}
