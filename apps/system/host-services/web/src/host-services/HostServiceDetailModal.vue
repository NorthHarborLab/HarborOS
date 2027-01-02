<script setup lang="ts">
import { operationMessage } from "../operationMessages";
import {
  AppLoadingState,
  AppPageTransition,
  clipboardMessage,
  copyTextToClipboard,
  FormModal,
  type AppFeedbackController,
  type DesktopHostServiceDetail,
  type DesktopHostServiceItem,
  type DesktopHostServiceLogs,
} from "@mistyberry/desktop-sdk";
import { Check, Copy, FileCode2, Info, RefreshCw, Search, Terminal } from "lucide-vue-next";
import { computed, onBeforeUnmount, ref, watch } from "vue";
import {
  classifyLogPriority,
  classifyServiceRuntimeTone,
  classifyUnitFileTone,
  formatBytes,
  formatCpuPercent,
  formatCpuTimeMs,
  formatDateTime,
  formatServiceRuntimeLabel,
  formatUnitFileLabel,
  resolveServiceMemoryBytes,
} from "./helpers";

export type ServiceDetailTab = "overview" | "logs" | "config";

const props = defineProps<{
  open: boolean;
  activeTab: ServiceDetailTab;
  service?: DesktopHostServiceItem;
  detail?: DesktopHostServiceDetail;
  logs?: DesktopHostServiceLogs;
  detailLoading: boolean;
  logsLoading: boolean;
  logLines: number;
  logSearch: string;
  feedback: AppFeedbackController;
}>();

const emit = defineEmits<{
  close: [];
  "update:activeTab": [tab: ServiceDetailTab];
  "query-logs": [payload: { lines: number; search: string }];
  "refresh-detail": [];
}>();

const localLines = ref(100);
const localSearch = ref("");
const copied = ref(false);
let copyTimer: number | undefined;

watch(
  () => [props.open, props.logLines, props.logSearch] as const,
  ([open, lines, search]) => {
    if (!open) return;
    localLines.value = lines;
    localSearch.value = search;
    copied.value = false;
  },
  { immediate: true },
);

const effectiveService = computed(() => props.detail?.service ?? props.service);

const unitLines = computed(() => {
  const raw = props.detail?.unitFileContent ?? "";
  if (!raw) return [];
  return raw.replace(/\r\n/g, "\n").split("\n");
});

const lineOptions = [100, 200, 500] as const;

function switchTab(tab: ServiceDetailTab): void {
  emit("update:activeTab", tab);
}

function submitLogFilter(): void {
  emit("query-logs", { lines: localLines.value, search: localSearch.value.trim() });
}

function selectLineCount(count: number): void {
  localLines.value = count;
  emit("query-logs", { lines: count, search: localSearch.value.trim() });
}

async function copyUnitFile(): Promise<void> {
  const content = props.detail?.unitFileContent;
  if (!content) return;
  try {
    if (!(await copyTextToClipboard(content))) {
      await props.feedback.tip.error(clipboardMessage("copyFailed"));
      return;
    }
    copied.value = true;
    void props.feedback.tip.success(operationMessage("copiedUnitConfig"));
    if (copyTimer !== undefined) window.clearTimeout(copyTimer);
    copyTimer = window.setTimeout(() => {
      copied.value = false;
    }, 1800);
  } catch {
    copied.value = false;
    await props.feedback.tip.error(clipboardMessage("copyFailed"));
  }
}

onBeforeUnmount(() => {
  if (copyTimer !== undefined) window.clearTimeout(copyTimer);
});
</script>

<template>
  <FormModal
    :open="open"
    :title="effectiveService ? `服务详情 — ${effectiveService.unitName}` : '服务详情'"
    :maximizable="true"
    :show-reset="false"
    confirm-text="关闭"
    class="hs-detail-modal"
    @cancel="emit('close')"
    @confirm="emit('close')"
  >
    <template v-if="effectiveService" #title-extra>
      <span
        class="hs-status-pill"
        :data-tone="
          classifyServiceRuntimeTone(effectiveService.activeState, effectiveService.subState)
        "
      >
        {{ formatServiceRuntimeLabel(effectiveService.activeState, effectiveService.subState) }}
      </span>
    </template>

    <slot />
    <div class="hs-detail-shell">
      <div class="hs-tab-bar" role="tablist" aria-label="服务详情视图">
        <button
          type="button"
          role="tab"
          class="hs-tab-btn"
          :class="{ active: activeTab === 'overview' }"
          :aria-selected="activeTab === 'overview'"
          @click="switchTab('overview')"
        >
          <Info :size="14" />
          运行概览
        </button>
        <button
          type="button"
          role="tab"
          class="hs-tab-btn"
          :class="{ active: activeTab === 'logs' }"
          :aria-selected="activeTab === 'logs'"
          @click="switchTab('logs')"
        >
          <Terminal :size="14" />
          实时日志 (journalctl)
        </button>
        <button
          type="button"
          role="tab"
          class="hs-tab-btn"
          :class="{ active: activeTab === 'config' }"
          :aria-selected="activeTab === 'config'"
          @click="switchTab('config')"
        >
          <FileCode2 :size="14" />
          Unit 配置文件
        </button>

        <span class="hs-spacer" />

        <button
          v-if="activeTab !== 'logs'"
          type="button"
          class="button"
          :disabled="detailLoading"
          @click="emit('refresh-detail')"
        >
          <RefreshCw :size="14" :class="{ 'hs-spin': detailLoading }" />
          刷新详情
        </button>
      </div>

      <AppPageTransition :page-key="activeTab" direction="horizontal">
        <section v-if="activeTab === 'overview'" class="hs-tab-panel">
          <AppLoadingState v-if="detailLoading && !detail" />
          <div v-else-if="effectiveService" class="hs-overview-grid">
            <div class="hs-kv-card">
              <span class="hs-kv-label">服务单元 (Unit)</span>
              <strong class="hs-mono">{{ effectiveService.unitName }}</strong>
            </div>
            <div class="hs-kv-card">
              <span class="hs-kv-label">运行状态 (Active / Sub)</span>
              <div>
                <span
                  class="hs-status-pill"
                  :data-tone="
                    classifyServiceRuntimeTone(
                      effectiveService.activeState,
                      effectiveService.subState,
                    )
                  "
                >
                  {{
                    formatServiceRuntimeLabel(
                      effectiveService.activeState,
                      effectiveService.subState,
                    )
                  }}
                </span>
              </div>
            </div>
            <div class="hs-kv-card">
              <span class="hs-kv-label">开机自启 (UnitFileState)</span>
              <div>
                <span
                  class="hs-status-pill"
                  :data-tone="classifyUnitFileTone(effectiveService.unitFileState)"
                >
                  {{ formatUnitFileLabel(effectiveService.unitFileState) }}
                </span>
              </div>
            </div>
            <div class="hs-kv-card">
              <span class="hs-kv-label">加载状态 (LoadState)</span>
              <strong class="hs-mono">{{ effectiveService.loadState || "—" }}</strong>
            </div>
            <div class="hs-kv-card">
              <span class="hs-kv-label">主进程 PID (MainPID)</span>
              <strong class="hs-mono hs-num">
                {{ effectiveService.mainPid > 0 ? effectiveService.mainPid : "—" }}
              </strong>
            </div>
            <div class="hs-kv-card">
              <span class="hs-kv-label">当前内存占用 (Memory)</span>
              <strong class="hs-num">{{
                formatBytes(resolveServiceMemoryBytes(effectiveService))
              }}</strong>
            </div>
            <div class="hs-kv-card">
              <span class="hs-kv-label">实时 CPU 使用率 / 累计时间</span>
              <strong class="hs-num">
                {{ formatCpuPercent(effectiveService.cpuUsagePercent) }} ·
                {{ formatCpuTimeMs(detail?.cpuTimeMs) }}
              </strong>
            </div>
            <div class="hs-kv-card">
              <span class="hs-kv-label">最近退出码 (ExecMainStatus)</span>
              <strong class="hs-mono hs-num">
                {{
                  detail?.execMainStatus !== null && detail?.execMainStatus !== undefined
                    ? detail.execMainStatus
                    : "—"
                }}
              </strong>
            </div>
            <div class="hs-kv-card hs-span-2">
              <span class="hs-kv-label">活跃起始时间 (ActiveEnterTimestamp)</span>
              <strong class="hs-num">{{ formatDateTime(effectiveService.activeSince) }}</strong>
            </div>
            <div class="hs-kv-card hs-span-2">
              <span class="hs-kv-label">Unit 文件路径 (FragmentPath)</span>
              <strong class="hs-mono hs-break">{{ detail?.fragmentPath || "—" }}</strong>
            </div>
            <div class="hs-kv-card hs-span-2">
              <span class="hs-kv-label">服务描述</span>
              <strong>{{
                effectiveService.description || effectiveService.displayName || "—"
              }}</strong>
            </div>
          </div>
        </section>

        <section v-else-if="activeTab === 'logs'" class="hs-tab-panel hs-log-panel">
          <div class="hs-log-toolbar">
            <div class="hs-seg-group" role="group" aria-label="日志行数">
              <button
                v-for="count in lineOptions"
                :key="count"
                type="button"
                class="hs-seg-btn hs-num"
                :class="{ active: localLines === count }"
                @click="selectLineCount(count)"
              >
                最近 {{ count }} 行
              </button>
            </div>

            <form class="hs-search-form" role="search" @submit.prevent="submitLogFilter">
              <Search :size="14" aria-hidden="true" />
              <input
                v-model="localSearch"
                type="search"
                placeholder="按关键字筛选日志并回车…"
                aria-label="筛选服务日志"
              />
            </form>

            <button type="button" class="button" :disabled="logsLoading" @click="submitLogFilter">
              <RefreshCw :size="14" :class="{ 'hs-spin': logsLoading }" />
              刷新
            </button>
          </div>

          <div class="hs-log-viewport">
            <AppLoadingState v-if="logsLoading && !logs?.items.length" />
            <div v-else-if="!logs?.items.length" class="hs-empty-panel">
              当前筛选条件下暂无 journalctl 日志记录
            </div>
            <div v-else class="hs-log-list">
              <div v-for="(entry, idx) in logs.items" :key="idx" class="hs-log-row">
                <span class="hs-log-time hs-num">{{ formatDateTime(entry.timestamp) }}</span>
                <span class="hs-log-prio" :data-tone="classifyLogPriority(entry.priority).tone">
                  {{ classifyLogPriority(entry.priority).label }}
                </span>
                <span class="hs-log-pid hs-num">
                  {{ entry.pid !== null ? `[${entry.pid}]` : "" }}
                </span>
                <span class="hs-log-msg">{{ entry.message }}</span>
              </div>
            </div>
          </div>
        </section>

        <section v-else class="hs-tab-panel hs-config-panel">
          <div class="hs-config-toolbar">
            <span class="hs-mono hs-muted hs-truncate">
              {{ detail?.fragmentPath || effectiveService?.unitName || "Unit 配置" }}
            </span>
            <button
              type="button"
              class="button"
              :disabled="!detail?.unitFileContent"
              @click="copyUnitFile"
            >
              <Check v-if="copied" :size="14" />
              <Copy v-else :size="14" />
              {{ copied ? "已复制" : "复制配置" }}
            </button>
          </div>

          <div class="hs-code-viewport">
            <AppLoadingState v-if="detailLoading && !detail" />
            <div v-else-if="!unitLines.length" class="hs-empty-panel">
              未读取到 Unit 配置文件内容
            </div>
            <div v-else class="hs-code-table">
              <div v-for="(line, index) in unitLines" :key="index" class="hs-code-line">
                <span class="hs-code-gutter hs-num">{{ index + 1 }}</span>
                <span class="hs-code-text">{{ line || " " }}</span>
              </div>
            </div>
          </div>
        </section>
      </AppPageTransition>
    </div>
  </FormModal>
</template>
