<script setup lang="ts">
import { t } from "../i18n";
import { client } from "../desktop";
import type {
  DesktopHostDockerContainerItem,
  DesktopHostDockerContainerLogs,
} from "@harbor/desktop-sdk";
import { Check, Copy, Info, RefreshCw, Search, X } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, nextTick } from "vue";
import { LOG_TAIL_OPTIONS } from "../definitions/constants";
import type { HostDockerModuleApi } from "../api";
import { errorMessage, formatDateTime } from "../helpers";

const props = defineProps<{ api: HostDockerModuleApi }>();
const emit = defineEmits<{ notify: [message: string, kind: "error"] }>();
const containerId = defineModel<string>({ required: true });
const containers = ref<DesktopHostDockerContainerItem[]>([]);
const logs = ref<DesktopHostDockerContainerLogs>();
const loading = ref(false);
const loadingOptions = ref(false);
const errorText = ref("");
let requestId = 0;
let events: EventSource | undefined;
function closeStream() {
  events?.close();
  events = undefined;
}

const tailLines = ref<number>(200);
const showTimestamps = ref(true);
const streamFilter = ref<"all" | "stdout" | "stderr">("all");
const searchDraft = ref("");
const copied = ref(false);
let copyTimer: number | undefined;

const filteredEntries = computed(() => {
  const entries = logs.value?.items ?? [];
  if (streamFilter.value === "all") return entries;
  return entries.filter((item) => item.stream === streamFilter.value);
});

async function refresh(): Promise<void> {
  closeStream();
  const id = ++requestId;
  loadingOptions.value = true;
  loading.value = false;
  logs.value = undefined;
  errorText.value = "";
  try {
    const { items } = await props.api.containers({ all: true, sortBy: "name", sortOrder: "asc" });
    if (id !== requestId) return;
    containers.value = items;
    if (!containerId.value) containerId.value = items[0]?.id ?? "";
    else if (!items.some((item) => item.id === containerId.value)) {
      containerId.value = "";
      errorText.value = t("原容器已不存在，请重新选择容器。");
    }
  } catch (error) {
    if (id !== requestId) return;
    containers.value = [];
    errorText.value = errorMessage(error, t("读取容器列表失败"));
  } finally {
    if (id === requestId) loadingOptions.value = false;
  }
  if (!errorText.value) await triggerQuery();
}

async function triggerQuery(): Promise<void> {
  await nextTick();
  if (!containerId.value || loadingOptions.value) return;
  closeStream();
  const id = ++requestId;
  loading.value = true;
  copied.value = false;
  logs.value = undefined;
  errorText.value = "";
  try {
    const selected = containerId.value;
    const query = {
      tail: tailLines.value,
      timestamps: showTimestamps.value,
      search: searchDraft.value.trim() || undefined,
    };
    const stream = await props.api.followLogs(selected, query);
    if (id !== requestId) {
      stream.close();
      return;
    }
    events = stream;
    logs.value = { containerId: selected, items: [], truncated: false };
    stream.onmessage = (event) => {
      if (id !== requestId || !logs.value) return;
      logs.value.items.push(JSON.parse(event.data));
      if (logs.value.items.length > tailLines.value) {
        logs.value.items.shift();
        logs.value.truncated = true;
      }
    };
    stream.addEventListener("end", () => stream.close());
    stream.onerror = () => {
      stream.close();
      if (id !== requestId) return;
      if (logs.value?.items.length) emit("notify", t("日志流已中断，请刷新重连"), "error");
      else errorText.value = t("无法连接容器日志流，请刷新重试");
    };
  } catch (error) {
    if (id === requestId) errorText.value = errorMessage(error, t("读取容器日志失败"));
  } finally {
    if (id === requestId) loading.value = false;
  }
}

defineExpose({ refresh });
onMounted(refresh);
onBeforeUnmount(() => {
  closeStream();
  requestId++;
  window.clearTimeout(copyTimer);
});

function selectTail(count: number): void {
  tailLines.value = count;
  void triggerQuery();
}

function clearSearch(): void {
  searchDraft.value = "";
  void triggerQuery();
}

async function copyAllLogs(): Promise<void> {
  if (!filteredEntries.value.length) return;
  const text = filteredEntries.value
    .map((entry) => {
      const prefix = showTimestamps.value && entry.timestamp ? `[${entry.timestamp}] ` : "";
      return `${prefix}[${entry.stream}] ${entry.message}`;
    })
    .join("\n");
  try {
    await client.clipboard.writeText(text);
    copied.value = true;
    if (copyTimer !== undefined) window.clearTimeout(copyTimer);
    copyTimer = window.setTimeout(() => {
      copied.value = false;
    }, 1800);
  } catch {
    emit("notify", t("无法复制日志，请检查剪贴板权限。"), "error");
    copied.value = false;
  }
}
</script>

<template>
  <section class="hd-workspace" :aria-label="t('容器日志')">
    <header class="hd-subbar">
      <label for="logs-container" class="hd-log-label">{{ t("容器") }}</label>
      <select
        id="logs-container"
        class="hd-select"
        v-model="containerId"
        :disabled="loadingOptions || !containers.length"
        @change="triggerQuery"
      >
        <option value="" disabled>{{ t("选择容器") }}</option>
        <option v-for="item in containers" :key="item.id" :value="item.id">
          {{ item.name }} · {{ item.shortId }}
        </option>
      </select>
      <div class="hd-subbar-right">
        <button
          type="button"
          class="button"
          :disabled="!filteredEntries.length"
          @click="copyAllLogs"
        >
          <Check v-if="copied" :size="14" />
          <Copy v-else :size="14" />
          {{ copied ? t("已复制") : t("复制") }}
        </button>
        <button
          type="button"
          class="button"
          :disabled="loading || !containerId || loadingOptions"
          @click="triggerQuery"
        >
          <RefreshCw :size="14" :class="{ 'hd-spin': loading }" />
          {{ t("刷新日志") }}
        </button>
      </div>
    </header>

    <div v-if="containerId && !loadingOptions" class="hd-drawer-toolbar">
      <div class="hd-pills" role="group" :aria-label="t('尾部读取行数')">
        <button
          v-for="count in LOG_TAIL_OPTIONS"
          :key="count"
          type="button"
          class="hd-pill hd-num"
          :class="{ active: tailLines === count }"
          @click="selectTail(count)"
        >
          {{ count }} {{ t("行") }}
        </button>
      </div>

      <select v-model="streamFilter" class="hd-select" :aria-label="t('输出流筛选')">
        <option value="all">{{ t("全部流 (stdout + stderr)") }}</option>
        <option value="stdout">{{ t("仅 stdout") }}</option>
        <option value="stderr">{{ t("仅 stderr") }}</option>
      </select>

      <label class="square-switch-row">
        <input
          v-model="showTimestamps"
          type="checkbox"
          class="square-switch-input"
          @change="triggerQuery"
        />
        <strong>{{ t("时间戳") }}</strong>
      </label>

      <form class="hd-search-form" role="search" @submit.prevent="triggerQuery">
        <Search :size="14" aria-hidden="true" />
        <input
          v-model="searchDraft"
          type="search"
          :placeholder="t('筛选日志关键字并回车…')"
          :aria-label="t('筛选容器日志')"
        />
        <button
          v-if="searchDraft"
          type="button"
          class="hd-clear-btn"
          :aria-label="t('清空日志搜索')"
          @click="clearSearch"
        >
          <X :size="14" />
        </button>
      </form>
    </div>

    <div
      v-if="logs?.truncated"
      style="flex: none; padding: 6px 14px; border-bottom: 1px solid var(--border)"
    >
      <div class="hd-alert info">
        <Info :size="14" />
        <span class="hd-num">
          {{ t("当前仅展示最近") }} {{ tailLines }}
          {{ t("条日志记录，可切换更高行数或使用关键字过滤。") }}
        </span>
      </div>
    </div>

    <div class="hd-log-viewport">
      <div v-if="errorText" class="hd-empty-state" role="alert">{{ errorText }}</div>
      <div v-else-if="loadingOptions" class="hd-empty-state">{{ t("正在读取容器列表…") }}</div>
      <div v-else-if="!containers.length" class="hd-empty-state">
        {{ t("暂无可查看日志的容器") }}
      </div>
      <div v-else-if="loading" class="hd-empty-state">{{ t("正在读取容器结构化日志…") }}</div>
      <div v-else-if="!filteredEntries.length" class="hd-empty-state">
        {{ t("当前筛选条件下暂无容器日志输出") }}
      </div>
      <div v-else class="hd-log-list">
        <div v-for="(entry, idx) in filteredEntries" :key="idx" class="hd-log-row">
          <span class="hd-log-seq">{{ idx + 1 }}</span>
          <span v-if="showTimestamps && entry.timestamp" class="hd-log-time">
            {{ formatDateTime(entry.timestamp) }}
          </span>
          <span class="hd-log-stream" :data-stream="entry.stream">
            {{ entry.stream }}
          </span>
          <span class="hd-log-msg">{{ entry.message }}</span>
        </div>
      </div>
    </div>
  </section>
</template>

<style scoped>
.hd-log-label {
  font-size: 13px;
}
#logs-container {
  max-width: min(42vw, 480px);
}
.hd-log-viewport {
  display: flex;
  flex-direction: column;
}
</style>
