import type {
  DesktopDevSession,
  DesktopDevSessionChange,
  DesktopDevSessionEdit,
  DesktopDevSessionMatch,
  DesktopDevWorkbench,
} from "@mistyberry/desktop-sdk";
import { computed, onScopeDispose, ref, shallowRef, watch } from "vue";
import {
  formatErrorMessage,
  isConflictError,
  isForbiddenError,
} from "./helpers/validationAndState";

export type SessionLibraryApi = Pick<DesktopDevWorkbench, "searchMessages" | "organizeSession">;
type Section = "recent" | "favorites" | "archive";
export function useSessionLibrary(
  api: SessionLibraryApi,
  workspaceId: string,
  sessions: () => DesktopDevSession[],
  canExecute: () => boolean,
  apply: (session: DesktopDevSession) => void,
  reload: () => void,
) {
  const query = ref("");
  const section = ref<Section>("recent");
  const keyword = computed(() => query.value.trim());
  const hits = shallowRef(new Map<string, DesktopDevSessionMatch>());
  const before = ref<string>();
  const loading = ref(false);
  const saving = ref(false);
  const searchIssue = ref("");
  const issue = ref("");
  let generation = 0;
  let disposed = false;
  let timer: ReturnType<typeof setTimeout> | undefined;
  const rows = computed(() => {
    const term = keyword.value.toLowerCase();
    return sessions()
      .filter(
        (row) =>
          row.workspaceId === workspaceId &&
          (section.value === "archive"
            ? row.archived
            : !row.archived && (section.value === "recent" || row.favorite)),
      )
      .filter((row) => !term || row.title.toLowerCase().includes(term) || hits.value.has(row.id))
      .map((row) => ({ session: row, match: hits.value.get(row.id) }));
  });

  async function search() {
    clearTimeout(timer);
    const term = keyword.value;
    if (!term || disposed) return;
    const request = ++generation;
    const cursor = before.value;
    loading.value = true;
    searchIssue.value = "";
    try {
      const page = await api.searchMessages(workspaceId, term, cursor);
      if (disposed || request !== generation) return;
      const next = new Map(cursor ? hits.value : []);
      for (const item of page.items) next.set(item.sessionId, item);
      hits.value = next;
      before.value = page.beforeSessionId ?? undefined;
    } catch (error) {
      if (disposed || request !== generation) return;
      if (isForbiddenError(error)) {
        hits.value = new Map();
        before.value = undefined;
        reload();
      }
      searchIssue.value = formatErrorMessage(error, "消息搜索失败");
    } finally {
      if (request === generation) loading.value = false;
    }
  }
  watch(
    keyword,
    (term) => {
      ++generation;
      clearTimeout(timer);
      hits.value = new Map();
      before.value = undefined;
      searchIssue.value = "";
      loading.value = !!term;
      if (term) timer = setTimeout(() => void search(), 300);
    },
    { flush: "sync" },
  );
  function allowed(row: DesktopDevSession, field: DesktopDevSessionEdit) {
    return (
      canExecute() &&
      row.workspaceId === workspaceId &&
      row.organizationRevision !== undefined &&
      !!row.organizationEdits?.includes(field)
    );
  }
  async function save(row: DesktopDevSession, change: DesktopDevSessionChange) {
    if (saving.value || disposed || !allowed(row, change.field)) return false;
    const current = sessions().find((item) => item.id === row.id);
    if (
      !current ||
      !allowed(current, change.field) ||
      current.organizationRevision !== change.revision
    ) {
      issue.value = "会话已更新，请核对后重新操作";
      return false;
    }
    saving.value = true;
    issue.value = "";
    try {
      const saved = await api.organizeSession(row.id, change);
      if (disposed || saved.workspaceId !== workspaceId || saved.id !== row.id) return false;
      apply(saved);
      return true;
    } catch (error) {
      if (disposed) return false;
      issue.value = formatErrorMessage(error, "整理会话失败");
      if (isConflictError(error) || isForbiddenError(error)) reload();
      return false;
    } finally {
      saving.value = false;
    }
  }
  onScopeDispose(() => {
    disposed = true;
    ++generation;
    clearTimeout(timer);
  });
  return {
    section,
    query,
    keyword,
    rows,
    loading,
    saving,
    before,
    searchIssue,
    issue,
    search,
    allowed,
    save,
  };
}
