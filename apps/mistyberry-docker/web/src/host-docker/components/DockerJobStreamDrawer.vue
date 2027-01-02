<script setup lang="ts">
import { t } from "../i18n";
import { client, feedback } from "../desktop";
import { Check, Copy, LoaderCircle, X } from "lucide-vue-next";
import { computed, nextTick, ref, watch } from "vue";
import type { StreamJobTrackerState } from "../definitions/types";
import {
  classifyJobStatusTone,
  formatDateTime,
  formatJobStatusLabel,
  isTerminalJobStatus,
} from "../helpers";

const props = defineProps<{
  open: boolean;
  job?: StreamJobTrackerState;
}>();

const emit = defineEmits<{
  close: [];
}>();

const viewportRef = ref<HTMLElement>();
const autoFollow = ref(true);
const copied = ref(false);
let copyTimer: number | undefined;

const isRunning = computed(() => (props.job ? !isTerminalJobStatus(props.job.status) : false));

watch(
  () => props.job?.logs.length ?? 0,
  async () => {
    if (!props.open || !autoFollow.value) return;
    await nextTick();
    if (viewportRef.value) {
      viewportRef.value.scrollTop = viewportRef.value.scrollHeight;
    }
  },
);

async function copyJobLogs(): Promise<void> {
  const lines = props.job?.logs ?? [];
  if (!lines.length) return;
  const text = lines.map((item) => `[#${item.seq}] [${item.stream}] ${item.line}`).join("\n");
  try {
    await client.clipboard.writeText(text);
    copied.value = true;
    void feedback.tip.success(t("已复制日志"));
    if (copyTimer !== undefined) window.clearTimeout(copyTimer);
    copyTimer = window.setTimeout(() => {
      copied.value = false;
    }, 1800);
  } catch {
    copied.value = false;
    void feedback.tip.error(t("无法复制日志，请检查剪贴板权限。"));
  }
}
</script>

<template>
  <Transition name="hd-drawer-fade">
    <div
      v-if="open && job"
      class="hd-drawer-backdrop"
      role="dialog"
      aria-modal="true"
      :aria-label="job.title"
      @click.self="emit('close')"
    >
      <aside class="hd-drawer">
        <header class="hd-drawer-header">
          <div class="hd-drawer-title-group">
            <h2>{{ job.title }}</h2>
            <span class="hd-status-pill" :data-tone="classifyJobStatusTone(job.status)">
              <LoaderCircle v-if="isRunning" :size="12" class="hd-spin" />
              {{ formatJobStatusLabel(job.status) }}
            </span>
          </div>
          <div style="display: inline-flex; align-items: center; gap: 6px">
            <button type="button" class="button" :disabled="!job.logs.length" @click="copyJobLogs">
              <Check v-if="copied" :size="14" />
              <Copy v-else :size="14" />
              {{ copied ? t("已复制") : t("复制输出") }}
            </button>
            <button type="button" class="button" @click="emit('close')">
              <X :size="14" />
              {{ isRunning ? t("后台运行") : t("关闭") }}
            </button>
          </div>
        </header>

        <div class="hd-drawer-toolbar">
          <span class="hd-muted hd-mono">{{ t("作业 ID:") }} {{ job.jobId }}</span>
          <span class="hd-muted">·</span>
          <span class="hd-muted hd-num">
            {{ t("开始于:") }} {{ formatDateTime(job.startedAt) }}
          </span>
          <template v-if="job.exitCode !== null">
            <span class="hd-muted">·</span>
            <span class="hd-mono hd-num">{{ t("退出码:") }} {{ job.exitCode }}</span>
          </template>
          <span class="hd-spacer" />
          <label class="square-switch-row">
            <input v-model="autoFollow" type="checkbox" class="square-switch-input" />
            <strong>{{ t("自动滚动底部") }}</strong>
          </label>
        </div>

        <div ref="viewportRef" class="hd-log-viewport">
          <div v-if="!job.logs.length" class="hd-empty-state">
            {{ isRunning ? t("正在等待守护进程返回流式输出…") : t("本次作业无标准输出记录") }}
          </div>
          <div v-else class="hd-log-list">
            <div v-for="entry in job.logs" :key="entry.seq" class="hd-log-row">
              <span class="hd-log-seq">{{ entry.seq }}</span>
              <span v-if="entry.timestamp" class="hd-log-time">
                {{ formatDateTime(entry.timestamp) }}
              </span>
              <span class="hd-log-stream" :data-stream="entry.stream">
                {{ entry.stream }}
              </span>
              <span class="hd-log-msg">{{ entry.line }}</span>
            </div>
          </div>
        </div>
      </aside>
    </div>
  </Transition>
</template>
