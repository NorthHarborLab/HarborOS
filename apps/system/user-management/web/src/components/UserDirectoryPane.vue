<script setup lang="ts">
import type {
  DesktopEnumDictionaries,
  DesktopResourceQuerySchema,
  DesktopResourceSort,
} from "@mistyberry/desktop-sdk";
import EnumTag from "@mistyberry/desktop-sdk/ui/EnumTag.vue";
import { ArrowDown, ArrowUp, ChevronLeft, ChevronRight } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { PAGE_SIZE } from "../definitions/constants";
import { directoryIndex, directorySort } from "../definitions/directory";
import { isRootAccount, userInitial, userName, userStatus } from "../definitions/format";
import type { PersonRow } from "../definitions/types";
import { t } from "../i18n";

const props = defineProps<{
  rows: PersonRow[];
  selectedId?: string;
  total: number;
  page: number;
  schema: DesktopResourceQuerySchema | null;
  sort: DesktopResourceSort[];
  dictionaries: DesktopEnumDictionaries;
  busy: boolean;
}>();
const emit = defineEmits<{
  select: [id: string];
  page: [page: number];
  sort: [sort: DesktopResourceSort[]];
}>();
const list = ref<HTMLElement>();
const pages = computed(() => Math.max(1, Math.ceil(props.total / PAGE_SIZE)));
const options = computed(() => {
  const schema = props.schema;
  return (
    schema?.fields.filter(
      (field) => field.sortable && schema.view.sortableFields.includes(field.name),
    ) ?? []
  );
});
const firstSort = computed(() => props.sort[0]);
function toggleDirection() {
  const current = firstSort.value;
  if (current) {
    emit("sort", directorySort(current.field, current.direction === "asc" ? "desc" : "asc"));
  }
}
function navigate(event: KeyboardEvent, index: number) {
  const next = directoryIndex(event.key, index, props.rows.length);
  if (next === undefined) return;
  event.preventDefault();
  const row = props.rows[next];
  if (!row) return;
  emit("select", row.id);
  const target = list.value?.querySelectorAll("button")[next];
  target?.focus({ preventScroll: true });
  target?.scrollIntoView({ block: "nearest" });
}
watch(
  () => props.rows,
  () => {
    list.value?.querySelector('[aria-selected="true"]')?.scrollIntoView({ block: "nearest" });
  },
  { flush: "post" },
);
</script>

<template>
  <div class="user-directory" :aria-label="t('userDirectoryTitle')">
    <header class="directory-header">
      <strong>{{ t("userDirectoryTitle") }}</strong>
      <span class="count-pill tabular-value">{{ total }}</span>
      <template v-if="options.length">
        <select
          :aria-label="t('sortFieldAria')"
          :value="firstSort?.field ?? ''"
          :disabled="busy"
          @change="emit('sort', directorySort(($event.target as HTMLSelectElement).value))"
        >
          <option value="">{{ t("clearSort") }}</option>
          <option v-for="field in options" :key="field.name" :value="field.name">
            {{ field.label }}
          </option>
        </select>
        <button
          class="icon-button"
          type="button"
          :disabled="busy || !firstSort"
          :aria-label="firstSort?.direction === 'asc' ? t('switchToDesc') : t('switchToAsc')"
          @click="toggleDirection"
        >
          <ArrowDown v-if="firstSort?.direction === 'desc'" :size="14" /><ArrowUp
            v-else
            :size="14"
          />
        </button>
      </template>
    </header>
    <div ref="list" class="directory-list" role="listbox" :aria-label="t('userListAria')">
      <button
        v-for="(row, index) in rows"
        :key="row.id"
        class="user-directory-item"
        type="button"
        role="option"
        :tabindex="row.id === selectedId ? 0 : -1"
        :aria-selected="row.id === selectedId"
        :data-testid="'user-item-' + row.id"
        @click="emit('select', row.id)"
        @keydown="navigate($event, index)"
      >
        <span
          class="user-avatar"
          :class="{ root: isRootAccount(row), muted: row.isArchived || row.isActive === false }"
          aria-hidden="true"
          >{{ userInitial(row) }}</span
        >
        <span class="directory-copy">
          <span class="directory-line">
            <strong>{{ userName(row) }}</strong>
            <EnumTag
              :dictionaries="dictionaries"
              dictionary="enum.identity-user-status"
              :value="userStatus(row)"
            />
          </span>
          <span class="directory-line">
            <code v-if="row.username !== undefined">@{{ row.username }}</code>
            <span v-if="isRootAccount(row)" class="linux-pill root">root</span>
            <span v-if="row.isSuperAdmin" class="linux-pill super-admin">{{
              t("superAdminShort")
            }}</span>
            <span v-if="row.allowSudo" class="linux-pill sudo">Sudo</span>
          </span>
        </span>
      </button>
    </div>
    <footer class="directory-pager tabular-value">
      <span>{{ t("totalPeople", { total }) }}</span>
      <button
        v-if="pages > 1 || page > 1"
        type="button"
        class="icon-button directory-pager-prev"
        :aria-label="t('prevPage')"
        :disabled="busy || page <= 1"
        @click="emit('page', page - 1)"
      >
        <ChevronLeft :size="14" />
      </button>
      <span>{{ page }} / {{ pages }}</span>
      <button
        v-if="pages > 1 || page > 1"
        type="button"
        class="icon-button directory-pager-next"
        :aria-label="t('nextPage')"
        :disabled="busy || page >= pages"
        @click="emit('page', page + 1)"
      >
        <ChevronRight :size="14" />
      </button>
    </footer>
  </div>
</template>

<style scoped>
.user-directory {
  display: flex;
  flex-direction: column;
  flex: 1 1 auto;
  min-height: 0;
  min-width: 0;
  background: var(--surface-muted);
}
.directory-header,
.directory-pager {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 0 10px;
  flex: none;
  white-space: nowrap;
  font-size: 12px;
  color: var(--text-muted);
}
.directory-header {
  height: 40px;
  border-bottom: 1px solid var(--border);
}
.directory-header strong,
.directory-line strong {
  font-size: 13px;
  font-weight: 600;
  color: var(--text-strong);
}
.count-pill {
  padding: 1px 6px;
  border-radius: 999px;
  background: var(--surface-subtle);
  color: var(--text-muted);
  margin-right: auto;
}
.directory-header select {
  min-width: 0;
  width: 92px;
  text-overflow: ellipsis;
  background: var(--control);
  color: var(--text);
  border: 1px solid var(--border);
  border-radius: 4px;
  height: 28px;
  padding: 0 4px;
}
.icon-button {
  width: 28px;
  height: 28px;
  flex: none;
}
.directory-list {
  flex: 1;
  overflow-y: auto;
  overflow-x: hidden;
  padding: 6px;
}
.user-directory-item {
  display: flex;
  width: 100%;
  align-items: center;
  gap: 9px;
  padding: 7px 8px;
  border: 1px solid transparent;
  background: transparent;
  border-radius: 6px;
  text-align: left;
  transition: background-color 100ms;
}
.user-directory-item + .user-directory-item {
  margin-top: 2px;
}
.user-directory-item:hover {
  background: var(--control-hover);
}
.user-directory-item:active {
  background: var(--control-active);
}
.user-directory-item[aria-selected="true"] {
  background: var(--accent-soft);
  border-color: var(--accent-border);
  box-shadow: inset 3px 0 var(--accent);
}
.directory-copy {
  flex: 1;
  min-width: 0;
  display: grid;
  gap: 2px;
}
.directory-line {
  display: flex;
  min-width: 0;
  align-items: center;
  gap: 4px;
  min-height: 16px;
}
.directory-line strong,
.directory-line code {
  flex: 1;
  min-width: 0;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
.directory-line code {
  color: var(--text-muted);
  font-size: 12px;
}
.directory-line .desktop-enum-tag {
  flex: none;
  min-height: 20px;
  padding: 0 6px;
}
.directory-line .linux-pill {
  padding: 0 4px;
  font-size: 10px;
  line-height: 14px;
}
.directory-pager {
  min-height: 36px;
  border-top: 1px solid var(--border);
}
.directory-pager span:first-child {
  margin-right: auto;
}
</style>
