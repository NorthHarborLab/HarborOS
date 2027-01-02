<script setup lang="ts">
import { onMounted, ref, computed } from "vue";
import { ListChecks, LoaderCircle, RefreshCw } from "lucide-vue-next";
import {
  SquareSwitch,
  useDesktopFormatters,
  type AppFeedbackController,
  type createDesktopClient,
} from "@mistyberry/desktop-sdk";
import { groupMetrics, paths, reportedCost, type ProcedureMetric } from "../procedureMetrics";
import type { MindTurnDto } from "../types";
import { decompose, engines, openDelivery, reasons as causes, recommend } from "../dispatch";
import type { Report as GrowthReport } from "../growth";
import { t, type MindMessageKey } from "../i18n";

const props = defineProps<{
  client: ReturnType<typeof createDesktopClient>;
  backend: ReturnType<typeof createDesktopClient>["appBackend"];
  feedback: AppFeedbackController;
  question?: MindTurnDto;
  streaming: boolean;
}>();
defineEmits<{ resume: [question: MindTurnDto, channel: string] }>();
const labels: Record<string, MindMessageKey> = {
  ready: "opReady",
  sending: "opSending",
  tracking: "opTracking",
  review: "opReview",
  failed: "opFailed",
  blocked: "opBlocked",
  unknown: "opUnknown",
  completed: "opCompleted",
  closed: "opClosed",
  approved: "opCompleted",
  dismissed: "opClosed",
  redo: "opRevision",
};
const reasons: Record<string, MindMessageKey> = {
  collecting: "procedureCollect",
  shadow: "procedureShadow",
  verified: "procedureVerified",
  enabled: "procedureEnabled",
  paused: "procedurePaused",
  corrected: "procedureCorrected",
  expired: "procedureExpired",
  changed: "procedureChanged",
  failed: "procedureFailed",
  redo: "procedureRedo",
  duplicate: "procedureDuplicate",
};
interface Procedure {
  id: string;
  version: number;
  workspace: string;
  engine: string;
  template: string;
  stage: "observing" | "eligible" | "enabled" | "paused";
  reason: string;
  successes: number;
  comparisons: number;
  failures: number;
  uses: number;
  reuseMs: number;
  baselineMs: number;
  expiresAtMs: number;
  dependency: string;
}
interface Plan {
  path?: keyof typeof paths;
  id: string;
  operation: string;
  workspace: string;
  goal: string;
  engine: string;
  step: number;
  stage: string;
  attempt: number;
  summary: string;
  task: string;
  comparison?: string;
  attribution?: (typeof causes)[number];
}
interface Report {
  resumable: string[];
  wakeTask?: string;
  reviews: {
    engine: string;
    step: number;
    attempt: number;
    outcome: string;
    elapsed: number;
    tokens?: number;
    cost?: string;
    time: number;
  }[];
  plans: Plan[];
  procedures?: Procedure[];
  procedureMetrics?: ProcedureMetric[];
  turns: { core: string; route: string; duration: number; time: number }[];
  samples: { key: string; minute: number; value: number }[];
}
const report = ref<Report>({ plans: [], resumable: [], turns: [], samples: [], reviews: [] });
const recovery = ref<Record<string, string>>({});
const busy = ref(false);
const replan = ref(false);
const draftInput = ref<HTMLTextAreaElement | null>(null);
const { formatDateTime, formatNumber, formatPercent, formatCurrency } = useDesktopFormatters();
const metrics = computed(() => groupMetrics(report.value.procedureMetrics ?? []));
function fillDraft(procedure: Procedure) {
  workspace.value = procedure.workspace;
  engine.value = procedure.engine;
  goal.value = procedure.template;
  draftInput.value?.focus();
}
const workspace = ref("");
const goal = ref("");
const engine = ref<string>("codex");
const port = ref<Record<string, string>>({});
const causeLabels = {
  format: "opFormat",
  scope: "opScope",
  rework: "opRework",
  rollback: "opRollback",
} as const;
function split() {
  const steps = decompose(goal.value, t("opInspect"), t("opVerify"));
  if (!steps) return props.feedback.tip.warning(t("planNote"));
  goal.value = steps;
  draftInput.value?.focus();
}
async function suggest() {
  const id = workspace.value;
  const text = goal.value;
  busy.value = true;
  try {
    const history = await props.backend.getJson<GrowthReport>(
      "/growth?projectId=" + encodeURIComponent(id),
    );
    const choice = recommend(text, history);
    if (!choice) return props.feedback.tip.info(t("opNoHistory"));
    if (
      (await props.feedback.message.question(
        t("opUse", {
          engine: choice.engine,
          accepted: formatNumber(choice.adopted),
          total: formatNumber(choice.count),
        }),
      )) &&
      workspace.value === id &&
      goal.value === text
    )
      engine.value = choice.engine;
  } catch (err) {
    props.feedback.notifyError(err, t("opError"));
  } finally {
    busy.value = false;
  }
}
async function deliver(p: Plan) {
  busy.value = true;
  try {
    const raw = port.value[p.id]?.trim();
    await openDelivery(props.client, p, raw ? Number(raw) : undefined);
  } catch {
    props.feedback.tip.error(t("opError"));
  } finally {
    busy.value = false;
  }
}
const curves = computed(() => {
  const values = report.value.samples;
  const last = values.at(-1)?.minute ?? 0;
  return [...new Set(values.map((x) => x.key))].map((key) => {
    const points = values.filter((x) => x.key === key);
    return {
      key,
      percent: Math.round((points.at(-1)?.value ?? 0) * 100),
      path: points.map((x) => [120 - (last - x.minute) * 2, 34 - 20 * x.value].join(",")).join(" "),
    };
  });
});
async function load(
  action?: string,
  plan?: Plan,
  procedure?: Procedure,
  attribution?: Plan["attribution"],
) {
  if (busy.value) return;
  busy.value = true;
  try {
    if (action) {
      if (procedure && action !== "pause") {
        const key =
          action === "forget"
            ? "procedureForgetConfirm"
            : action === "correct"
              ? "procedureEditConfirm"
              : "procedureEnableConfirm";
        if (!(await props.feedback.message.question(t(key)))) return;
      }
      const response = await props.backend.request({
        path: "/plans",
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: procedure
          ? { action, procedureId: procedure.id, version: procedure.version }
          : action.endsWith("Wake")
            ? { action }
            : plan
              ? {
                  action,
                  planId: plan.id,
                  attribution,
                  operation: plan.operation,
                  taskId: action === "reconcile" ? recovery.value[plan.id] : undefined,
                }
              : {
                  action,
                  workspace: workspace.value,
                  goal: goal.value,
                  engine: engine.value,
                  replan: replan.value,
                },
      });
      if (response.status !== 204) props.feedback.tip.error(t("opError"));
      else if (action === "draft") {
        goal.value = "";
        replan.value = false;
      }
    }
    report.value = await props.backend.getJson<Report>("/operations");
  } catch (err) {
    report.value = { plans: [], resumable: [], turns: [], samples: [], reviews: [] };
    props.feedback.notifyError(err, t("opError"));
  } finally {
    busy.value = false;
  }
}
onMounted(() => void load());
</script>

<template>
  <div class="mind-page-scroll records" :aria-busy="busy">
    <div class="mind-toolbar">
      <button class="button secondary" :disabled="busy" @click="load()">
        <LoaderCircle v-if="busy" :size="15" /><RefreshCw v-else :size="15" />{{ t("opRefresh") }}
      </button>
    </div>
    <section
      v-if="
        question &&
        report.resumable?.includes(question.turnId) &&
        !question.references?.length &&
        !streaming
      "
      class="mind-section-card"
    >
      <h2 class="mind-section-title">{{ t("resumeQuestion") }}</h2>
      <p>{{ t("resumeNote") }}</p>
      <blockquote>{{ question.content }}</blockquote>
      <div class="actions">
        <button
          v-for="channel in ['offline', 'api', 'cli']"
          :key="channel"
          class="button secondary"
          :disabled="busy"
          @click="$emit('resume', question, channel)"
        >
          {{ channel === "offline" ? t("coreOffline") : channel.toUpperCase() }}
        </button>
      </div>
    </section>
    <section class="mind-section-card">
      <h2 class="mind-section-title"><ListChecks :size="18" /> {{ t("plan") }}</h2>
      <p>{{ t("planNote") }}</p>
      <p>{{ t("opToolHint") }}</p>
      <form @submit.prevent="load('draft')">
        <div class="actions">
          <input
            v-model.trim="workspace"
            class="mind-select"
            required
            maxlength="128"
            :placeholder="t('workId')"
            :aria-label="t('workId')"
          />
          <select v-model="engine" class="mind-select" :aria-label="t('opEngine')">
            <option v-for="item in engines" :key="item" :value="item">{{ item }}</option>
          </select>
        </div>
        <textarea
          ref="draftInput"
          v-model.trim="goal"
          class="mind-select"
          rows="3"
          required
          maxlength="4099"
          :placeholder="t('planGoal')"
          :aria-label="t('planGoal')"
        />
        <div class="mind-toolbar">
          <button type="button" class="button secondary" :disabled="busy || !goal" @click="split">
            {{ t("opSplit") }}
          </button>
          <button
            type="button"
            class="button secondary"
            :disabled="busy || !workspace || !goal"
            @click="suggest"
          >
            {{ t("opSuggest") }}
          </button>
          <SquareSwitch v-model="replan" :label="t('procedureForce')" :disabled="busy" />
          <button class="button primary" :disabled="busy || !workspace || !goal">
            {{ t("planSave") }}
          </button>
        </div>
      </form>
    </section>
    <section class="mind-section-card procedures">
      <h2 class="mind-section-title">{{ t("procedures") }}</h2>
      <p>{{ t("procedureHelp") }}</p>
      <small>{{ t("procedureTemplates") }}</small>
      <article v-for="item in report.procedures" :key="item.id" :data-stage="item.stage">
        <div class="mind-toolbar">
          <strong
            >{{ item.workspace }} · {{ item.engine }} · v{{ formatNumber(item.version) }}</strong
          >
          <span class="current">{{ t(reasons[item.reason] ?? "opUnknown") }}</span>
        </div>
        <ol>
          <li v-for="(step, index) in item.template.split('\n')" :key="index">{{ step }}</li>
        </ol>
        <p>
          {{
            t("procedureStats", {
              success: formatNumber(item.successes),
              compare: formatNumber(item.comparisons),
              failed: formatNumber(item.failures),
              uses: formatNumber(item.uses),
            })
          }}
        </p>
        <p>
          {{
            t("procedureTiming", {
              regular: formatNumber(item.baselineMs),
              reuse: formatNumber(item.reuseMs),
            })
          }}
        </p>
        <small
          >{{ t("procedureDependency") }} · {{ item.dependency }} · {{ t("memoryUntil") }} ·
          {{ formatDateTime(item.expiresAtMs) }}</small
        >
        <details v-if="metrics.has(item.id)" class="procedure-metrics">
          <summary>{{ t("procedureDetails") }}</summary>
          <div v-for="row in metrics.get(item.id)" :key="row.version + '-' + row.path">
            <strong
              >v{{ formatNumber(row.version) }} · {{ t(paths[row.path] ?? "opUnknown") }} ·
              {{ row.engine }} · {{ row.dependency }}</strong
            >
            <p>
              {{
                t("procedureOutcomes", {
                  samples: formatNumber(row.samples),
                  approved: formatNumber(row.approved),
                  rate: formatPercent(
                    row.samples > 0 && row.approved != null ? row.approved / row.samples : null,
                  ),
                  rework: formatNumber(row.rework),
                  failed: formatNumber(row.failed),
                })
              }}
            </p>
            <p>
              {{
                t("procedureUsage", {
                  elapsed: formatNumber(row.elapsedMs, { fallback: t("unreported") }),
                  tokens: formatNumber(row.tokens, { fallback: t("unreported") }),
                  cost: formatCurrency(reportedCost(row.costUsd), "USD", {
                    fallback: t("unreported"),
                    maximumSignificantDigits: 8,
                  }),
                })
              }}
            </p>
          </div>
        </details>
        <p v-if="item.stage === 'paused'">{{ t("procedureReset") }}</p>
        <div class="actions">
          <button
            v-if="item.stage === 'eligible'"
            class="button primary"
            :disabled="busy"
            @click="load('enable', undefined, item)"
          >
            {{ t("procedureStart") }}
          </button>
          <button
            v-if="item.stage === 'enabled'"
            class="button secondary"
            :disabled="busy"
            @click="load('pause', undefined, item)"
          >
            {{ t("procedurePause") }}
          </button>
          <button class="button secondary" :disabled="busy || !!goal" @click="fillDraft(item)">
            {{ t("procedureDraft") }}
          </button>
          <button
            v-if="item.stage !== 'paused'"
            class="button secondary"
            :disabled="busy"
            @click="load('correct', undefined, item)"
          >
            {{ t("procedureCorrect") }}
          </button>
          <button
            class="button secondary"
            :disabled="busy"
            @click="load('forget', undefined, item)"
          >
            {{ t("procedureForget") }}
          </button>
        </div>
      </article>
    </section>
    <section v-if="report.plans.length" class="mind-section-card">
      <h2 class="mind-section-title">{{ t("planHistory") }}</h2>
      <article v-for="p in report.plans" :key="p.id">
        <strong
          >{{ p.workspace }} · {{ p.engine }} · {{ t(labels[p.stage] ?? "opUnknown") }}</strong
        >
        <span v-if="p.path"> · {{ t(paths[p.path] ?? "opUnknown") }}</span>
        <span v-if="p.attempt"> · {{ t("opRevision") }}</span>
        <ol>
          <li v-for="(step, i) in p.goal.split('\n')" :key="i" :class="{ current: i === p.step }">
            {{ step }}
          </li>
        </ol>
        <form
          v-if="['sending', 'unknown'].includes(p.stage)"
          class="actions"
          @submit.prevent="load('reconcile', p)"
        >
          <code>{{ p.operation }}</code>
          <input
            v-model.trim="recovery[p.id]"
            class="mind-select"
            required
            maxlength="128"
            pattern="dsp_[a-zA-Z0-9_\-]+"
            :placeholder="t('recoverTask')"
            :aria-label="t('recoverTask')"
          />
          <button :disabled="busy" class="button secondary">{{ t("planCheck") }}</button>
        </form>
        <small v-if="p.task">{{ p.task }}</small>
        <blockquote v-if="p.summary">{{ p.summary }}</blockquote>
        <template v-if="p.stage === 'completed' && p.task">
          <small>{{ t("opReviewHint") }}</small>
          <form class="actions" @submit.prevent="deliver(p)">
            <input
              v-model="port[p.id]"
              type="text"
              inputmode="numeric"
              pattern="[0-9]{4,5}"
              maxlength="5"
              :placeholder="t('opPort')"
              :aria-label="t('opPort')"
              class="mind-select"
            />
            <button class="button primary" :disabled="busy">{{ t("opDelivery") }}</button>
            <button
              type="button"
              v-if="!p.attribution"
              class="button secondary"
              :disabled="busy"
              @click="load('compare', p)"
            >
              {{ t("opCompare") }}
            </button>
          </form>
          <small>{{ t("opLimit") }}</small>
          <p v-if="p.attribution">{{ t(causeLabels[p.attribution]) }}</p>
          <template v-else-if="p.comparison === 'changed'">
            <p>{{ t("opChanged") }}</p>
            <div class="actions">
              <button
                v-for="cause in causes"
                :key="cause"
                class="button secondary"
                :disabled="busy"
                @click="load('attribute', p, undefined, cause)"
              >
                {{ t(causeLabels[cause]) }}
              </button>
            </div>
          </template>
          <p v-else-if="p.comparison === 'unchanged'">{{ t("opUnchanged") }}</p>
        </template>
        <div class="actions">
          <button
            v-if="p.stage === 'ready'"
            :disabled="busy"
            class="button primary"
            @click="load('send', p)"
          >
            {{ t("planSend") }}
          </button>
          <button
            v-if="p.stage === 'tracking'"
            :disabled="busy"
            class="button secondary"
            @click="load('check', p)"
          >
            {{ t("planCheck") }}
          </button>
          <button
            v-if="p.stage === 'review'"
            :disabled="busy"
            class="button primary"
            @click="load('approve', p)"
          >
            {{ t("planApprove") }}
          </button>
          <button
            v-if="['review', 'failed'].includes(p.stage) && !p.attempt"
            :disabled="busy"
            class="button secondary"
            @click="load('redo', p)"
          >
            {{ t("planRedo") }}
          </button>
          <button
            v-if="['ready', 'review', 'failed'].includes(p.stage)"
            :disabled="busy"
            class="button secondary"
            @click="load('close', p)"
          >
            {{ t("planClose") }}
          </button>
        </div>
      </article>
    </section>
    <section class="mind-section-card">
      <h2 class="mind-section-title">{{ t("opSignals") }}</h2>
      <div class="actions">
        <button
          :disabled="busy"
          class="button secondary"
          @click="load(report.wakeTask ? 'disableWake' : 'enableWake')"
        >
          {{ report.wakeTask ? t("wakeOff") : t("wakeOn") }}
        </button>
        <code v-if="report.wakeTask">task:mistyberry-mind:{{ report.wakeTask }}</code>
      </div>
      <p>{{ t("wakeNote") }}</p>
      <div class="signals">
        <div v-for="curve in curves" :key="curve.key">
          {{ curve.key }} · {{ curve.percent }}%
          <svg viewBox="0 0 124 38" aria-hidden="true">
            <polyline :points="curve.path" fill="none" stroke="currentColor" stroke-width="1.5" />
            <circle cx="120" :cy="34 - curve.percent / 5" r="2" fill="currentColor" />
          </svg>
        </div>
      </div>
      <p v-if="!curves.length">{{ t("opEmpty") }}</p>
    </section>
    <section class="mind-section-card">
      <h2 class="mind-section-title">{{ t("opHistory") }}</h2>
      <p>{{ t("opCosts") }}</p>
      <article v-for="(row, i) in report.reviews" :key="'r' + i" class="mind-toolbar">
        <time>{{ formatDateTime(row.time) }}</time>
        <span
          >Agent · {{ row.engine }} · #{{ row.step + 1 }}
          {{ row.attempt ? t("opRevision") : "" }}</span
        >
        <strong>{{ t(labels[row.outcome] ?? "opUnknown") }}</strong>
        <span>{{ formatNumber(row.elapsed) }} ms</span>
        <span>{{ row.tokens == null ? t("unreported") : formatNumber(row.tokens) }} Token</span>
        <span>{{
          row.cost == null
            ? t("unreported")
            : formatCurrency(Number(row.cost), "USD", { maximumFractionDigits: 10 })
        }}</span>
      </article>
      <p v-if="!report.turns.length && !report.reviews?.length">{{ t("opEmpty") }}</p>
      <article v-for="(turn, i) in report.turns" :key="i" class="mind-toolbar">
        <time>{{ formatDateTime(turn.time) }}</time>
        <span
          >{{ turn.route.startsWith("resume/") ? t("opReplay") : t("opTurn") }} ·
          {{ turn.route.split("/")[1] }} → {{ turn.core }}</span
        >
        <strong v-if="turn.route.endsWith('/paused')">{{ t("opPaused") }}</strong>
        <span>{{ turn.duration }} ms</span>
      </article>
    </section>
  </div>
</template>

<style scoped>
.records {
  font-variant-numeric: tabular-nums;
  overflow-wrap: anywhere;
}
.records p,
.records small,
.records time {
  color: var(--muted);
}
.records article {
  border-top: 1px solid var(--border-strong);
  padding: 12px 0 4px;
  margin-top: 12px;
}
.records blockquote {
  white-space: pre-wrap;
  margin: 12px 0;
  padding-inline-start: 12px;
  border-inline-start: 2px solid var(--accent);
  max-height: 12rem;
  overflow: auto;
}
.actions {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px;
}
.procedure-metrics {
  margin-top: 10px;
  font-size: 13px;
}
.procedure-metrics summary {
  cursor: pointer;
  color: var(--accent-text);
}
.procedure-metrics > div {
  padding: 8px 12px;
  margin-top: 6px;
  background: var(--paper);
  border-radius: 6px;
  line-height: 1.55;
}
.procedures p {
  margin: 0;
}
.procedures .actions {
  margin-top: 12px;
}
.records input.mind-select {
  flex: 1;
  min-width: 0;
}
.records textarea {
  width: 100%;
  height: auto;
  resize: vertical;
  padding: 8px;
  margin: 8px 0;
}
.signals {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(176px, 100%), 1fr));
  gap: 14px;
  font-size: 12px;
}
.signals svg {
  display: block;
  width: 100%;
  height: 50px;
  color: var(--accent-text);
  background: var(--accent-soft);
  margin-top: 6px;
  border-radius: 6px;
}
.current {
  color: var(--accent-text);
  font-weight: 600;
}
</style>
