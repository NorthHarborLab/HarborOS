<script setup lang="ts">
import { computed, onBeforeUnmount, ref, shallowRef } from "vue";
import { MonitorPlay, History, Square, ArrowLeft, Trash2, Globe } from "lucide-vue-next";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import { agentClient, preview, verifyPage } from "../../agentBackendClient";
import { tAgent as t } from "../agentLocale";
import { agentFeedback } from "../agentFeedback";
import {
  type Plan,
  type Report,
  type Grant,
  readPlan,
  validatePlan,
  resultLabel,
} from "../helpers/pageVerification";
import VerificationSteps from "./VerificationSteps.vue";
import VerificationResult from "./VerificationResult.vue";

const props = defineProps<{
  workspaceId: string;
  workspaceName: string;
  sessionId?: string;
  canShare: boolean;
}>();
const emit = defineEmits<{ summary: [text: string]; attach: [file: File] }>();
const view = ref<"edit" | "review" | "history" | "report" | "running">();
const draft = ref<Plan>(initial());
const report = shallowRef<Report>();
const history = shallowRef<Report[]>([]);
const busy = ref(false);
const stopping = ref(false);
const clearing = ref(false);
const fromHistory = ref(false);
const issue = computed(() => validatePlan(draft.value));
const actionLabel = computed(() => {
  switch (view.value) {
    case "review":
      return t("确认并运行", "Confirm and run");
    case "report":
      return fromHistory.value ? t("返回记录", "Back to history") : t("编辑并重试", "Edit plan");
    case "history":
      return t("新建验证", "New check");
    default:
      return t("核对计划", "Review plan");
  }
});
let epoch = 0;
let grant: Grant | undefined;
let approved: Plan | undefined;

function initial(): Plan {
  return { port: 5173, path: "/", steps: [], screenshot: true };
}
function open(plan = initial()) {
  if (busy.value) return;
  draft.value = plan;
  view.value = "edit";
  report.value = undefined;
  clearing.value = false;
}
function suggest(text: string) {
  try {
    open(readPlan(text, "message"));
  } catch (error) {
    void agentFeedback.notifyError(error, t("计划格式有误", "Invalid plan"));
  }
}
defineExpose({ suggest });
function stop() {
  if (!grant || view.value !== "running" || stopping.value) return;
  stopping.value = true;
  const current = epoch;
  void verifyPage<{ cancelled: boolean }>("cancel", {
    workspaceId: props.workspaceId,
    runId: grant.runId,
  })
    .then((response) => {
      if (current === epoch && view.value === "running" && !response.cancelled)
        stopping.value = false;
    })
    .catch((error) => {
      if (current !== epoch) return;
      stopping.value = false;
      void agentFeedback.notifyError(
        error,
        t("取消未确认，请核对记录", "Cancellation not confirmed. Check history."),
      );
    });
}
function close() {
  stop();
  ++epoch;
  view.value = undefined;
  busy.value = false;
  stopping.value = false;
  grant = undefined;
  approved = undefined;
  report.value = undefined;
  history.value = [];
  draft.value = initial();
}
onBeforeUnmount(close);
function edit() {
  grant = undefined;
  approved = undefined;
  view.value = "edit";
  report.value = undefined;
}
async function perform(task: (current: number) => Promise<void>) {
  if (busy.value) return;
  const current = ++epoch;
  busy.value = true;
  try {
    await task(current);
  } catch (error) {
    if (current !== epoch) return;
    const status = (error as { status?: number })?.status;
    if (view.value === "running") edit();
    const text =
      status === 404
        ? t(
            "请确认工作区仍可用，且已安装支持页面验证的 MistyBerry Browser",
            "Check the workspace and install MistyBerry Browser with page verification",
          )
        : status === 403
          ? t(
              "请检查应用访问权限、预览和跨应用服务授权",
              "Check app access, preview and service permissions",
            )
          : status === 409
            ? t(
                "确认已失效或有验证正在运行，请重新核对",
                "Expired review or check in progress. Review again.",
              )
            : status === 400
              ? t("请检查目标端口、路径和操作", "Check the port, path and actions")
              : t(
                  "未取得完整结果，请核对开发服务、系统沙箱和验证记录",
                  "No complete result. Check the development server, sandbox and history.",
                );
    void agentFeedback.tip.error(text);
  } finally {
    if (current === epoch) {
      busy.value = false;
      stopping.value = false;
    }
  }
}
function records(clear = false) {
  void perform(async (current) => {
    const list = await verifyPage<Report[]>(clear ? "clear" : "history", {
      workspaceId: props.workspaceId,
    });
    if (current !== epoch) return;
    history.value = list;
    clearing.value = false;
    view.value = "history";
  });
}
function show(row: Report, old: boolean) {
  fromHistory.value = old;
  report.value = row;
  view.value = "report";
}
function submit() {
  if (view.value === "report" && fromHistory.value) {
    view.value = "history";
    return;
  }
  if (view.value === "history") {
    open();
    return;
  }
  if (view.value === "report") {
    edit();
    return;
  }
  if (issue.value || busy.value) return;
  const scope = { workspaceId: props.workspaceId, sessionId: props.sessionId };
  if (view.value === "edit") {
    const plan = JSON.parse(JSON.stringify(draft.value)) as Plan;
    void perform(async (current) => {
      const ticket = await verifyPage<Grant>("review", { ...scope, plan });
      if (current !== epoch) return;
      grant = ticket;
      approved = plan;
      draft.value = plan;
      view.value = "review";
    });
  } else if (view.value === "review" && grant && approved) {
    const ticket = grant,
      plan = approved;
    if (ticket.expires <= Date.now()) {
      edit();
      void agentFeedback.tip.error(t("确认已过期，请重新核对", "Review expired. Review again."));
      return;
    }
    view.value = "running";
    void perform(async (current) => {
      const result = await verifyPage<Report>("run", { ...scope, plan, runId: ticket.runId });
      if (current !== epoch) return;
      grant = undefined;
      approved = undefined;
      if (result.runId !== ticket.runId) throw Error();
      if (result.code === "cancelled") {
        edit();
        return;
      }
      if (result.workspaceId !== props.workspaceId) throw Error();
      show(result, false);
    });
  }
}
</script>
<template>
  <button
    type="button"
    class="button dw-toolbar-btn"
    data-testid="workspace-browser"
    @click="open()"
  >
    <MonitorPlay :size="14" /><span>{{ t("页面验证", "Page check") }}</span>
  </button>
  <FormModal
    v-if="view"
    :open="true"
    class="page-check"
    :title="t('页面验证', 'Page verification')"
    :show-reset="false"
    :confirm-text="actionLabel"
    :busy="busy"
    :busy-text="view === 'running' ? t('验证中…', 'Checking…') : t('处理中…', 'Working…')"
    :confirm-disabled="view === 'edit' && !!issue"
    @cancel="close"
    @confirm="submit"
  >
    <div class="body">
      <div class="context">
        <span class="dw-truncate" :title="workspaceName">{{ workspaceName }}</span>
        <button
          v-if="view === 'edit'"
          class="button"
          type="button"
          data-testid="check-history"
          :disabled="busy"
          @click="records()"
        >
          <History :size="14" />{{ t("验证记录", "History") }}
        </button>
      </div>
      <template v-if="view === 'edit' || view === 'review' || view === 'running'">
        <strong v-if="view === 'review'">{{
          t("请在 60 秒内核对以下单次操作", "Review this one-time check within 60 seconds")
        }}</strong>
        <div v-else-if="view === 'running'" class="running" role="status">
          <progress :aria-label="t('验证中', 'Checking')" />
          <span>{{
            t("正在临时沙箱中验证页面…", "Checking the page in a temporary sandbox…")
          }}</span>
          <button
            class="button"
            data-testid="stop-check"
            :disabled="stopping"
            type="button"
            @click="stop"
          >
            <Square :size="13" />{{ stopping ? t("正在停止", "Stopping") : t("停止", "Stop") }}
          </button>
        </div>
        <VerificationSteps
          v-model="draft"
          :inert="busy"
          :reviewing="view !== 'edit'"
          :valid="!issue"
        />
        <small v-if="issue" class="issue">{{ issue }}</small>
      </template>
      <VerificationResult
        v-else-if="view === 'report' && report"
        :report="report"
        :can-share="canShare"
        @summary="
          emit('summary', $event);
          close();
        "
        @attach="
          emit('attach', $event);
          close();
        "
      />
      <template v-else-if="view === 'history'">
        <span>{{
          t(
            "最近 24 次验证。记录不含路径、填写值或截图。",
            "Last 24 checks. Paths, input values and images are not saved.",
          )
        }}</span>
        <p v-if="!history.length" class="dw-muted">{{ t("还没有验证记录", "No checks yet") }}</p>
        <button
          v-for="row of history"
          :key="row.runId"
          type="button"
          class="entry"
          :disabled="busy"
          @click="show(row, true)"
        >
          <span>{{ formatDesktopDateTime(row.createdAt, { includeZoneLabel: false }) }}</span>
          <span>{{ row.port }} · {{ row.results.length }} / {{ row.total }}</span>
          <strong :class="{ issue: row.code !== 'ok' }">{{ resultLabel(row.code) }}</strong>
        </button>
        <div v-if="history.length" class="context">
          <button v-if="clearing" type="button" class="button" @click="clearing = false">
            {{ t("保留", "Keep") }}
          </button>
          <button
            type="button"
            class="button"
            :disabled="busy"
            @click="clearing ? records(true) : (clearing = true)"
          >
            <Trash2 :size="14" />
            {{
              clearing
                ? t("确认清除全部记录", "Confirm clear history")
                : t("清除记录", "Clear history")
            }}
          </button>
        </div>
      </template>
    </div>
    <template #footer-actions>
      <button v-if="view === 'review'" type="button" class="button" @click="edit">
        <ArrowLeft :size="14" />{{ t("修改", "Edit") }}
      </button>
      <button
        v-if="view === 'edit' && !draft.steps.length"
        type="button"
        class="button"
        :disabled="busy || !!issue"
        @click="perform(() => preview(agentClient, draft.port, draft.path))"
      >
        <Globe :size="14" />{{ t("仅预览", "Preview only") }}
      </button>
    </template>
  </FormModal>
</template>
<style scoped>
.page-check:not(.expanded) {
  width: min(720px, 94vw);
}
.body {
  font-size: 13px;
  line-height: 20px;
  display: grid;
  gap: 12px;
  min-width: 0;
}
.context,
.entry,
.button,
.running {
  display: flex;
  align-items: center;
  gap: 7px;
}
.context,
.entry {
  justify-content: space-between;
}
.context,
.running {
  color: var(--text-secondary);
}
.context .button,
.running .button {
  flex: none;
}
.entry {
  padding: 9px 12px;
  flex-wrap: wrap;
  color: var(--text);
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 6px;
  font-variant-numeric: tabular-nums;
}
.entry:hover {
  border-color: var(--accent);
}
.issue {
  color: var(--danger);
}
.running {
  flex-wrap: wrap;
}
progress {
  accent-color: var(--accent);
  width: 90px;
}
</style>
