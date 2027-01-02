<script setup lang="ts">
import { operationMessage } from "../operationMessages";
import {
  clipboardMessage,
  copyTextToClipboard,
  type AppFeedbackController,
  type DesktopHostPackageJob,
  type DesktopHostPackageJobLogLine,
} from "@mistyberry/desktop-sdk";
import { Check, ChevronDown, ChevronUp, Copy, LoaderCircle, Terminal, X } from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, ref, watch } from "vue";
import {
  classifyPackageJobStatus,
  formatJobHeadline,
  formatLogTimeHms,
  isTerminalPackageJobStatus,
} from "./helpers";

const props = defineProps<{
  job?: DesktopHostPackageJob;
  logs: readonly DesktopHostPackageJobLogLine[];
  expanded: boolean;
  feedback: AppFeedbackController;
}>();

const emit = defineEmits<{
  "update:expanded": [value: boolean];
  close: [];
}>();

const viewportRef = ref<HTMLElement>();
const copied = ref(false);
let copyTimer: number | undefined;

const statusInfo = computed(() =>
  props.job ? classifyPackageJobStatus(props.job.status) : undefined,
);
const isRunning = computed(() =>
  props.job ? !isTerminalPackageJobStatus(props.job.status) : false,
);
const headline = computed(() => (props.job ? formatJobHeadline(props.job) : ""));

const exitCodeTone = computed(() => {
  const code = props.job?.exitCode;
  if (code === null || code === undefined) return "neutral";
  return code === 0 ? "success" : "danger";
});

watch(
  () => [props.logs.length, props.expanded] as const,
  async ([, isExpanded]) => {
    if (!isExpanded) return;
    await nextTick();
    const el = viewportRef.value;
    if (el) {
      el.scrollTop = el.scrollHeight;
    }
  },
);

async function copyAllLogs(): Promise<void> {
  if (!props.logs.length) return;
  const text = props.logs.map((item) => item.line).join("\n");
  try {
    if (!(await copyTextToClipboard(text))) {
      await props.feedback.tip.error(clipboardMessage("copyFailed"));
      return;
    }
    copied.value = true;
    void props.feedback.tip.success(operationMessage("copiedJobLogs"));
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
  <section
    v-if="job"
    class="hp-terminal-panel"
    :class="{ collapsed: !expanded }"
    aria-label="软件包变更流式任务终端"
    data-testid="host-packages-terminal"
  >
    <header class="hp-terminal-header">
      <button
        type="button"
        class="hp-terminal-toggle-title"
        :aria-expanded="expanded"
        @click="emit('update:expanded', !expanded)"
      >
        <LoaderCircle v-if="isRunning" :size="14" class="hp-spin" />
        <Terminal v-else :size="14" />
        <strong class="hp-terminal-headline">{{ headline }}</strong>
      </button>

      <div class="hp-terminal-meta">
        <span v-if="statusInfo" class="hp-status-pill" :data-tone="statusInfo.tone">
          {{ statusInfo.label }}
        </span>

        <span
          v-if="job.exitCode !== null && job.exitCode !== undefined"
          class="hp-status-pill hp-num"
          :data-tone="exitCodeTone"
          data-testid="host-packages-job-exit-code"
        >
          退出码 {{ job.exitCode }}
        </span>

        <span class="hp-terminal-count hp-num">{{ logs.length }} 行</span>

        <button type="button" class="button" :disabled="logs.length === 0" @click="copyAllLogs">
          <Check v-if="copied" :size="14" />
          <Copy v-else :size="14" />
          {{ copied ? "已复制" : "复制日志" }}
        </button>

        <button
          type="button"
          class="hp-icon-btn"
          :aria-label="expanded ? '折叠终端面板' : '展开终端面板'"
          @click="emit('update:expanded', !expanded)"
        >
          <ChevronDown v-if="expanded" :size="16" />
          <ChevronUp v-else :size="16" />
        </button>

        <button
          type="button"
          class="hp-icon-btn"
          :disabled="isRunning"
          aria-label="关闭终端面板"
          @click="emit('close')"
        >
          <X :size="16" />
        </button>
      </div>
    </header>

    <div v-show="expanded" class="hp-terminal-body">
      <div ref="viewportRef" class="hp-terminal-viewport">
        <div v-if="logs.length === 0" class="hp-terminal-empty">
          {{ isRunning ? "正在等待后台包管理事务流式输出…" : "本次作业无终端文本输出" }}
        </div>
        <div v-else class="hp-terminal-lines">
          <div
            v-for="entry in logs"
            :key="entry.seq"
            class="hp-terminal-line"
            :data-stream="entry.stream"
          >
            <span class="hp-term-seq hp-num">#{{ entry.seq }}</span>
            <span class="hp-term-time hp-num">{{ formatLogTimeHms(entry.timestamp) }}</span>
            <span class="hp-term-stream">{{ entry.stream === "stderr" ? "ERR" : "OUT" }}</span>
            <span class="hp-term-text">{{ entry.line || " " }}</span>
          </div>
        </div>
      </div>
    </div>
  </section>
</template>
