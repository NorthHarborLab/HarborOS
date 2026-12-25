<script setup lang="ts">
import { createSnowflakeId } from "@desktop/core";
import type { StorageService } from "@desktop/contracts";
import MemoReminderField from "./MemoReminderField.vue";
import FormModal from "@desktop/ui/FormModal.vue";
import { useFormDraft } from "@desktop/ui/useFormDraft";
import { Check, Circle, FilePenLine, Plus, Search, Trash2 } from "lucide-vue-next";
import { formatDesktopDateTime } from "@desktop/ui/dateTime";
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from "vue";
import { useDesktopFeedbackStore } from "../../feedback/store";
import {
  deleteMemo,
  loadAllMemos,
  MEMO_PREFIX,
  type Memo,
  type StoredMemo,
  writeMemo,
} from "./memoStore";

import { removeMemoReminder, upsertMemoReminder } from "./memoReminderApi";
import { parseReminderInput, reminderInput } from "./reminders";

const props = defineProps<{ storage: StorageService }>();
const emit = defineEmits<{ dirty: [value: boolean]; openMemo: [id: string] }>();
const feedback = useDesktopFeedbackStore();
type Filter = "all" | "active" | "completed";
interface Draft {
  title: string;
  content: string;
  reminder: string;
  reminderEnabled: boolean;
}

const memos = ref<StoredMemo[]>([]);
const loading = ref(true);
const saving = ref(false);
const error = ref("");
const persistenceNotice = ref("");
const dataNotice = ref("");
const search = ref("");
const filter = ref<Filter>("all");
const editorOpen = ref(false);
const editing = ref<StoredMemo>();
const draft = reactive<Draft>({ title: "", content: "", reminder: "", reminderEnabled: false });
const titleTouched = ref(false);
const initialDraft = ref<Draft>({ title: "", content: "", reminder: "", reminderEnabled: false });
const formDraft = useFormDraft<Draft, Draft>({
  open: editorOpen,
  value: computed(() => ({ ...draft })),
  identity: computed(() => ({
    app: "shell-memos",
    form: "memo-editor",
    entity: editing.value?.id ?? "new",
  })),
  schemaVersion: 1,
  select: (value) => ({ ...value }),
  validate: (value) =>
    isDraft(value)
      ? {
          title: value.title,
          content: value.content,
          reminder: value.reminder,
          reminderEnabled: value.reminderEnabled,
        }
      : undefined,
  restore: setDraft,
  storage: props.storage,
});
let disposed = false;
let requestGeneration = 0;
let stopChanges: (() => void) | undefined;

const filteredMemos = computed(() => {
  const needle = search.value.trim().toLocaleLowerCase();
  return memos.value.filter((memo) => {
    if (filter.value === "active" && memo.completed) return false;
    if (filter.value === "completed" && !memo.completed) return false;
    return !needle || `${memo.title}\n${memo.content}`.toLocaleLowerCase().includes(needle);
  });
});
const activeCount = computed(() => memos.value.filter((memo) => !memo.completed).length);
const completedCount = computed(() => memos.value.length - activeCount.value);
const titleError = computed(() => {
  const title = draft.title.trim();
  if (!title) return "请输入标题";
  if (draft.title.length > 100) return "标题不能超过 100 个字符";
  return "";
});
const contentError = computed(() =>
  draft.content.length > 2000 ? "内容不能超过 2000 个字符" : "",
);

const reminderError = computed(() => {
  if (!draft.reminderEnabled) return "";
  if (!draft.reminder) return "请选择提醒日期和时间";
  try {
    parseReminderInput(draft.reminder);
    return "";
  } catch {
    return "请选择有效的提醒日期和时间";
  }
});

watch(
  [
    editorOpen,
    saving,
    () => draft.title,
    () => draft.content,
    () => draft.reminder,
    () => draft.reminderEnabled,
  ],
  () => {
    const changed =
      draft.title !== initialDraft.value.title ||
      draft.content !== initialDraft.value.content ||
      draft.reminder !== initialDraft.value.reminder ||
      draft.reminderEnabled !== initialDraft.value.reminderEnabled;
    emit("dirty", editorOpen.value && (saving.value || changed));
  },
  { immediate: true },
);

onMounted(() => {
  stopChanges = props.storage.onChange?.((event) => {
    if (event.key === "*" || event.key.startsWith(MEMO_PREFIX)) void reload(false);
  });
  void initialize();
});

onBeforeUnmount(() => {
  disposed = true;
  requestGeneration += 1;
  stopChanges?.();
  emit("dirty", false);
});

async function initialize() {
  const generation = ++requestGeneration;
  loading.value = true;
  error.value = "";
  try {
    const [status] = await Promise.all([props.storage.status(), reload(false, generation)]);
    if (disposed || generation !== requestGeneration) return;
    if (!status.persistent)
      persistenceNotice.value = `当前使用临时内存存储，刷新或关闭页面后备忘可能丢失${status.reason ? `：${status.reason}` : ""}`;
  } catch (reason) {
    if (current(generation)) error.value = errorText(reason);
  } finally {
    if (current(generation)) loading.value = false;
  }
}

async function reload(showLoading = true, generation = ++requestGeneration) {
  const wasLoading = loading.value;
  if (showLoading) loading.value = true;
  try {
    const result = await loadAllMemos(props.storage);
    if (!current(generation)) return;
    memos.value = result.items;
    error.value = "";
    dataNotice.value = result.invalidCount
      ? `有 ${result.invalidCount} 条无法识别的本地备忘数据，已安全跳过`
      : "";
  } catch (reason) {
    if (current(generation)) error.value = errorText(reason);
  } finally {
    if ((showLoading || wasLoading) && current(generation)) loading.value = false;
  }
}

function openCreate() {
  editing.value = undefined;
  setDraft({ title: "", content: "", reminder: "", reminderEnabled: false });
  initialDraft.value = { title: "", content: "", reminder: "", reminderEnabled: false };
  editorOpen.value = true;
}

function openEdit(memo: StoredMemo) {
  editing.value = memo;
  const snapshot = {
    title: memo.title,
    content: memo.content,
    reminder: reminderInput(memo.reminderAt),
    reminderEnabled: Boolean(memo.reminderAt),
  };
  setDraft(snapshot);
  initialDraft.value = snapshot;
  editorOpen.value = true;
}

function resetDraft() {
  setDraft(initialDraft.value);
}

async function cancelEditor() {
  await formDraft.flush();
  editorOpen.value = false;
}

function setDraft(value: Draft) {
  titleTouched.value = false;
  draft.title = value.title;
  draft.content = value.content;
  draft.reminder = value.reminder;
  draft.reminderEnabled = value.reminderEnabled;
}

function isDraft(value: unknown): value is Draft {
  if (!value || typeof value !== "object" || Array.isArray(value)) return false;
  const candidate = value as Record<string, unknown>;
  return (
    typeof candidate.title === "string" &&
    typeof candidate.content === "string" &&
    typeof candidate.reminder === "string" &&
    typeof candidate.reminderEnabled === "boolean"
  );
}

function setReminder(value: string, enabled: boolean) {
  draft.reminder = value;
  draft.reminderEnabled = enabled;
}

async function save() {
  if (saving.value || titleError.value || contentError.value || reminderError.value) return;
  saving.value = true;
  error.value = "";
  const original = editing.value;
  const now = new Date().toISOString();
  const id = original?.id ?? createSnowflakeId();
  const value: Memo = {
    id,
    title: draft.title.trim(),
    content: draft.content,
    completed: original?.completed ?? false,
    createdAt: original?.createdAt ?? now,
    updatedAt: now,
    reminderAt: draft.reminderEnabled ? parseReminderInput(draft.reminder) : null,
    reminderDismissedAt:
      draft.reminderEnabled && draft.reminder === reminderInput(original?.reminderAt)
        ? (original?.reminderDismissedAt ?? null)
        : null,
  };
  try {
    await writeMemo(props.storage, value, original?.revision ?? null);
    if (disposed) return;
    if (value.reminderAt) {
      void upsertMemoReminder({
        memoId: value.id,
        title: value.title,
        reminderAtUtc: value.reminderAt,
        completed: value.completed,
        dismissedAtUtc: value.reminderDismissedAt ?? null,
      }).catch(() => undefined);
    } else if (original?.reminderAt) {
      void removeMemoReminder(value.id).catch(() => undefined);
    }
    await formDraft.clearAfterSuccessfulSave();
    if (disposed) return;
    editorOpen.value = false;
    await reload();
  } catch (reason) {
    if (!disposed) {
      await reload(false);
      if (!disposed) error.value = conflictText(reason);
    }
  } finally {
    if (!disposed) saving.value = false;
  }
}

async function toggle(memo: StoredMemo) {
  error.value = "";
  try {
    const nextCompleted = !memo.completed;
    await writeMemo(
      props.storage,
      { ...memoValue(memo), completed: nextCompleted, updatedAt: new Date().toISOString() },
      memo.revision,
    );
    if (memo.reminderAt) {
      void upsertMemoReminder({
        memoId: memo.id,
        title: memo.title,
        reminderAtUtc: memo.reminderAt,
        completed: nextCompleted,
        dismissedAtUtc: memo.reminderDismissedAt ?? null,
      }).catch(() => undefined);
    }
    await reload(false);
  } catch (reason) {
    if (!disposed) {
      await reload(false);
      if (!disposed) error.value = conflictText(reason);
    }
  }
}

async function removeMemo(memo: StoredMemo) {
  if (!(await feedback.question(`确定删除备忘“${memo.title}”吗？`, "删除备忘", "删除"))) return;
  error.value = "";
  try {
    await deleteMemo(props.storage, memo);
    if (memo.reminderAt) {
      void removeMemoReminder(memo.id).catch(() => undefined);
    }
    await reload(false);
  } catch (reason) {
    if (!disposed) {
      await reload(false);
      if (!disposed) error.value = conflictText(reason);
    }
  }
}

function memoValue(memo: StoredMemo): Memo {
  return {
    id: memo.id,
    title: memo.title,
    content: memo.content,
    completed: memo.completed,
    createdAt: memo.createdAt,
    updatedAt: memo.updatedAt,
    reminderAt: memo.reminderAt,
    reminderDismissedAt: memo.reminderDismissedAt,
  };
}

function current(generation: number) {
  return !disposed && generation === requestGeneration;
}

function conflictText(reason: unknown) {
  const detail = errorText(reason);
  return /revision|conflict|并发|版本/i.test(detail)
    ? "这条备忘已在其他标签页更改，请根据最新内容重新操作"
    : detail;
}

function errorText(reason: unknown) {
  return reason instanceof Error ? reason.message : String(reason);
}

function formatTime(value: string) {
  return formatDesktopDateTime(value, { includeSeconds: false, includeZoneLabel: false });
}
</script>

<template>
  <section class="memo-app">
    <header class="memo-toolbar">
      <p>{{ activeCount }} 条待办 · {{ completedCount }} 条已完成</p>
      <button class="primary-action primary" type="button" @click="openCreate">
        <Plus :size="16" />新建备忘
      </button>
    </header>

    <div class="memo-filters">
      <label class="memo-search">
        <Search :size="16" />
        <input v-model="search" type="search" placeholder="搜索标题或内容" aria-label="搜索备忘" />
      </label>
      <div class="filter-tabs" aria-label="备忘状态筛选">
        <button
          v-for="item in [
            { value: 'all', label: '全部' },
            { value: 'active', label: '未完成' },
            { value: 'completed', label: '已完成' },
          ] as const"
          :key="item.value"
          type="button"
          :aria-pressed="filter === item.value"
          @click="filter = item.value"
        >
          {{ item.label }}
        </button>
      </div>
    </div>

    <p v-if="persistenceNotice" class="storage-notice">{{ persistenceNotice }}</p>
    <p v-if="dataNotice" class="storage-notice">{{ dataNotice }}</p>
    <p v-if="error" class="memo-error" role="alert">{{ error }}</p>

    <div class="memo-list" :aria-busy="loading">
      <div v-if="loading" class="empty-state">正在读取本地备忘…</div>
      <article v-for="memo in filteredMemos" v-else :key="memo.key" class="memo-card">
        <button
          class="complete-button"
          type="button"
          :aria-label="memo.completed ? '标记为未完成' : '标记为已完成'"
          @click="toggle(memo)"
        >
          <Check v-if="memo.completed" :size="16" /><Circle v-else :size="16" />
        </button>
        <button class="memo-main" type="button" @click="openEdit(memo)">
          <strong :class="{ completed: memo.completed }">{{ memo.title }}</strong>
          <span v-if="memo.content">{{ memo.content }}</span>
          <small>更新于 {{ formatTime(memo.updatedAt) }}</small>
          <small v-if="memo.reminderAt">提醒：{{ formatTime(memo.reminderAt) }}</small>
        </button>
        <div class="memo-actions">
          <button type="button" aria-label="编辑备忘" @click="openEdit(memo)">
            <FilePenLine :size="16" />
          </button>
          <button type="button" aria-label="删除备忘" @click="removeMemo(memo)">
            <Trash2 :size="16" />
          </button>
        </div>
      </article>
      <div v-if="!loading && filteredMemos.length === 0" class="empty-state">
        <FilePenLine :size="32" />
        <strong>{{ memos.length ? "没有符合条件的备忘" : "还没有备忘" }}</strong>
        <span>{{ memos.length ? "尝试更换筛选条件" : "新建一条，记录稍后要做的事" }}</span>
      </div>
    </div>

    <FormModal
      class="memo-editor"
      :open="editorOpen"
      :title="editing ? '编辑备忘' : '新建备忘'"
      :busy="saving"
      :confirm-disabled="Boolean(titleError || contentError || reminderError)"
      :draft-dirty="formDraft.dirty.value"
      :draft-recoverable="formDraft.recoverable.value"
      :draft-recovery-at="formDraft.recovery.value?.savedAt"
      :draft-error="formDraft.error.value"
      @cancel="cancelEditor"
      @confirm="save"
      @restore-draft="formDraft.restoreRecovery"
      @discard-draft="formDraft.discardRecovery"
      @reset="resetDraft"
    >
      <p v-if="error" class="memo-error" role="alert">{{ error }}</p>
      <div class="memo-editor-layout">
        <div class="memo-form">
          <label>
            <span>标题 <b>*</b></span>
            <input
              v-model="draft.title"
              :disabled="saving"
              maxlength="101"
              autofocus
              placeholder="要记录什么？"
              @blur="titleTouched = true"
              :aria-invalid="titleTouched && Boolean(titleError)"
            />
            <small :class="{ invalid: titleTouched && titleError }">{{
              (titleTouched && titleError) || `${draft.title.length}/100`
            }}</small>
          </label>
          <label>
            <span>内容</span>
            <textarea
              v-model="draft.content"
              :disabled="saving"
              maxlength="2001"
              rows="8"
              placeholder="补充详细内容（可选）"
            />
            <small :class="{ invalid: contentError }">{{
              contentError || `${draft.content.length}/2000`
            }}</small>
          </label>
        </div>
        <MemoReminderField
          :value="draft.reminder"
          :enabled="draft.reminderEnabled"
          :error="reminderError"
          :memos="memos"
          :busy="saving"
          @change="setReminder"
          @open-memo="emit('openMemo', $event)"
        />
      </div>
    </FormModal>
  </section>
</template>

<style scoped>
.memo-app {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
  color: var(--text);
  background: var(--surface);
}
.memo-toolbar {
  display: flex;
  flex: 0 0 auto;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  min-height: 44px;
  padding: 6px 20px;
  border-bottom: 1px solid var(--border);
  background: var(--surface-elevated);
}
.memo-toolbar p {
  margin: 0;
  color: var(--text-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
.primary-action {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  min-height: 32px;
  padding: 0 14px;
  color: var(--on-accent);
  border: 1px solid var(--accent);
  border-radius: 4px;
  background: var(--accent);
  line-height: 1;
  text-align: center;
  vertical-align: middle;
  white-space: nowrap;
  cursor: pointer;
}
.primary-action > svg {
  display: block;
  flex: none;
}
.primary-action:hover:not(:disabled) {
  background: var(--accent-hover);
  border-color: var(--accent-hover);
}
.memo-filters {
  display: flex;
  flex: 0 0 auto;
  align-items: center;
  gap: 14px;
  padding: 12px 24px;
  border-bottom: 1px solid var(--border);
  background: var(--surface-muted);
}
.memo-search {
  display: flex;
  flex: 1;
  align-items: center;
  gap: 8px;
  max-width: 360px;
  padding: 7px 10px;
  color: var(--text-muted);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
}
.memo-search:focus-within {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}
.memo-search input {
  width: 100%;
  color: var(--text);
  border: 0;
  outline: 0;
  background: transparent;
}
.filter-tabs {
  display: flex;
  gap: 3px;
}
.filter-tabs button,
.memo-actions button,
.complete-button {
  color: var(--text-muted);
  border: 0;
  background: transparent;
  cursor: pointer;
}
.filter-tabs button {
  padding: 7px 11px;
  border-radius: 4px;
}
.filter-tabs button[aria-pressed="true"] {
  color: var(--accent-text);
  background: var(--accent-soft);
}
.storage-notice,
.memo-error {
  flex: 0 0 auto;
  margin: 10px 24px 0;
  padding: 9px 11px;
  border-radius: 4px;
  font-size: 12px;
}
.storage-notice {
  color: var(--warning);
  border: 1px solid color-mix(in srgb, var(--warning) 35%, var(--border));
  background: var(--warning-soft);
}
.memo-error {
  color: var(--danger);
  border: 1px solid color-mix(in srgb, var(--danger) 35%, var(--border));
  background: var(--danger-soft);
}
.memo-list {
  min-height: 0;
  padding: 14px 24px 24px;
  overflow: auto;
}
.memo-card {
  display: grid;
  grid-template-columns: 34px minmax(0, 1fr) auto;
  align-items: start;
  gap: 6px;
  margin-bottom: 9px;
  padding: 13px 12px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface-elevated);
  box-shadow: var(--shadow-soft);
}
.memo-card:hover {
  border-color: var(--accent-border);
}
.complete-button {
  display: grid;
  place-items: center;
  width: 30px;
  height: 30px;
  color: var(--accent);
}
.memo-main {
  display: flex;
  min-width: 0;
  padding: 3px 4px;
  color: inherit;
  text-align: left;
  border: 0;
  background: transparent;
  cursor: pointer;
  flex-direction: column;
  gap: 5px;
}
.memo-main strong {
  color: var(--text-strong);
  font-size: 14px;
}
.memo-main strong.completed {
  color: var(--text-muted);
  text-decoration: line-through;
}
.memo-main span {
  display: -webkit-box;
  overflow: hidden;
  color: var(--text);
  font-size: 12px;
  line-height: 1.55;
  white-space: pre-wrap;
  -webkit-box-orient: vertical;
  -webkit-line-clamp: 2;
}
.memo-main small {
  color: var(--text-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
.memo-actions {
  display: flex;
  gap: 2px;
}
.memo-actions button {
  display: grid;
  place-items: center;
  width: 30px;
  height: 30px;
  border-radius: 4px;
}
.memo-actions button:hover,
.complete-button:hover {
  color: var(--accent-text);
  background: var(--accent-soft);
}
.empty-state {
  display: flex;
  min-height: 210px;
  color: var(--text-muted);
  align-items: center;
  justify-content: center;
  flex-direction: column;
  gap: 8px;
}
.empty-state strong {
  color: var(--text);
}
.memo-editor:not(.expanded) {
  width: min(960px, calc(100vw - 32px));
}
.memo-editor :deep(.modal-body) {
  padding: 0;
}
.memo-editor-layout {
  display: grid;
  grid-template-columns: minmax(0, 3fr) minmax(320px, 2fr);
  min-width: 0;
}
@container desktop-form (max-width: 720px) {
  .memo-editor-layout {
    grid-template-columns: minmax(0, 1fr);
  }
}
.memo-form {
  display: grid;
  gap: 22px;
  padding: 24px;
  align-content: start;
  min-width: 0;
  width: 100%;
  grid-template-columns: minmax(0, 1fr);
}
.memo-form label,
.memo-form label > span {
  display: grid;
  gap: 7px;
}
.memo-form label > span {
  display: block;
  color: var(--text-strong);
  font-size: 14px;
  font-weight: 600;
}
.memo-form b,
.memo-form small.invalid {
  color: var(--danger);
}
.memo-form input,
.memo-form textarea {
  min-width: 0;
  width: 100%;
  box-sizing: border-box;
  padding: 9px 10px;
  color: var(--text);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  outline: 0;
  background: var(--control);
  font: inherit;
  font-size: 14px;
}
.memo-form textarea {
  resize: vertical;
  min-height: 340px;
  line-height: 1.7;
}
.memo-form input:focus,
.memo-form textarea:focus {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}
.memo-form small {
  justify-self: end;
  color: var(--text-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
@media (max-width: 620px) {
  .memo-toolbar,
  .memo-filters {
    padding-right: 14px;
    padding-left: 14px;
  }
  .memo-filters {
    align-items: stretch;
    flex-direction: column;
  }
  .memo-search {
    max-width: none;
  }
  .memo-list {
    padding-right: 14px;
    padding-left: 14px;
  }
  .memo-form {
    min-width: 0;
  }
}
</style>
