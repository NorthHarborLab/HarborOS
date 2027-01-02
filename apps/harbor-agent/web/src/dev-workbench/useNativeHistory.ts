import type {
  DesktopDevEngineKind,
  DesktopDevHistoryConnect,
  DesktopDevHistoryPage,
  DesktopDevHistoryPreview,
  DesktopDevSession,
  DesktopDevWorkbench,
} from "@mistyberry/desktop-sdk";
import { computed, onScopeDispose, ref, shallowRef } from "vue";
import { formatErrorMessage, isConflictError } from "./helpers/validationAndState";
import { createRequestId } from "./helpers/turnSubmission";

export type NativeHistoryApi = Pick<
  DesktopDevWorkbench,
  "nativeHistory" | "previewHistory" | "connectHistory"
>;
export function useNativeHistory(
  api: NativeHistoryApi,
  workspaceId: string,
  initial: DesktopDevEngineKind,
  opened: (session: DesktopDevSession) => void,
) {
  const engine = ref(initial);
  const page = shallowRef<DesktopDevHistoryPage>();
  const preview = shallowRef<DesktopDevHistoryPreview>();
  const selected = ref("");
  const cursors = ref<string[]>([]);
  const cursor = computed(() => cursors.value.at(-1));
  const loading = ref(false);
  const saving = ref(false);
  const issue = ref("");
  const action = ref<"import" | "fork">("import");
  const through = ref("");
  const attempts = new Map<string, string>();
  let generation = 0;
  const points = computed(() => {
    const rows = preview.value?.messages ?? [];
    const seen = new Set<string>();
    return rows.flatMap((message) => {
      if (!message.turnId || seen.has(message.turnId)) return [];
      seen.add(message.turnId);
      return [{ id: message.turnId, label: message.text.trim().slice(0, 54) }];
    });
  });
  function clearPreview() {
    preview.value = undefined;
    selected.value = "";
    through.value = "";
    action.value = "import";
    issue.value = "";
  }
  async function load(nextEngine = engine.value, trail: string[] = []) {
    if (saving.value) return;
    const ticket = ++generation;
    loading.value = true;
    clearPreview();
    page.value = undefined;
    engine.value = nextEngine;
    cursors.value = trail;
    try {
      const result = await api.nativeHistory(workspaceId, nextEngine, trail.at(-1));
      if (generation !== ticket) return;
      if (result.nextCursor && trail.includes(result.nextCursor))
        throw new Error("分页游标重复，请刷新列表");
      page.value = result;
    } catch (error) {
      if (generation === ticket) issue.value = formatErrorMessage(error, "无法加载原生历史");
    } finally {
      if (generation === ticket) loading.value = false;
    }
  }
  function move(direction: 1 | -1) {
    if (direction < 0 && cursors.value.length)
      return load(engine.value, cursors.value.slice(0, -1));
    const next = page.value?.nextCursor;
    if (direction > 0 && next) return load(engine.value, [...cursors.value, next]);
  }
  async function select(externalId: string) {
    if (saving.value || !page.value?.items.some((entry) => entry.externalId === externalId)) return;
    const ticket = ++generation;
    clearPreview();
    loading.value = true;
    selected.value = externalId;
    try {
      const result = await api.previewHistory(workspaceId, engine.value, {
        externalId,
        cursor: cursor.value,
      });
      if (generation !== ticket) return;
      if (result.entry.externalId !== externalId) throw new Error("返回的会话与选择不一致");
      preview.value = result;
    } catch (error) {
      if (ticket === generation) issue.value = formatErrorMessage(error, "无法预览此会话");
    } finally {
      if (generation === ticket) loading.value = false;
    }
  }
  async function confirm() {
    const snapshot = preview.value;
    if (!snapshot || saving.value || loading.value || selected.value !== snapshot.entry.externalId)
      return;
    const fork = action.value === "fork";
    if (fork && !snapshot.canFork) return;
    const point = fork && engine.value === "codex" ? through.value : "";
    if (point && !points.value.some((item) => item.id === point)) return;
    const ticket = generation;
    const intent = {
      action: action.value,
      externalId: selected.value,
      cursor: cursor.value,
      revision: snapshot.revision,
      ...(point ? { throughTurnId: point } : {}),
    };
    const key = JSON.stringify([engine.value, intent]);
    const id = attempts.get(key) ?? createRequestId();
    attempts.set(key, id);
    const input: DesktopDevHistoryConnect = { ...intent, clientRequestId: id };
    saving.value = true;
    issue.value = "";
    try {
      const session = await api.connectHistory(workspaceId, engine.value, input);
      if (ticket !== generation) return;
      if (session.workspaceId !== workspaceId || session.engine !== engine.value)
        throw new Error("接续结果与当前工作区或引擎不一致");
      opened(session);
    } catch (error) {
      if (ticket === generation) {
        if (isConflictError(error)) preview.value = undefined;
        issue.value = formatErrorMessage(error, "未能确认历史操作，请刷新原生目录核对");
      }
    } finally {
      saving.value = false;
    }
  }
  onScopeDispose(() => {
    generation++;
    attempts.clear();
  });
  return {
    engine,
    page,
    selected,
    preview,
    action,
    through,
    points,
    cursors,
    issue,
    loading,
    saving,
    load,
    select,
    move,
    confirm,
    reset: () => load(initial),
  };
}
