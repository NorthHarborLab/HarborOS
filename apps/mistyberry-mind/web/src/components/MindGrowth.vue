<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from "vue";
import { RefreshCw, Pin } from "lucide-vue-next";
import {
  type AppFeedbackController,
  type createDesktopClient,
  useDesktopFormatters,
} from "@mistyberry/desktop-sdk";
import type { MindOverviewResponse } from "../types";
import { excerpts, grayscale, standings, type Entry, type Report } from "../growth";
import { g, label } from "../growthLabels";
const props = defineProps<{
  backend: ReturnType<typeof createDesktopClient>["appBackend"];
  feedback: AppFeedbackController;
  overview: MindOverviewResponse;
  projectId: string;
}>();
const emit = defineEmits<{ project: []; refresh: []; memory: [] }>();
const { formatDateTime: stamp } = useDesktopFormatters();
const panels = ["stats", "library", "history", "idle", "approval"] as const;
const panel = ref<(typeof panels)[number]>("stats");
const report = ref<Report>();
const busy = ref(false);
const hours = ref(24),
  limit = ref(0),
  reason = ref(""),
  verdict = ref<Record<string, string>>({});
const ratings = ["useful", "saved", "redo", "interrupt"] as const;
const scenarios = ["timeout", "budget", "lock"] as const;
const scenario = ref("timeout");
const rows = computed(() =>
  report.value
    ? [...report.value.receipts, ...report.value.tasks].sort((a, b) => b.time - a.time)
    : [],
);
const ranking = computed(() => (report.value ? standings(rows.value, report.value.pulse) : []));
const visible = computed(() =>
  props.overview.memories.filter(
    (m) => m.projectId === props.projectId && m.status === "active" && !m.locked,
  ),
);
const items = computed(
  () =>
    report.value?.items.filter((item) =>
      panel.value === "library"
        ? ["file", "note"].includes(item.kind)
        : panel.value === "history"
          ? item.kind === "clip"
          : item.kind === "digest",
    ) ?? [],
);
const base = computed(() => {
  const p = props.overview.persona;
  return [p.candor, p.dryHumor, p.antiEntropy, p.empathy, p.proactivity];
});
const days = computed(() =>
  Array.from(
    { length: 7 },
    (_, i) => (Math.floor((report.value?.now ?? 0) / 86400000) - 6 + i) * 86400000,
  ),
);
function pct(n: number) {
  return Math.round(n * 100) + "%";
}
function day(ms: number) {
  return new Date(ms).toISOString().slice(0, 10);
}
const draft = ref(blank());
function blank() {
  return { id: "", choice: "note", title: "", text: "", excerpt: "", day: day(Date.now()) };
}
const lines = ref<string[]>([]);
const index = ref(-1);
const photo = ref("");
let disposed = false,
  reading = 0;
function clear() {
  reading++;
  if (photo.value) URL.revokeObjectURL(photo.value);
  photo.value = "";
  draft.value = blank();
  lines.value = [];
  index.value = -1;
}
function edit(item: Entry) {
  clear();
  draft.value = {
    id: item.id,
    choice: item.kind,
    title: item.title,
    text: item.body,
    excerpt: item.excerpt,
    day: item.day,
  };
}
async function readFile(e: Event) {
  const input = e.target as HTMLInputElement;
  const file = input.files?.[0];
  input.value = "";
  if (!file) return;
  clear();
  const key = reading;
  const picture = /\.(png|jpe?g)$/i.test(file.name);
  busy.value = true;
  try {
    let list: string[];
    if (picture) {
      if (file.size > 4194304) throw new Error("image");
      photo.value = URL.createObjectURL(file);
      if (!(await props.feedback.message.question(g("recognize"))) || disposed) {
        clear();
        return;
      }
      const image = await grayscale(file);
      if (disposed || key !== reading) return;
      const result = await props.backend.postJson<{ text: string }>("/growth/recognize", {
        ...image,
        confirmed: true,
      });
      list = excerpts("ocr.txt", new TextEncoder().encode(result.text));
    } else
      list =
        file.size <= 65536 ? excerpts(file.name, new Uint8Array(await file.arrayBuffer())) : [];
    if (disposed || key !== reading) return;
    if (!list.length) throw new Error();
    lines.value = list;
    draft.value.choice = "file";
    draft.value.title = file.name.slice(0, 120);
    index.value = 0;
    select();
  } catch {
    if (!disposed) props.feedback.tip.warning(g(picture ? "ocrError" : "invalid"));
  } finally {
    busy.value = false;
  }
}
function select() {
  const line = lines.value[index.value] ?? "";
  draft.value.excerpt = line;
  draft.value.text = line;
  const date = line.match(/^\d{4}-\d\d-\d\d/)?.[0];
  if (date) draft.value.day = date;
}
let started = 0;
const now = ref(0);
let timer: number;
onMounted(() => {
  void apply();
  timer = window.setInterval(() => {
    if (report.value) now.value = report.value.now + performance.now() - started;
  }, 1000);
});
onUnmounted(() => {
  disposed = true;
  clear();
  window.clearInterval(timer);
});
async function apply(action = "", data: Record<string, unknown> = {}) {
  if (busy.value) return;
  busy.value = true;
  try {
    if (action && report.value) {
      const warning = (
        {
          delete: "deleteConfirm",
          purge: "deleteConfirm",
          approve: "approveConfirm",
          archive: "archiveHint",
          reset: "resetConfirm",
        } as const
      )[action as "delete" | "purge" | "approve" | "archive" | "reset"];
      if (!(await props.feedback.message.question(g(warning ?? "confirm"))) || disposed) return;
      const response = await props.backend.request({
        method: "POST",
        path: "/growth",
        headers: { "Content-Type": "application/json" },
        body: {
          ...data,
          action,
          confirmed: true,
          projectId: props.projectId,
          revision: report.value.revision,
        },
      });
      if (response.status !== 204) throw new Error(g("loadError"));
      if (disposed) return;
      if (action === "save" || (action === "delete" && data.id === draft.value.id)) clear();
      if (action === "propose") reason.value = "";
      if (["archive", "restore", "purge", "rate", "reset"].includes(action)) emit("refresh");
    }
    const next = await props.backend.getJson<Report>(
      "/growth?projectId=" + encodeURIComponent(props.projectId),
    );
    if (disposed) return;
    started = performance.now();
    now.value = next.now;
    report.value = next;
    limit.value = next.limit;
  } catch (e) {
    if (!disposed) props.feedback.notifyError(e, g("loadError"));
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <div class="mind-page-scroll growth">
    <div class="actions">
      <button
        v-for="id in panels"
        :key="id"
        class="button"
        :class="id === panel ? 'primary' : 'secondary'"
        :aria-pressed="id === panel"
        @click="panel = id"
      >
        {{ g(id) }}
      </button>
      <button class="button secondary" :disabled="busy" @click="apply()">
        <RefreshCw :size="15" />{{ g("refresh") }}
      </button>
    </div>
    <div class="actions">
      <button class="button secondary" :disabled="busy" @click="emit('project')">
        {{ g("project") }} · {{ projectId || g("personal") }}</button
      ><small>{{ g("scope") }}</small>
    </div>
    <fieldset v-if="report" class="mind-section-card" :disabled="busy" :aria-busy="busy">
      <template v-if="panel === 'stats'">
        <h2 class="mind-section-title">
          {{ g("pulse") }} · {{ stamp(report.pulse.collectedAtMs) }}
        </h2>
        <div class="metrics">
          <div>
            CPU · RAM<strong>{{
              report.pulse.diskCount == null
                ? "—"
                : report.pulse.cpuPercent + "% · " + report.pulse.memoryAvailableMb + " MiB"
            }}</strong>
          </div>
          <div>
            {{ g("disk")
            }}<strong
              >{{ report.pulse.diskCount ?? "—" }} / {{ report.pulse.diskAlerts ?? "—" }}</strong
            >
          </div>
          <div>
            {{ g("budget")
            }}<strong
              >{{ report.pulse.budgetKnown ? report.pulse.globalSpentTodayUsd : "—" }} /
              {{ report.pulse.remainingBudgetUsd }}</strong
            >
          </div>
          <div>
            API · CLI<strong>{{
              [
                ...report.pulse.availableApiModels,
                ...(report.pulse.cliVersions ?? report.pulse.availableCliEngines),
              ].join(" · ") || "—"
            }}</strong>
          </div>
        </div>
        <h2 class="mind-section-title">{{ g("daily") }}</h2>
        <div class="table-wrap">
          <table>
            <thead>
              <tr>
                <th>UTC</th>
                <th v-for="d in days" :key="d">{{ day(d).slice(5) }}</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="signal in overview.modulators" :key="signal.key">
                <th>{{ signal.label }}</th>
                <td v-for="d in days" :key="d">
                  <template
                    v-for="sample in report.daily.filter(
                      (s) => s.time === d && s.key === signal.key,
                    )"
                    :key="sample.time"
                  >
                    <span :title="String(sample.count)">{{ pct(sample.value) }}</span
                    ><meter :value="sample.value" max="1.5" />
                  </template>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
        <h2 class="mind-section-title">{{ g("drift") }}</h2>
        <p>{{ g("axes") }}</p>
        <strong>{{ g("base") }} · {{ base.map(pct).join(" / ") }}</strong>
        <p v-if="report.moodUntil > now">
          {{ g("mood") }} {{ stamp(report.moodUntil) }} · {{ pct(report.mood) }}
        </p>
        <div v-if="report.drift.length" class="curves">
          <svg viewBox="0 0 310 80" preserveAspectRatio="none" aria-hidden="true">
            <path d="M0 40H310" stroke="currentColor" opacity=".3" />
            <polyline
              v-for="(_, i) in base"
              :key="i"
              :points="
                '0,40 ' +
                report.drift
                  .slice()
                  .reverse()
                  .map((r, j) =>
                    [((j + 1) * 306) / report!.drift.length, 40 - (r.values[i] ?? 0) * 100].join(
                      ',',
                    ),
                  )
                  .join(' ')
              "
              fill="none"
              :stroke="['#6688ec', '#b98eda', '#40b4ad', '#dba040', '#de709c'][i]"
              stroke-width="2"
              vector-effect="non-scaling-stroke"
            />
          </svg>
          <p v-for="(r, i) in report.drift" :key="i">
            {{ stamp(r.time) }} · {{ g(r.reason) }} · {{ r.values.map(pct).join(" / ") }}
          </p>
        </div>
        <button class="button secondary" :disabled="!report.drift.length" @click="apply('reset')">
          {{ g("reset") }}
        </button>
        <h2 class="mind-section-title">{{ g("rank") }}</h2>
        <p>{{ g("rankHint") }}</p>
        <p v-if="!ranking.length">{{ g("none") }}</p>
        <article v-for="r in ranking" :key="r.key">
          <strong
            >{{ label(r.kind) }} · {{ r.executor || r.engine }}
            {{ r.procedure ? " · v" + r.procedure : "" }} ·
            {{ g(r.eligible ? "eligible" : "disabled") }}</strong
          >
          <p>
            {{ g("adopt") }} {{ r.adopted }} / {{ r.count }} · {{ g("issues") }} {{ r.rejected }} ·
            {{ g("score") }} {{ pct(r.score) }} · {{ r.ms }} ms · {{ g("cost") }}
            {{ r.cost ?? "—" }}
          </p>
        </article>
        <details v-if="rows.length">
          <summary>{{ g("recent") }} · {{ rows.length }}</summary>
          <article v-for="r in rows" :key="r.id">
            <p>
              {{ stamp(r.time) }} · {{ r.engine }} · {{ label(r.kind) }} ·
              {{ r.route || r.outcome }} · {{ r.ms }} ms · {{ r.cost ?? "—" }} USD
            </p>
            <strong v-if="r.rating">{{ g(r.rating) }}</strong>
            <div v-else class="actions">
              <button
                v-for="choice in ratings"
                :key="choice"
                class="button secondary"
                @click="
                  apply('rate', { target: r.kind === 'chat' ? 'reply' : 'task', id: r.id, choice })
                "
              >
                {{ g(choice) }}
              </button>
            </div>
          </article>
        </details>
      </template>
      <template v-else-if="panel === 'library'">
        <h2 class="mind-section-title">{{ g("file") }} · {{ g("note") }}</h2>
        <p>{{ g("hint") }} {{ g("image") }}</p>
        <img v-if="photo" :src="photo" :alt="g('original')" class="original" />
        <input
          type="file"
          :aria-label="g('file')"
          accept=".txt,.csv,.md,.png,.jpg,.jpeg"
          @change="readFile"
        />
        <label v-if="lines.length"
          >{{ g("pick")
          }}<select v-model="index" @change="select">
            <option v-for="(line, i) in lines" :key="i" :value="i">
              {{ i + 1 }} · {{ line.slice(0, 80) }}
            </option>
          </select></label
        >
        <blockquote v-if="draft.excerpt">{{ g("original") }} · {{ draft.excerpt }}</blockquote>
        <label>{{ g("title") }}<input v-model="draft.title" maxlength="120" /></label>
        <label>{{ g("day") }}<input v-model="draft.day" type="date" /></label>
        <label>{{ g("body") }}<textarea v-model="draft.text" maxlength="2000" rows="4" /></label>
        <div class="actions">
          <button
            class="button primary"
            :disabled="!draft.title.trim() || !draft.text.trim() || !draft.day"
            @click="apply('save', { ...draft })"
          >
            {{ g("save") }}
          </button>
          <button class="button secondary" @click="clear()">
            {{ g(draft.id ? "cancel" : "clear") }}
          </button>
        </div>
      </template>
      <template v-else-if="panel === 'history'">
        <h2 class="mind-section-title">{{ g("history") }}</h2>
        <p>{{ g("archiveHint") }}</p>
        <button class="button secondary" @click="emit('memory')">{{ g("memory") }}</button>
        <article v-for="m in visible" :key="m.memoryId">
          <div class="actions">
            <strong>{{ m.title }}</strong
            ><small>{{ stamp(m.updatedAtMs) }}</small>
            <span v-if="m.kind === 'preference' && now - m.updatedAtMs > 2592000000">{{
              g("aging")
            }}</span>
            <button
              v-if="m.sensitivity === 'normal'"
              class="button secondary"
              @click="apply('save', { choice: 'clip', id: m.memoryId, version: m.version })"
            >
              {{ g("clip") }}
            </button>
            <button
              v-if="m.sourceRef === 'manual-crystal' || m.sourceRef?.startsWith('explicit-chat')"
              class="button secondary"
              @click="apply('archive', { id: m.memoryId, version: m.version })"
            >
              {{ g("archive") }}
            </button>
          </div>
        </article>
        <article v-for="a in report.archives" :key="a.id">
          <strong>{{ a.title }}</strong>
          <p>{{ a.body }}</p>
          <div class="actions">
            {{ g("until") }} {{ stamp(a.until)
            }}<button
              class="button secondary"
              :disabled="now >= a.until"
              @click="apply('restore', { id: a.id, version: a.version })"
            >
              {{ g("restore") }}
            </button>
            <button
              class="button secondary"
              @click="apply('purge', { id: a.id, version: a.version })"
            >
              {{ g("purge") }}
            </button>
          </div>
        </article>
      </template>
      <template v-else-if="panel === 'idle'">
        <h2 class="mind-section-title">{{ g("idle") }}</h2>
        <p>{{ g("idleHint") }}</p>
        <strong v-if="!report.delegated">{{ g("missing") }}</strong>
        <p>
          {{ g("used") }} {{ report.used }} /
          {{ Math.min(report.limit, Math.max(1, Math.ceil(report.limit / 2) + report.reward)) }} ·
          {{ g("reward") }} {{ report.reward }} · {{ g("last") }}
          {{ report.lastRun ? stamp(report.lastRun) : "—" }}
        </p>
        <div class="actions">
          <label
            >{{ g("quota")
            }}<select v-model="limit">
              <option v-for="v in 9" :key="v" :value="v - 1">{{ v - 1 }}</option>
            </select></label
          >
          <button
            class="button primary"
            :disabled="limit === report.limit"
            @click="apply('allowance', { limit })"
          >
            {{ g("allowance") }}
          </button>
        </div>
        <p>{{ g("caseHint") }}</p>
        <select v-if="report.cases.length" v-model="scenario" :aria-label="g('gym')">
          <option v-for="s in scenarios" :key="s" :value="s">
            {{ g(s === "budget" ? "budgetTest" : s) }}
          </option>
        </select>
        <div v-for="c in report.cases" :key="c.id" class="actions">
          <strong>{{ c.incident }}</strong
          >{{ c.scenario ? label(c.scenario === "budget" ? "budgetTest" : c.scenario) : "" }}
          {{ label(c.state ?? "") }}
          <button
            class="button secondary"
            :disabled="!report.limit || c.state === 'queued'"
            @click="apply('gym', { id: c.id, choice: scenario })"
          >
            {{ g("gym") }}
          </button>
        </div>
      </template>
      <template v-else>
        <h2 class="mind-section-title">{{ g("focus") }}</h2>
        <p>{{ g("focusHint") }} {{ report.focus > now ? stamp(report.focus) : g("off") }}</p>
        <div class="actions">
          <select v-model="hours" :aria-label="g('hours')">
            <option v-for="h in [0, 24, 72, 168]" :key="h" :value="h">
              {{ h ? h + " " + g("hours") : g("off") }}
            </option>
          </select>
          <button class="button secondary" @click="apply('focus', { hours })">
            {{ g("focus") }}
          </button>
        </div>
        <h2 class="mind-section-title">{{ g("approval") }}</h2>
        <strong v-if="report.quiet > now">{{ g("quiet") }} {{ stamp(report.quiet) }}</strong>
        <p>{{ g("objection") }}</p>
        <label>{{ g("reason") }}<textarea v-model="reason" maxlength="240" /></label>
        <button
          class="button primary"
          :disabled="
            reason.trim().length < 2 ||
            report.quiet > now ||
            report.actions.some((a) => a.stage === 'waiting' && a.expires > now)
          "
          @click="apply('propose', { choice: reason })"
        >
          {{ g("propose") }}
        </button>
        <article v-for="a in report.actions" :key="a.id">
          <strong
            >{{ label(a.stage === "waiting" && now >= a.expires ? "expired" : a.stage) }} ·
            {{ stamp(a.time) }}</strong
          >
          <p>{{ a.reason }}</p>
          <p>{{ g("evidence") }} {{ a.evidence }}</p>
          <div v-if="a.stage === 'waiting' && now < a.expires" class="actions">
            {{ g("ready") }} {{ stamp(a.ready)
            }}<button
              class="button primary"
              :disabled="now < a.ready"
              @click="apply('approve', { id: a.id })"
            >
              {{ g("approve") }}
            </button>
            <button class="button secondary" @click="apply('reject', { id: a.id })">
              {{ g("reject") }}
            </button>
          </div>
          <template v-else-if="a.stage !== 'waiting'">
            <button
              v-if="a.stage === 'applied' && a.id === report.actions[0]?.id && report.quiet > now"
              class="button secondary"
              @click="apply('undo', { id: a.id })"
            >
              {{ g("undo") }}
            </button>
            <p v-if="a.verdict">{{ g("verdict") }} · {{ a.verdict }}</p>
            <div v-else class="actions">
              <input
                v-model="verdict[a.id]"
                :aria-label="g('verdict')"
                maxlength="240"
                :placeholder="g('verdict')"
              />
              <button
                class="button secondary"
                :disabled="(verdict[a.id]?.trim().length ?? 0) < 2"
                @click="apply('reflect', { id: a.id, choice: verdict[a.id] })"
              >
                {{ g("reflect") }}
              </button>
            </div></template
          >
        </article>
      </template>
      <article v-for="item in ['stats', 'approval'].includes(panel) ? [] : items" :key="item.id">
        <strong
          ><Pin v-if="item.star" :size="14" /> {{ g(item.kind) }} ·
          {{ item.kind === "digest" ? label(item.title) : item.title }}
          {{ item.sourceTitle }}</strong
        >
        <small>{{ item.day || stamp(item.time) }}</small>
        <p>{{ item.body || item.sourceText }}</p>
        <details v-if="item.excerpt">
          <summary>{{ g("original") }}</summary>
          <blockquote>{{ item.excerpt }}</blockquote>
        </details>
        <div class="actions">
          <button v-if="panel === 'library'" class="button secondary" @click="edit(item)">
            {{ g("edit") }}
          </button>
          <button class="button secondary" @click="apply('star', { id: item.id })">
            {{ g("star") }}
          </button>
          <button class="button secondary" @click="apply('delete', { id: item.id })">
            {{ g("delete") }}
          </button>
          <template v-if="item.kind === 'digest'"
            ><strong v-if="item.feedback">{{ g(item.feedback) }}</strong>
            <template v-else
              ><button
                v-for="choice in ratings"
                :key="choice"
                class="button secondary"
                @click="apply('rate', { target: 'digest', id: item.id, choice })"
              >
                {{ g(choice) }}
              </button></template
            ></template
          >
        </div>
      </article>
    </fieldset>
  </div>
</template>
<style scoped>
.original {
  max-width: 100%;
  max-height: 40vh;
  object-fit: contain;
}
.growth {
  overflow-wrap: anywhere;
  font-variant-numeric: tabular-nums;
}
fieldset {
  min-width: 0;
  margin: 0;
  display: flex;
  flex-direction: column;
  gap: 14px;
}
.actions {
  display: flex;
  gap: 8px;
  align-items: center;
  flex-wrap: wrap;
}
.actions small {
  flex: 1 1 200px;
}
fieldset > .button {
  align-self: flex-start;
}
label,
article {
  display: grid;
  gap: 8px;
  min-width: 0;
}
article {
  padding: 14px 0;
  border-top: 1px solid var(--line);
}
p,
small,
blockquote {
  margin: 0;
  color: var(--muted);
  white-space: pre-wrap;
  line-height: 1.6;
}
input,
select,
textarea {
  min-width: 0;
  max-width: 100%;
  padding: 8px;
  border: 1px solid var(--line);
  border-radius: 6px;
  background: var(--paper);
  color: var(--ink);
  font: inherit;
  resize: vertical;
}
.metrics {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 190px), 1fr));
  gap: 12px;
}
.metrics > div {
  background: var(--paper);
  border: 1px solid var(--line);
  border-radius: 10px;
  padding: 12px;
  color: var(--muted);
}
.metrics strong {
  display: block;
  color: var(--ink);
  margin-top: 8px;
}
.curves,
.table-wrap {
  overflow: auto;
  max-height: 36vh;
}
table {
  width: 100%;
  text-align: left;
  font-size: 13px;
}
td,
th {
  padding: 6px;
}
meter {
  display: block;
  width: 100%;
  min-width: 42px;
}
svg {
  display: block;
  width: 100%;
  height: 100px;
}
summary {
  cursor: pointer;
}
</style>
