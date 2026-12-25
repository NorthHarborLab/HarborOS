import { computed, shallowReactive, watch, type Ref } from "vue";

// 未发送的输入只存在当前窗口内，未选择会话时按工作区保存。
export function usePromptDrafts(
  workspace: Readonly<Ref<string | null>>,
  session: Readonly<Ref<string | null>>,
  canExecute: Readonly<Ref<boolean>>,
) {
  return useScopedDrafts<string>(workspace, session, canExecute, "");
}
export function useScopedDrafts<T>(
  workspace: Readonly<Ref<string | null>>,
  session: Readonly<Ref<string | null>>,
  canExecute: Readonly<Ref<boolean>>,
  empty: T,
) {
  const drafts = shallowReactive(new Map<string, T>());
  const key = computed(() =>
    workspace.value && canExecute.value
      ? `${workspace.value}/${session.value ?? "new"}`
      : undefined,
  );
  watch(
    canExecute,
    (allowed) => {
      if (!allowed) drafts.clear();
    },
    { flush: "sync" },
  );
  const draft = computed({
    get: () => (key.value ? (drafts.get(key.value) ?? empty) : empty),
    set: (value: T) => {
      if (!key.value) return;
      if (value && (!Array.isArray(value) || value.length)) drafts.set(key.value, value);
      else drafts.delete(key.value);
    },
  });
  return Object.assign(draft, {
    hasNewDraft: () =>
      !!workspace.value && canExecute.value && drafts.has(`${workspace.value}/new`),
  });
}
