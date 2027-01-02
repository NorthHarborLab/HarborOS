<script setup lang="ts">
import { routeName, routeOf } from "../helpers/engineRoutes";
import { isCompositionKey } from "../helpers/keyboard";
import type { DesktopDevSession } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { Star, Search } from "lucide-vue-next";
import { computed, ref, shallowRef, watch } from "vue";
import { agentFeedback } from "../agentFeedback";
import { tAgent } from "../agentLocale";
import { formatSessionStatusMeta } from "../definitions/constants";
import { formatShortTime } from "../helpers/validationAndState";
import { useSessionLibrary, type SessionLibraryApi } from "../useSessionLibrary";

const props = defineProps<{
  api: SessionLibraryApi;
  workspaceId: string;
  sessions: DesktopDevSession[];
  activeId: string | null;
  canExecute: boolean;
}>();
const emit = defineEmits<{
  select: [id: string, sequence?: number];
  changed: [row: DesktopDevSession];
  reload: [];
}>();
const model = useSessionLibrary(
  props.api,
  props.workspaceId,
  () => props.sessions,
  () => props.canExecute,
  (row) => emit("changed", row),
  () => emit("reload"),
);
const { query, keyword, section, loading, saving, rows, issue, before, searchIssue, allowed } =
  model;
watch(issue, (val) => {
  if (val) void agentFeedback.tip.error(val);
});
watch(searchIssue, (val) => {
  if (val) void agentFeedback.tip.error(val);
});
const sections = computed(
  () =>
    [
      { id: "recent", name: tAgent("最近", "Recent") },
      { id: "favorites", name: tAgent("收藏", "Favorites") },
      { id: "archive", name: tAgent("归档", "Archive") },
    ] as const,
);
const editing = shallowRef<DesktopDevSession>();
const title = ref("");
const canSubmit = computed(
  () =>
    !!editing.value &&
    !!title.value.trim() &&
    title.value.trim() !== editing.value.title &&
    allowed(editing.value, "title") &&
    props.sessions.some(
      (row) =>
        row.id === editing.value?.id &&
        row.organizationRevision === editing.value.organizationRevision &&
        allowed(row, "title"),
    ),
);
watch(
  () => props.canExecute,
  (can) => {
    if (!can) editing.value = undefined;
  },
);
function rename(row: DesktopDevSession) {
  issue.value = "";
  editing.value = row;
  title.value = row.title;
}
async function confirm() {
  const row = editing.value;
  if (!row || row.organizationRevision === undefined || !canSubmit.value) return;
  if (
    await model.save(row, {
      field: "title",
      value: title.value.trim(),
      revision: row.organizationRevision,
    })
  )
    editing.value = undefined;
}
function toggle(row: DesktopDevSession, field: "favorite" | "archived") {
  if (row.organizationRevision !== undefined)
    void model.save(row, { field, value: !row[field], revision: row.organizationRevision });
}
</script>
<template>
  <div class="library">
    <label class="search">
      <Search :size="14" />
      <input
        v-model="query"
        type="search"
        maxlength="120"
        :placeholder="tAgent('搜索标题和对话', 'Search titles and conversations')"
        :aria-label="tAgent('搜索会话标题和对话正文', 'Search session titles and messages')"
        @keydown.esc="!isCompositionKey($event) && (query = '')"
      />
    </label>
    <div class="scopes" role="group" aria-label="会话分组">
      <button
        type="button"
        v-for="item in sections"
        :key="item.id"
        :aria-pressed="section === item.id"
        @click="section = item.id"
      >
        {{ item.name }}
      </button>
    </div>
    <div class="dw-session-list" role="list" aria-label="工作区会话" :aria-busy="loading">
      <div v-for="{ session, match } in rows" :key="session.id" role="listitem" class="entry">
        <button
          type="button"
          class="dw-session-item"
          :class="{ active: session.id === activeId }"
          :aria-current="session.id === activeId"
          :data-testid="`session-item-${session.id}`"
          @click="emit('select', session.id, match?.sequence)"
        >
          <span class="dw-session-row-top">
            <Star v-if="session.favorite" :size="14" class="star" aria-label="已收藏" />
            <span
              v-else
              class="dw-status-dot"
              :data-tone="formatSessionStatusMeta(session.status).tone"
              :data-running="session.status === 'running'"
            />
            <strong class="dw-session-title dw-truncate">{{
              session.title || `会话 #${session.id.slice(-4)}`
            }}</strong>
            <span
              class="dw-session-status-word"
              :data-tone="formatSessionStatusMeta(session.status).tone"
              >{{ formatSessionStatusMeta(session.status).label }}</span
            >
          </span>
          <span v-if="match" class="excerpt">#{{ match.sequence }} · {{ match.excerpt }}</span>
          <span class="dw-session-row-meta">
            <span class="dw-engine-pill dw-mono">{{ routeName(routeOf(session)) }}</span>
            <span class="dw-num dw-mono">#{{ session.latestSequence }}</span>
            <span class="dw-spacer" />
            <time class="dw-num">{{ formatShortTime(session.updatedAt) }}</time>
          </span>
        </button>
        <div v-if="canExecute && session.organizationEdits?.length" class="actions">
          <button
            v-if="allowed(session, 'title')"
            type="button"
            :disabled="saving"
            @click="rename(session)"
          >
            改名
          </button>
          <button
            v-if="allowed(session, 'favorite')"
            type="button"
            :disabled="saving"
            @click="toggle(session, 'favorite')"
          >
            {{ session.favorite ? "取消收藏" : "收藏" }}
          </button>
          <button
            v-if="allowed(session, 'archived')"
            type="button"
            :disabled="
              saving || session.status === 'running' || session.status === 'waiting-approval'
            "
            @click="toggle(session, 'archived')"
          >
            {{ session.archived ? "恢复" : "归档" }}
          </button>
        </div>
      </div>
      <p v-if="loading" class="dw-muted-hint" role="status">正在查找消息…</p>
      <p v-else-if="!rows.length && !searchIssue" class="dw-muted-hint">
        {{ keyword ? (before ? "本页未找到匹配" : "当前分组未找到匹配") : "当前分组暂无会话" }}
      </p>
      <button
        v-if="!loading && (before || searchIssue)"
        class="button"
        type="button"
        @click="model.search"
      >
        {{ searchIssue ? "重新搜索" : "继续搜索更早的消息" }}
      </button>
    </div>
    <FormModal
      v-if="editing"
      :open="true"
      title="会话改名"
      :busy="saving"
      :maximizable="false"
      :confirm-disabled="!canSubmit"
      confirm-text="保存"
      @confirm="confirm"
      @reset="title = editing.title"
      @cancel="editing = undefined"
    >
      <label class="name-field"
        >会话标题
        <input v-model="title" maxlength="200" required :disabled="saving" />
      </label>
    </FormModal>
  </div>
</template>
<style scoped>
.library {
  display: flex;
  flex-direction: column;
  gap: 6px;
  min-height: 0;
  flex: 1;
}
.search,
.scopes,
.actions {
  display: flex;
  align-items: center;
  gap: 4px;
}
.search {
  border: 1px solid var(--border);
  border-radius: 5px;
  background: var(--surface);
  padding: 0 8px;
  color: var(--text-muted);
  flex: none;
}
.search:focus-within {
  border-color: var(--accent);
}
.search input {
  width: 100%;
  min-width: 0;
  background: transparent;
  border: 0;
  color: var(--text);
  font-size: 12px;
  height: 30px;
  padding: 0;
  outline: none;
}
.scopes button,
.actions button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  font-size: 12px;
  line-height: 1;
  min-height: 26px;
  background: transparent;
  border: 0;
  color: var(--text-muted);
  border-radius: 4px;
  cursor: pointer;
  white-space: nowrap;
  padding: 0 6px;
}
.scopes button {
  flex: 1;
}
.actions {
  justify-content: flex-end;
  margin-top: 2px;
}
.actions button {
  color: var(--accent);
}
.scopes button[aria-pressed="true"] {
  background: var(--accent-soft);
  color: var(--accent);
  font-weight: 600;
}
.scopes button:hover,
.actions button:hover:not(:disabled) {
  background: var(--control-hover);
}
.scopes button:active,
.actions button:active:not(:disabled) {
  background: var(--control-active);
}
.actions button:disabled {
  opacity: 0.45;
  cursor: default;
}
.entry {
  min-width: 0;
}
.star {
  flex: none;
  color: var(--accent);
  fill: currentColor;
}
.excerpt {
  font-size: 12px;
  line-height: 1.45;
  overflow-wrap: anywhere;
  display: -webkit-box;
  -webkit-line-clamp: 2;
  -webkit-box-orient: vertical;
  overflow: hidden;
}
.name-field {
  display: grid;
  gap: 6px;
}
.name-field input {
  border: 1px solid var(--border);
  background: var(--surface);
  color: var(--text);
  padding: 6px 8px;
  min-width: 0;
  border-radius: 4px;
}
</style>
