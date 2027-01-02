<script setup lang="ts">
import { AlertTriangle, Loader2, RefreshCw, Search, X } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { ENGINE_META } from "../../definitions/constants";
import { extractErrorMessage } from "../../helpers/writeConfirmation";
import { t } from "../../locale";
import SchemaLocalConfirmModal from "./SchemaLocalConfirmModal.vue";
import type { SchemaApi } from "./schemaApi";
import { toRelationalEngine } from "./schemaHelpers";
import { st } from "./schemaLocale";
import type {
  RelationalDbEngine,
  RunConfirmedWriteFn,
  SchemaTargetRef,
  ServerSessionItem,
} from "./schemaTypes";
import { useSchemaWriteConfirm } from "./useSchemaWriteConfirm";

const props = withDefaults(
  defineProps<{
    engine: RelationalDbEngine;
    target: SchemaTargetRef;
    targetLabel: string;
    schemaApi: SchemaApi;
    readOnly?: boolean;
    runConfirmedWrite?: RunConfirmedWriteFn;
  }>(),
  {
    readOnly: false,
    runConfirmedWrite: undefined,
  },
);

const emit = defineEmits<{
  "loading-change": [busy: boolean];
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
}>();

const { promptState, approvePrompt, cancelPrompt, runConfirmed } = useSchemaWriteConfirm(
  () => props.runConfirmedWrite,
);

const relEngine = computed(() => toRelationalEngine(props.engine));
const loading = ref(false);
const loadError = ref<string | null>(null);

watch(loading, (busy) => emit("loading-change", busy), { immediate: true });
const actingPid = ref<string | null>(null);
const sessions = ref<ServerSessionItem[]>([]);
const filterKeyword = ref("");
const activeOnly = ref(false);
const autoRefresh = ref(false);
let refreshTimer: number | undefined;

const filteredSessions = computed(() => {
  const kw = filterKeyword.value.trim().toLowerCase();
  return sessions.value.filter((s) => {
    if (activeOnly.value) {
      const lowerState = s.state.toLowerCase();
      const isIdle = lowerState === "idle" || lowerState === "sleep";
      if (isIdle && !s.blockingPid) return false;
    }
    if (!kw) return true;
    return (
      s.pid.toLowerCase().includes(kw) ||
      s.user.toLowerCase().includes(kw) ||
      s.database.toLowerCase().includes(kw) ||
      s.state.toLowerCase().includes(kw) ||
      s.query.toLowerCase().includes(kw)
    );
  });
});

async function loadSessions(): Promise<void> {
  if (relEngine.value === "sqlite" || loading.value) return;
  loading.value = true;
  loadError.value = null;
  try {
    sessions.value = await props.schemaApi.listServerSessions(props.target);
  } catch (error) {
    const msg = extractErrorMessage(error, st("加载服务器会话失败"));
    loadError.value = msg;
    emit("notify", msg, "error");
  } finally {
    loading.value = false;
  }
}

async function handleKillSession(session: ServerSessionItem, cancelOnly: boolean): Promise<void> {
  if (actingPid.value || props.readOnly) return;
  actingPid.value = session.pid;
  try {
    const sqlHint =
      relEngine.value === "postgres"
        ? cancelOnly
          ? `SELECT pg_cancel_backend(${session.pid});`
          : `SELECT pg_terminate_backend(${session.pid});`
        : cancelOnly
          ? `KILL QUERY ${session.pid};`
          : `KILL ${session.pid};`;

    const outcome = await runConfirmed({
      title: cancelOnly ? st("确认取消会话当前查询") : st("确认强制终止服务器会话"),
      targetLabel: `${props.targetLabel} · PID ${session.pid}`,
      engineLabel: ENGINE_META[relEngine.value].label,
      operationKindLabel: cancelOnly ? "CANCEL QUERY" : "TERMINATE SESSION",
      previewText: `${sqlHint}\n-- User: ${session.user}, State: ${session.state}\n-- ${session.query}`,
      attempt: (confirmWrite) =>
        props.schemaApi.killServerSession({
          ...props.target,
          pid: session.pid,
          cancelOnly,
          confirmWrite,
        }),
    });
    if (!outcome.confirmed) return;
    emit("notify", st("已发送会话控制指令"), "success");
    await loadSessions();
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("终止会话失败")), "error");
  } finally {
    actingPid.value = null;
  }
}

function stopTimer(): void {
  if (refreshTimer !== undefined) {
    window.clearInterval(refreshTimer);
    refreshTimer = undefined;
  }
}

watch(autoRefresh, (enabled) => {
  stopTimer();
  if (enabled && relEngine.value !== "sqlite") {
    refreshTimer = window.setInterval(() => {
      void loadSessions();
    }, 5000);
  }
});

onMounted(() => {
  void loadSessions();
});

onBeforeUnmount(() => {
  stopTimer();
  emit("loading-change", false);
});
</script>

<template>
  <section class="ns-designer-pane" data-testid="server-monitor-pane">
    <div class="db-pane-actionbar">
      <div class="db-actionbar-left">
        <form role="search" class="db-composite-search" style="width: 240px" @submit.prevent>
          <Search :size="14" class="db-search-icon" />
          <input
            v-model="filterKeyword"
            type="search"
            class="db-composite-input"
            :placeholder="st('过滤用户或库或SQL')"
            :aria-label="st('过滤用户或库或SQL')"
          />
          <button
            v-if="filterKeyword"
            type="button"
            class="db-mini-icon-btn"
            :aria-label="t('清除过滤')"
            @click="filterKeyword = ''"
          >
            <X :size="14" />
          </button>
        </form>

        <label class="ns-priv-check">
          <input v-model="activeOnly" type="checkbox" />
          <span>{{ st("仅显示阻塞或活跃会话") }}</span>
        </label>

        <label class="ns-priv-check">
          <input v-model="autoRefresh" type="checkbox" />
          <span>{{ st("自动刷新5秒") }}</span>
        </label>
      </div>

      <div class="db-actionbar-right">
        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="loading || relEngine === 'sqlite'"
          @click="loadSessions"
        >
          <RefreshCw :size="14" :class="{ 'db-spin': loading }" />
          <span>{{ t("刷新") }}</span>
        </button>
      </div>
    </div>

    <div class="ns-designer-body">
      <div
        v-if="loading && sessions.length === 0"
        class="ns-loading-overlay"
        role="status"
        aria-busy="true"
        aria-live="polite"
      >
        <Loader2 :size="16" class="db-spin" />
        <span>{{ st("正在加载服务器会话…") }}</span>
      </div>

      <div v-else-if="loadError" class="ns-error-overlay" role="alert">
        <div class="ns-error-card">
          <AlertTriangle :size="16" class="ns-error-icon" />
          <strong>{{ st("加载服务器会话失败") }}</strong>
          <p>{{ loadError }}</p>
          <button type="button" class="button primary" @click="loadSessions">
            <RefreshCw :size="14" />
            <span>{{ t("重试") }}</span>
          </button>
        </div>
      </div>

      <div v-else-if="relEngine === 'sqlite'" class="db-pane-placeholder">
        {{ st("当前引擎不支持实时服务器会话进程监控") }}
      </div>

      <div v-else-if="filteredSessions.length === 0 && !loading" class="db-pane-placeholder">
        {{ st("暂无匹配的服务器会话") }}
      </div>

      <div v-else class="ns-grid-scroll">
        <table class="ns-data-table">
          <thead>
            <tr>
              <th style="width: 84px">{{ st("会话ID") }}</th>
              <th style="width: 120px">{{ st("用户") }}</th>
              <th style="width: 136px">{{ st("客户端主机") }}</th>
              <th style="width: 116px">{{ st("数据库") }}</th>
              <th style="width: 110px">{{ st("当前状态") }}</th>
              <th style="width: 88px" class="db-tabular">{{ st("持续秒数") }}</th>
              <th style="width: 150px">{{ st("等待事件或阻塞源") }}</th>
              <th>{{ st("正在执行SQL") }}</th>
              <th style="width: 148px">{{ t("操作") }}</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="sess in filteredSessions" :key="sess.pid">
              <td class="db-mono db-tabular">{{ sess.pid }}</td>
              <td class="db-mono">{{ sess.user }}</td>
              <td class="db-mono db-muted-text">{{ sess.host || "—" }}</td>
              <td class="db-mono">{{ sess.database || "—" }}</td>
              <td>
                <span
                  class="db-pill"
                  :data-tone="
                    sess.blockingPid
                      ? 'danger'
                      : sess.state.toLowerCase().includes('active') ||
                          sess.state.toLowerCase().includes('query')
                        ? 'success'
                        : 'neutral'
                  "
                >
                  {{ sess.state }}
                </span>
              </td>
              <td class="db-mono db-tabular">{{ sess.durationSeconds }}s</td>
              <td>
                <span v-if="sess.blockingPid" class="db-pill" data-tone="danger">
                  PID {{ sess.blockingPid }}
                </span>
                <span v-else-if="sess.waitEvent" class="db-mono db-muted-text">
                  {{ sess.waitEvent }}
                </span>
                <span v-else class="db-muted-text">—</span>
              </td>
              <td>
                <code class="db-mono">{{ sess.query || "—" }}</code>
              </td>
              <td>
                <div class="table-row-actions">
                  <button
                    type="button"
                    class="table-row-action"
                    :disabled="readOnly || actingPid === sess.pid"
                    @click="handleKillSession(sess, true)"
                  >
                    {{ st("取消查询") }}
                  </button>
                  <button
                    type="button"
                    class="table-row-action"
                    data-danger="true"
                    :disabled="readOnly || actingPid === sess.pid"
                    @click="handleKillSession(sess, false)"
                  >
                    {{ st("终止会话") }}
                  </button>
                </div>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>

    <SchemaLocalConfirmModal
      :state="promptState"
      :busy="Boolean(actingPid)"
      @approve="approvePrompt"
      @cancel="cancelPrompt"
    />
  </section>
</template>
