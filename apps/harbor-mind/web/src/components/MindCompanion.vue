<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { GitCommitHorizontal, History, Pencil, Plus, RefreshCw, Trash2 } from "lucide-vue-next";
import {
  FormModal,
  desktopLocale,
  useDesktopFormatters,
  type AppFeedbackController,
  type createDesktopClient,
} from "@mistyberry/desktop-sdk";
import { vFormLabels } from "../formLabels";
import { c } from "../companionI18n";
import { t } from "../i18n";
import {
  predictionStats,
  replayDraft,
  validReplay,
  type CompanionReport,
  type Replay,
} from "../companion";
import type { MindOverviewResponse } from "../types";

const props = defineProps<{
  backend: ReturnType<typeof createDesktopClient>["appBackend"];
  feedback: AppFeedbackController;
  overview: MindOverviewResponse;
  projectId: string;
}>();
const emit = defineEmits<{ refresh: []; memory: [] }>();
const { formatDateTime, formatNumber } = useDesktopFormatters();
const busy = ref(false);
const report = ref<CompanionReport>();
const stats = computed(() => predictionStats(report.value?.rows ?? []));
const draft = ref(replayDraft());
const editing = ref(false);
const correcting = ref("");
const today = new Date().toISOString().slice(0, 10);
const source = computed(() =>
  report.value?.sources.find((item) => item.id === draft.value.memoryId),
);
const valid = computed(() => !!source.value && validReplay(draft.value, today));
const confirmActions = {
  clear: "clearPrompt",
  remove: "removePrompt",
  clearPredictions: "clearPredictionsPrompt",
  enable: "enablePrompt",
  disable: "disablePrompt",
} as const;

let request = 0;
async function refresh() {
  const current = ++request;
  busy.value = true;
  try {
    const result = await props.backend.getJson<CompanionReport>(
      "/companion?projectId=" + encodeURIComponent(props.projectId),
    );
    if (current === request && result.projectId === props.projectId) report.value = result;
  } catch (error) {
    if (current === request) {
      report.value = undefined;
      props.feedback.notifyError(error, c("failure"));
    }
  } finally {
    if (current === request) busy.value = false;
  }
}
watch(
  [() => props.overview.accountId, () => props.projectId],
  () => {
    editing.value = false;
    report.value = undefined;
    void refresh();
  },
  { immediate: true },
);

function edit(row?: Replay) {
  draft.value = replayDraft(row);
  correcting.value = row?.id ?? "";
  editing.value = true;
}

async function change(
  action: keyof typeof confirmActions | "choose" | "replay" | "correct",
  data: Record<string, unknown> = {},
) {
  if (busy.value || !report.value) return;
  const current = ++request;
  busy.value = true;
  try {
    const question = confirmActions[action as keyof typeof confirmActions];
    if (question && !(await props.feedback.message.question(c(question)))) return;
    if (current !== request) return;
    const result = await props.backend.postJson<CompanionReport>("/companion", {
      ...data,
      projectId: props.projectId,
      version: report.value.version,
      action,
    });
    if (current !== request || result.projectId !== props.projectId) return;
    report.value = result;
    editing.value = false;
    if (action === "clear" || action === "remove") emit("refresh");
  } catch (error) {
    if (current === request) {
      props.feedback.notifyError(error, c("failure"));
      await refresh();
    }
  } finally {
    if (current === request) busy.value = false;
  }
}

function save() {
  if (!valid.value || !source.value) return;
  void change(correcting.value ? "correct" : "replay", {
    ...draft.value,
    id: correcting.value,
    memoryVersion: source.value.version,
  });
}
</script>

<template>
  <div class="mind-page-scroll replay-page" :aria-busy="busy">
    <section class="mind-section-card">
      <header class="bar">
        <h2 class="mind-section-title"><History :size="18" /> {{ c("heading") }}</h2>
        <div class="mind-card-btns">
          <button
            class="button secondary"
            :disabled="busy"
            :aria-label="t('opRefresh')"
            :title="t('opRefresh')"
            @click="refresh"
          >
            <RefreshCw :size="15" />
          </button>
          <button
            v-if="report?.sources.length"
            class="button primary"
            :disabled="busy || (report.locked && report.enabled) || report.rows.length >= 100"
            @click="edit()"
          >
            <Plus :size="15" /> {{ c("replay") }}
          </button>
          <button v-else-if="report" class="button primary" @click="emit('memory')">
            {{ c("memory") }}
          </button>
        </div>
      </header>
      <p>{{ c("help") }} {{ c("assumption") }}</p>
      <strong v-if="report && !report.sources.length">{{ c("noNotes") }}</strong>
      <div v-if="report" class="bar line">
        <div>
          <strong>{{ c("shadow") }} · {{ projectId || t("personalMemory") }}</strong>
          <small v-if="stats.count">{{ c("accuracy", stats) }}</small>
        </div>
        <div class="mind-card-btns">
          <button
            class="button secondary"
            :disabled="busy || (report.locked && !report.enabled)"
            @click="change(report.enabled ? 'disable' : 'enable')"
          >
            {{ c(report.enabled ? "disable" : "enable") }}
          </button>
          <button
            v-if="report.locked || report.enabled || stats.count"
            class="button secondary"
            :disabled="busy"
            @click="change('clearPredictions')"
          >
            {{ c("clearPredictions") }}
          </button>
        </div>
      </div>
      <p v-if="report" :role="report.locked ? 'alert' : undefined">
        {{ c(report.locked ? "locked" : "explain") }}
      </p>
    </section>
    <template v-if="report">
      <p v-if="report.sources.length && !report.rows.length">{{ c("empty") }}</p>
      <article v-for="row in report.rows" :key="row.id" class="mind-section-card">
        <header class="bar">
          <h3 class="mind-section-title">
            <GitCommitHorizontal :size="18" /> {{ row.incident }} · {{ row.title }}
          </h3>
          <div class="mind-card-btns">
            <button class="button secondary" :disabled="busy" @click="edit(row)">
              <Pencil :size="14" />{{ c("edit") }}
            </button>
            <button
              class="button secondary"
              :disabled="busy"
              :aria-label="c('remove')"
              :title="c('remove')"
              @click="change('remove', { id: row.id })"
            >
              <Trash2 :size="15" />
            </button>
          </div>
        </header>
        <details>
          <summary>
            {{ c("parameters") }} · {{ row.commit.slice(0, 10) }} · {{ row.occurred }}
          </summary>
          <p>{{ c("note") }} · {{ row.title }} · {{ formatDateTime(row.updated) }}</p>
          <p>{{ c("ref") }} · {{ row.commit }} · {{ row.committed }}</p>
          <p>{{ c("issue") }} · {{ row.incident }} · {{ row.occurred }}</p>
          <p>{{ c("samples") }} · {{ row.samples }}</p>
          <p>{{ c("deadline") }} · {{ formatNumber(row.deadline) }}</p>
        </details>
        <div class="table-wrap">
          <table>
            <thead>
              <tr>
                <th scope="col">{{ c("concurrency") }}</th>
                <th scope="col">{{ c("duration") }}</th>
                <th scope="col">{{ c("wait") }}</th>
                <th scope="col">{{ c("late") }}</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="kind in ['a', 'b'] as const" :key="kind">
                <th scope="row">
                  {{ c(kind === "a" ? "scenarioA" : "scenarioB") }} ·
                  {{ kind === "a" ? row.original : row.alternative }}
                </th>
                <td>
                  {{ formatNumber(row[kind].duration) }} ms
                  <div class="track" aria-hidden="true">
                    <span
                      :style="{
                        width:
                          (100 * row[kind].duration) / Math.max(row.a.duration, row.b.duration) +
                          '%',
                      }"
                    />
                  </div>
                </td>
                <td>{{ formatNumber(row[kind].wait) }} ms</td>
                <td>{{ formatNumber(row[kind].late) }}</td>
              </tr>
            </tbody>
          </table>
        </div>
        <div v-if="row.pending && report.enabled" class="bar line">
          <p>{{ c("decide") }}</p>
          <div class="mind-card-btns">
            <button
              class="button secondary"
              :disabled="busy"
              @click="change('choose', { id: row.id, chosen: false })"
            >
              {{ c("chooseA") }}
            </button>
            <button
              class="button secondary"
              :disabled="busy"
              @click="change('choose', { id: row.id, chosen: true })"
            >
              {{ c("chooseB") }}
            </button>
          </div>
        </div>
        <div v-else-if="row.decided" class="bar line">
          <p>
            {{ c("predicted") }} · {{ c(row.predicted ? "scenarioB" : "scenarioA")
            }}<small>{{ formatDateTime(row.created) }}</small>
          </p>
          <p>
            {{ c("chosen") }} · {{ c(row.chosen ? "scenarioB" : "scenarioA")
            }}<small>{{ formatDateTime(row.decided) }}</small>
          </p>
          <strong>{{ c(row.chosen === row.predicted ? "hit" : "miss") }}</strong>
        </div>
      </article>
      <div v-if="report.rows.length" class="bar">
        <small>{{ report.rows.length }} / 100</small>
        <button class="button secondary" :disabled="busy" @click="change('clear')">
          {{ c("clear") }}
        </button>
      </div>
      <FormModal
        v-form-labels="desktopLocale"
        :open="editing"
        :title="c(correcting ? 'correct' : 'replay')"
        :busy="busy"
        :show-reset="false"
        :maximizable="false"
        :busy-text="t('formSaving')"
        :confirm-disabled="busy || !valid"
        :confirm-text="c(correcting ? 'correct' : 'run')"
        @confirm="save"
        @cancel="editing = false"
      >
        <div class="replay-form">
          <p>{{ c("privacy") }}</p>
          <strong v-if="correcting">{{ c("caution") }}</strong>
          <label class="field">
            <span>{{ c("source") }}</span>
            <select v-model="draft.memoryId" class="mind-select" required>
              <option value="" disabled>{{ c("select") }}</option>
              <option v-for="item in report.sources" :key="item.id" :value="item.id">
                {{ item.title }} · {{ formatDateTime(item.updated) }}
              </option>
            </select>
          </label>
          <div class="pair">
            <label class="field"
              ><span>{{ c("commit") }}</span
              ><input v-model.trim="draft.commit" maxlength="64" placeholder="a47c10f" required
            /></label>
            <label class="field"
              ><span>{{ c("committed") }}</span
              ><input v-model="draft.committed" type="date" :max="today" required
            /></label>
            <label class="field"
              ><span>{{ c("incident") }}</span
              ><input v-model.trim="draft.incident" maxlength="80" placeholder="OPS-123" required
            /></label>
            <label class="field"
              ><span>{{ c("occurred") }}</span
              ><input
                v-model="draft.occurred"
                type="date"
                :min="draft.committed"
                :max="today"
                required
            /></label>
          </div>
          <label class="field">
            <span>{{ c("samples") }}</span>
            <input
              v-model.trim="draft.samples"
              maxlength="1024"
              placeholder="80,40,40,80"
              required
            />
            <small>{{ c("sampleHint") }}</small>
          </label>
          <div class="pair">
            <label
              v-for="key in ['original', 'alternative', 'deadline'] as const"
              :key="key"
              class="field"
            >
              <span>{{ c(key) }}</span
              ><input
                v-model.number="draft[key]"
                type="number"
                min="1"
                :max="key === 'deadline' ? 3600000 : 64"
                required
              />
            </label>
          </div>
          <small>{{ c("bounds") }}</small>
        </div>
      </FormModal>
    </template>
  </div>
</template>

<style scoped>
.replay-page,
.replay-form {
  font-variant-numeric: tabular-nums;
  overflow-wrap: anywhere;
}
.bar,
.mind-section-title {
  display: flex;
  align-items: center;
  gap: 8px;
}
.bar {
  flex-wrap: wrap;
  justify-content: space-between;
}
.line {
  padding-top: 10px;
  border-top: 1px solid var(--line);
}
.replay-page p,
.replay-form p,
small {
  display: block;
  margin: 0;
  color: var(--muted);
  line-height: 1.6;
}
summary {
  cursor: pointer;
  color: var(--muted);
}
.table-wrap {
  overflow: auto;
}
table {
  width: 100%;
  border-collapse: collapse;
  white-space: nowrap;
  font-size: 13px;
}
th,
td {
  text-align: end;
  padding: 8px;
}
th:first-child {
  text-align: start;
}
th {
  font-weight: 500;
}
thead {
  color: var(--muted);
  background: var(--rail);
}
.track {
  margin-top: 4px;
  background: var(--line);
}
.track,
.track span {
  display: block;
  height: 4px;
  border-radius: 4px;
}
.track span {
  background: var(--primary);
}
.replay-form,
.pair {
  display: grid;
  gap: 12px;
}
.pair {
  grid-template-columns: repeat(auto-fit, minmax(min(172px, 100%), 1fr));
}
.field,
.field input,
.field select {
  min-width: 0;
  width: 100%;
}
</style>
