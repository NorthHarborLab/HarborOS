<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { Search, ArrowUpRight } from "lucide-vue-next";
import FormModal from "@desktop/ui/FormModal.vue";
import { groupedCommands, type CommandEntry } from "./commandRegistry";

const props = defineProps<{
  open: boolean;
  initialQuery: string;
  entries: CommandEntry[];
  developerCommand: (query: string) => CommandEntry | undefined;
}>();
const emit = defineEmits<{ close: [] }>();
const query = ref("");
const selected = ref(0);
const busy = ref(false);
const error = ref("");
const results = computed(() => {
  if (query.value.trimStart().startsWith(">")) {
    const entry = props.developerCommand(query.value);
    return entry ? [entry] : [];
  }
  return groupedCommands(props.entries, query.value);
});
const activeId = computed(() =>
  results.value.length ? `command-result-${selected.value}` : undefined,
);
watch(
  () => props.open,
  (open) => {
    if (open) {
      query.value = props.initialQuery;
      selected.value = 0;
      error.value = "";
    }
  },
);
watch(results, () => {
  selected.value = 0;
  document.getElementById("command-results")?.scrollTo(0, 0);
});
function move(event: KeyboardEvent) {
  if (event.isComposing) return;
  if (event.key !== "ArrowDown" && event.key !== "ArrowUp") return;
  event.preventDefault();
  const count = results.value.length;
  if (count)
    selected.value = (selected.value + (event.key === "ArrowDown" ? 1 : count - 1)) % count;
  document.getElementById(`command-result-${selected.value}`)?.scrollIntoView({ block: "nearest" });
}
async function execute(index = selected.value) {
  const item = results.value[index];
  if (!item || busy.value) return;
  busy.value = true;
  error.value = "";
  try {
    await item.run();
    emit("close");
  } catch (cause) {
    error.value = cause instanceof Error ? cause.message : "操作失败，请重试";
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <FormModal
    class="command-palette"
    :open="open"
    title="搜索与命令"
    confirm-text="打开"
    :maximizable="false"
    :show-reset="false"
    :busy="busy"
    :confirm-disabled="!results.length"
    @cancel="emit('close')"
    @confirm="execute()"
  >
    <div class="command-search">
      <Search :size="16" /><input
        v-model="query"
        aria-label="搜索应用与命令"
        role="combobox"
        aria-controls="command-results"
        :aria-expanded="true"
        :aria-activedescendant="activeId"
        autocomplete="off"
        placeholder="搜索窗口、应用和命令，或输入 >port 3000"
        maxlength="2060"
        @keydown="move"
      /><kbd>Ctrl K</kbd>
    </div>
    <p class="command-hint">↑ ↓ 选择 · Enter 打开 · Esc 关闭</p>
    <p v-if="query.trimStart().startsWith('>')" class="command-hint">
      可用格式 · &gt;port 3000 · &gt;edit /path · &gt;term /path · &gt;db /path.db · &gt;http
      https://example.org · &gt;logs nginx
    </p>
    <p v-if="error" role="alert">{{ error }}</p>
    <div id="command-results" class="command-results" role="listbox" aria-label="搜索结果">
      <template v-for="(item, index) in results" :key="item.id">
        <div
          v-if="!index || results[index - 1]?.group !== item.group"
          class="group-title"
          role="presentation"
        >
          {{ item.group ?? "桌面操作" }}
        </div>
        <button
          :id="`command-result-${index}`"
          type="button"
          role="option"
          :aria-selected="selected === index"
          :class="{ selected: selected === index }"
          @pointermove="selected = index"
          @click="execute(index)"
        >
          <span
            ><strong>{{ item.title }}</strong
            ><small :class="{ 'desktop-tag': item.group === '已打开窗口' }">{{
              item.detail
            }}</small></span
          ><ArrowUpRight :size="16" /></button
      ></template>
      <p v-if="!results.length" class="command-empty">没有找到匹配的应用或命令</p>
    </div>
  </FormModal>
</template>
<style scoped>
.command-palette {
  width: min(640px, calc(100vw - 32px));
  background: var(--surface-glass);
  backdrop-filter: blur(24px) saturate(180%);
}
.command-palette :deep(.modal-body) {
  background: transparent;
}
.command-search {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
  border: 1px solid var(--border-strong);
  border-radius: 6px;
  background: var(--control);
  padding: 0 12px;
}
.group-title {
  padding: 12px 12px 4px;
  color: var(--accent-text);
  font-weight: 600;
  font-size: 12px;
}
.command-search:focus-within {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}
.command-search input,
.command-search input:focus-visible {
  border: 0;
  outline: 0;
  box-shadow: none;
  background: transparent;
  max-width: none;
  flex: 1;
  width: 0;
  min-width: 0;
  padding: 10px;
}
.command-search kbd,
.command-hint,
small {
  color: var(--text-muted);
  font-size: 12px;
}
.command-search kbd {
  white-space: nowrap;
  font-family: var(--font-mono);
}
.command-results {
  font-variant-numeric: tabular-nums;
  max-height: min(420px, 50vh);
  overflow-y: auto;
}
.command-results button {
  display: flex;
  align-items: center;
  justify-content: space-between;
  width: 100%;
  padding: 12px;
  text-align: left;
  color: var(--text);
  background: transparent;
  border: 1px solid transparent;
  border-radius: 6px;
}
.command-results button.selected {
  background: var(--accent-soft);
  border-color: var(--accent-border);
}
.command-results button:active {
  background: var(--control-active);
}
.command-results span {
  min-width: 0;
}
.command-results strong,
.command-results small {
  display: block;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.command-results small {
  margin-top: 4px;
}
.desktop-tag {
  width: fit-content;
  max-width: 100%;
  padding: 2px 6px;
  border-radius: 4px;
  color: var(--accent-text);
  background: var(--surface-subtle);
}
.command-empty {
  padding: 24px;
  text-align: center;
  color: var(--text-muted);
}
</style>
