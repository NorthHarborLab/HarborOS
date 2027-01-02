<script setup lang="ts">
import {
  AppLoadingState,
  EmptyState,
  desktopLocale,
  useAppFeedback,
  type DesktopAppBackend,
  type DesktopLocalFileEntry,
} from "@mistyberry/desktop-sdk";
import {
  ArrowLeft,
  ArrowRight,
  ChevronLeft,
  ChevronRight,
  FolderOpen,
  LibraryBig,
  RefreshCw,
  Search,
} from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { resolveFileVisual } from "./fileIcons";
import type { Library } from "./libraries";
import { formatBytes } from "./format";

interface LibraryPage {
  items: DesktopLocalFileEntry[];
  total: number;
  sources: number;
  unavailable: number;
}
const props = defineProps<{
  backend: DesktopAppBackend;
  library: Library;
  back: boolean;
  forward: boolean;
}>();
const emit = defineEmits<{
  goBack: [];
  goForward: [];
  open: [entry: DesktopLocalFileEntry];
  locate: [path: string];
}>();
const t = (zh: string, en: string) => (desktopLocale.value === "en-US" ? en : zh);
const feedback = useAppFeedback();
const data = ref<LibraryPage>();
const busy = ref(false);
const error = ref(false);
const query = ref("");
const page = ref(1);
const pageSize = 100;
const pages = computed(() => Math.max(1, Math.ceil((data.value?.total ?? 0) / pageSize)));
let filter = "";
let timer: number | undefined;
let revision = 0;

async function load(target = page.value, silent = false) {
  const id = ++revision;
  busy.value = true;
  if (!silent) data.value = undefined;
  try {
    const response = await props.backend.request({
      path: "/libraries/" + encodeURIComponent(props.library.key),
      method: "GET",
      query: { page: target, pageSize, search: filter },
    });
    if (id !== revision) return;
    if (response.status !== 200) throw new Error("library_unavailable");
    const result = JSON.parse(response.bodyText) as LibraryPage;
    if (target > 1 && !result.items.length) return void load(1);
    page.value = target;
    data.value = result;
    error.value = false;
  } catch (err) {
    if (id !== revision) return;
    const wasHealthy = !error.value;
    error.value = true;
    data.value = undefined;
    if (!silent || wasHealthy) {
      const errText = t(
        "无法读取此库，请检查来源应用及访问权限。",
        "Cannot open this library. Check the provider apps and permissions.",
      );
      await feedback.notifyError(err, errText);
    }
  } finally {
    if (id === revision) busy.value = false;
  }
}
function search() {
  filter = query.value.trim();
  void load(1);
}
function refresh() {
  if (!busy.value) void load(page.value, true);
}
defineExpose({ refresh });
onMounted(() => {
  refresh();
  timer = window.setInterval(() => {
    if (!document.hidden) refresh();
  }, 15000);
});
onBeforeUnmount(() => {
  revision++;
  window.clearInterval(timer);
});
</script>
<template>
  <section class="lf-main library" data-testid="file-library" :aria-label="library.name">
    <header class="local-files-toolbar">
      <button
        class="lf-icon-btn"
        :disabled="!back"
        :aria-label="t('后退', 'Back')"
        @click="emit('goBack')"
      >
        <ArrowLeft :size="16" />
      </button>
      <button
        class="lf-icon-btn"
        :disabled="!forward"
        :aria-label="t('前进', 'Forward')"
        @click="emit('goForward')"
      >
        <ArrowRight :size="16" />
      </button>
      <LibraryBig :size="16" />
      <strong>{{ library.name }}</strong>
      <form class="lf-search-form" @submit.prevent="search">
        <input
          v-model="query"
          type="search"
          maxlength="120"
          :aria-label="t('搜索此库', 'Search this library')"
          :placeholder="t('按文件名搜索', 'Search by name')"
          @input="!query && search()"
        />
        <button class="lf-icon-btn" :aria-label="t('搜索', 'Search')"><Search :size="16" /></button>
      </form>
      <button
        class="lf-icon-btn"
        :aria-label="t('刷新', 'Refresh')"
        :disabled="busy"
        @click="refresh"
      >
        <RefreshCw :size="16" />
      </button>
    </header>
    <p v-if="data?.unavailable" class="lf-meta-note lf-library-note">
      {{ t("部分来源已移除或无法访问", "Some sources are missing or inaccessible") }}
    </p>
    <div v-if="data?.items.length" :key="page" class="library-list">
      <div class="library-row heading">
        <span>{{ t("名称", "Name") }}</span>
        <span>{{ t("来源目录", "Source folder") }}</span>
        <span>{{ t("大小", "Size") }}</span>
      </div>
      <div v-for="entry in data.items" :key="entry.path" class="library-row">
        <button :title="entry.path" @click="emit('open', entry)">
          <component
            :is="resolveFileVisual(entry).icon"
            :size="18"
            :style="{ color: resolveFileVisual(entry).colorVar }"
          />
          <span>{{ entry.name }}</span>
        </button>
        <button :title="entry.parentPath" @click="emit('locate', entry.parentPath)">
          <FolderOpen :size="16" />
          <span dir="auto">{{ entry.parentPath }}</span>
        </button>
        <span>{{ entry.entryKind === "file" ? formatBytes(entry.sizeBytes) : "—" }}</span>
      </div>
    </div>
    <div v-else class="library-message">
      <AppLoadingState v-if="busy" :text="t('正在读取目录…', 'Loading folders…')" />
      <EmptyState
        v-else-if="error"
        icon="lucide:library-big"
        :title="library.name"
        :description="
          t(
            '无法读取此库，请检查来源应用及访问权限。',
            'Cannot open this library. Check the provider apps and permissions.',
          )
        "
      />
      <EmptyState
        v-else-if="!data?.sources"
        icon="lucide:library-big"
        :title="library.name"
        :description="
          t(
            '此库还没有目录，请在来源应用中添加。',
            'Add folders in the app that provides this library.',
          )
        "
      />
      <EmptyState
        v-else
        icon="lucide:library-big"
        :title="
          filter
            ? t('没有匹配的项目', 'No matching items')
            : t('没有可显示的项目', 'No visible items')
        "
      />
    </div>
    <footer v-if="data" class="lf-statusbar">
      <span
        >{{ data.sources.toLocaleString(desktopLocale) }} {{ t("个来源", "sources") }} ·
        {{ data.total.toLocaleString(desktopLocale) }} {{ t("项", "items") }}</span
      >
      <div v-if="pages > 1" class="lf-nav-buttons">
        <button
          class="lf-icon-btn"
          :disabled="page === 1"
          :aria-label="t('上一页', 'Previous page')"
          @click="load(page - 1)"
        >
          <ChevronLeft :size="16" />
        </button>
        {{ page.toLocaleString(desktopLocale) }} / {{ pages.toLocaleString(desktopLocale) }}
        <button
          class="lf-icon-btn"
          :disabled="page === pages"
          :aria-label="t('下一页', 'Next page')"
          @click="load(page + 1)"
        >
          <ChevronRight :size="16" />
        </button>
      </div>
    </footer>
  </section>
</template>
<style scoped>
.library {
  font-size: 14px;
}

strong {
  flex: 1;
  font-weight: 600;
  font-size: 16px;
}
.library-list {
  flex: 1;
  overflow: auto;
}
.library-row {
  display: grid;
  grid-template-columns: minmax(0, 1.2fr) minmax(0, 1fr) 92px;
  align-items: center;
  min-height: 38px;
  gap: 8px;
  padding: 0 14px;
  border-bottom: 1px solid var(--border);
}
.library-row > span:last-child {
  text-align: right;
  font-variant-numeric: tabular-nums;
}
.heading {
  position: sticky;
  top: 0;
  background: var(--surface);
  color: var(--text-muted);
  font-size: 12px;
}
.library-row button {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
  min-height: 32px;
  padding: 0 4px;
  border: 0;
  border-radius: 4px;
  background: transparent;
  color: inherit;
  cursor: pointer;
}
.library-row button:hover {
  background: var(--control-hover);
}
.library-row button:active {
  background: var(--control-active);
}
button:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
}
.library-row button span {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.library-row button svg {
  flex: none;
  display: block;
}
.library-message {
  flex: 1;
  display: flex;
  flex-direction: column;
  justify-content: center;
  align-items: center;
  gap: 12px;
  padding: 24px;
  color: var(--text-muted);
}
.lf-library-note {
  padding: 6px 14px;
  border-bottom: 1px solid var(--border);
}
.lf-statusbar {
  min-height: 36px;
}
</style>
