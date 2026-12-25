<script setup lang="ts">
import { t } from "../locale";
import { Play, Trash2 } from "lucide-vue-next";
import { ref } from "vue";
import type { RedisConsoleHistoryItem } from "../definitions/types";

const props = defineProps<{
  history: RedisConsoleHistoryItem[];
  busy: boolean;
  canQuery: boolean;
  canWrite: boolean;
  readOnlyConnection: boolean;
}>();

const emit = defineEmits<{
  execute: [commandLine: string];
  clear: [];
}>();

const commandDraft = ref("");
const historyCursor = ref(-1);

const quickCommands = ["PING", "INFO server", "DBSIZE", "SCAN 0 MATCH * COUNT 20"] as const;

function handleSubmit(): void {
  const trimmed = commandDraft.value.trim();
  if (!trimmed || props.busy) return;
  emit("execute", trimmed);
  commandDraft.value = "";
  historyCursor.value = -1;
}

function handleKeydown(event: KeyboardEvent): void {
  if (props.history.length === 0) return;
  if (event.key === "ArrowUp") {
    event.preventDefault();
    const nextIdx = Math.min(props.history.length - 1, historyCursor.value + 1);
    historyCursor.value = nextIdx;
    commandDraft.value = props.history[props.history.length - 1 - nextIdx]?.commandLine ?? "";
  } else if (event.key === "ArrowDown") {
    event.preventDefault();
    const nextIdx = historyCursor.value - 1;
    if (nextIdx < 0) {
      historyCursor.value = -1;
      commandDraft.value = "";
    } else {
      historyCursor.value = nextIdx;
      commandDraft.value = props.history[props.history.length - 1 - nextIdx]?.commandLine ?? "";
    }
  }
}
</script>

<template>
  <section class="db-redis-console-pane" data-testid="redis-console-pane">
    <div class="db-pane-actionbar">
      <div class="db-actionbar-left">
        <span class="db-muted-text">{{ t("快捷命令") }}</span>
        <button
          v-for="cmd in quickCommands"
          :key="cmd"
          type="button"
          class="db-quick-chip db-mono"
          :disabled="busy || (!canQuery && !canWrite)"
          @click="emit('execute', cmd)"
        >
          {{ cmd }}
        </button>
      </div>

      <div class="db-actionbar-right">
        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="history.length === 0"
          @click="emit('clear')"
        >
          <Trash2 :size="14" />
          <span>{{ t("清空输出") }}</span>
        </button>
      </div>
    </div>

    <div class="db-redis-console-log">
      <div v-if="history.length === 0" class="db-pane-placeholder">
        {{ t("按回车执行命令。写操作需要确认，KEYS、FLUSHALL、CONFIG 等高危命令不可用。") }}
      </div>

      <article
        v-for="entry in history"
        :key="entry.id"
        class="db-console-entry"
        :class="{ 'is-error': entry.isError }"
      >
        <header class="db-console-entry-head db-tabular">
          <code class="db-console-cmd db-mono">&gt; {{ entry.commandLine }}</code>
          <div class="db-console-meta">
            <span
              class="db-pill"
              :data-tone="entry.isError ? 'danger' : entry.isWrite ? 'warning' : 'info'"
            >
              {{ entry.isError ? "ERROR" : entry.isWrite ? "WRITE" : "READ" }}
            </span>
            <span class="db-stat-chip">{{ entry.durationMs }} ms</span>
            <small class="db-muted-text">{{ entry.executedAt }}</small>
          </div>
        </header>
        <pre class="db-console-output db-mono">{{ entry.output }}</pre>
      </article>
    </div>

    <form class="db-console-input-bar" @submit.prevent="handleSubmit">
      <span class="db-console-prompt db-mono">redis&gt;</span>
      <input
        v-model="commandDraft"
        type="text"
        class="db-console-input db-mono"
        :disabled="busy || (!canQuery && !canWrite)"
        autocomplete="off"
        :placeholder="
          readOnlyConnection
            ? t('输入只读 Redis 命令（例如 GET key / HGETALL user:1 / TTL key）…')
            : t('输入 Redis 命令（回车执行，↑/↓ 切换历史）…')
        "
        @keydown="handleKeydown"
      />
      <button
        type="submit"
        class="button db-toolbar-btn primary"
        :disabled="busy || !commandDraft.trim() || (!canQuery && !canWrite)"
      >
        <Play :size="14" />
        <span>{{ busy ? t("执行中…") : t("执行") }}</span>
      </button>
    </form>
  </section>
</template>
