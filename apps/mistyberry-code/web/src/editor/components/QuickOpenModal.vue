<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import FileIcon from "../extensions/FileIcon.vue";
import { FileCode2, Search } from "lucide-vue-next";
import { computed, ref, watch, nextTick } from "vue";
import { gitStatusTone } from "../definitions/constants";
import type { QuickOpenCandidate } from "../definitions/types";
import { filterQuickOpenCandidates } from "../helpers/searchAndShortcuts";

const props = defineProps<{
  open: boolean;
  query: string;
  scanning: boolean;
  candidates: readonly QuickOpenCandidate[];
}>();

const emit = defineEmits<{
  "update:query": [value: string];
  select: [target: string];
  close: [];
}>();

const highlightedIndex = ref(0);
const list = ref<HTMLElement>();
watch(highlightedIndex, async (index) => {
  await nextTick();
  list.value?.children[index]?.scrollIntoView({ block: "nearest" });
});

const filtered = computed(() => filterQuickOpenCandidates(props.candidates, props.query, 50));

watch(
  () => [props.open, props.query] as const,
  () => {
    highlightedIndex.value = 0;
  },
);

function onQueryInput(event: Event): void {
  emit("update:query", (event.target as HTMLInputElement).value);
}

function moveSelection(delta: number): void {
  const count = filtered.value.length;
  if (count === 0) return;
  highlightedIndex.value = (highlightedIndex.value + delta + count) % count;
}

function confirmCurrent(): void {
  const picked = filtered.value[highlightedIndex.value];
  const raw = props.query.trim();
  const lineSuffixMatch = /:(\d+(?::\d+)?)$/.exec(raw);
  if (picked) {
    const suffix = lineSuffixMatch?.[1] ? `:${lineSuffixMatch[1]}` : "";
    emit("select", `${picked.relativePath}${suffix}`);
    return;
  }
  if (raw) {
    emit("select", raw);
  }
}
</script>

<template>
  <FormModal
    class="hw-compact-modal cs-quick-dialog"
    :open="props.open"
    title="快速跳转文件 (Ctrl+P)"
    confirm-text="打开文件"
    :show-reset="false"
    :maximizable="false"
    :confirm-disabled="!props.query.trim() && filtered.length === 0"
    @cancel="emit('close')"
    @confirm="confirmCurrent"
  >
    <div class="cs-quick-open-body">
      <div class="cs-composite-search">
        <Search :size="14" class="cs-search-lead-icon" />
        <input
          type="text"
          class="cs-composite-input"
          data-modal-title-field
          placeholder="输入文件名或相对路径（支持 path/file.ts:行:列）…"
          aria-label="快速跳转文件搜索词"
          :value="props.query"
          @input="onQueryInput"
          @keydown.down.prevent="moveSelection(1)"
          @keydown.up.prevent="moveSelection(-1)"
          @keydown.enter.stop.prevent="!$event.isComposing && confirmCurrent()"
        />
        <span v-if="props.scanning" class="cs-quick-scan-hint">索引中…</span>
      </div>

      <div v-if="filtered.length === 0" class="cs-quick-empty">
        <span v-if="props.query.trim()">
          未匹配已索引文件，按“打开文件”将尝试直接读取相对路径
          <code>{{ props.query.trim() }}</code>
        </span>
        <span v-else>当前工作区暂无可展示文件。</span>
      </div>

      <div v-else ref="list" class="cs-quick-list" role="listbox" aria-label="匹配文件列表">
        <button
          v-for="(item, index) in filtered"
          :key="item.relativePath"
          type="button"
          role="option"
          :aria-selected="index === highlightedIndex"
          class="cs-quick-row"
          :class="{ 'is-highlighted': index === highlightedIndex }"
          @mouseenter="highlightedIndex = index"
          @click="
            highlightedIndex = index;
            confirmCurrent();
          "
        >
          <FileIcon :path="item.relativePath"
            ><FileCode2 :size="14" class="cs-quick-file-icon"
          /></FileIcon>
          <span class="cs-quick-name">{{ item.name }}</span>
          <span v-if="item.directory" class="cs-quick-dir">{{ item.directory }}</span>
          <span v-if="item.isOpenTab" class="cs-quick-open-tag">已打开</span>
          <span
            v-if="item.gitStatus"
            class="cs-git-badge"
            :data-tone="gitStatusTone(item.gitStatus)"
          >
            {{ item.gitStatus }}
          </span>
        </button>
      </div>
    </div>
  </FormModal>
</template>
