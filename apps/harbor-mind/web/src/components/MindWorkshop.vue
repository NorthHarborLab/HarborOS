<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref, watch } from "vue";
import { Boxes, Archive, MessagesSquare, RefreshCw } from "lucide-vue-next";
import {
  type AppFeedbackController,
  type createDesktopClient,
  useDesktopFormatters,
} from "@mistyberry/desktop-sdk";
import type { MindOverviewResponse } from "../types";
import { w, selectable, downloadSelection, type Label } from "../workshop";

const props = defineProps<{
  backend: ReturnType<typeof createDesktopClient>["appBackend"];
  feedback: AppFeedbackController;
  overview: MindOverviewResponse;
  projectId: string;
}>();
defineEmits<{ memory: []; refresh: [] }>();
const { formatDateTime } = useDesktopFormatters();
const icons = { review: MessagesSquare, candidate: Boxes, selection: Archive };
const panel = ref<keyof typeof icons>("review");
const busy = ref(false);
let disposed = false;
onUnmounted(() => {
  disposed = true;
});
const question = ref("");
const materials = ref("");
const models = ref<string[]>([]);
const channels = computed(() =>
  ["api", "hybrid"].includes(props.overview.persona.brainCoreMode)
    ? props.overview.systemPulse.availableApiModels
    : [],
);
const evidence = computed(() =>
  materials.value
    .split("\n")
    .map((s) => s.trim())
    .filter(Boolean),
);
const review = ref<{
  mode: Label;
  rows: {
    model: string;
    stance: Label;
    note?: string;
    references?: string[];
    tokens?: number;
    cost?: string;
  }[];
  disagreement?: boolean;
  stopped?: string;
}>();
const checks = ["plan", "riskCheck", "costCheck"] as const;
const request = ref("");
const patch = ref(0);
const kind = ref("checklist");
const fields = computed(() => request.value.trim().split("\n"));
const candidate = ref<{ preview?: boolean; sha256: string; files: Record<string, string> }>();
const modes = ["drill", "archive", "amber", "heirloom"] as const;
const mode = ref<(typeof modes)[number]>("drill");
const visible = computed(() =>
  props.overview.memories.filter((m) => selectable(m, props.projectId)),
);
const picked = ref<string[]>([]);
const entries = computed(() =>
  visible.value
    .filter((m) => picked.value.includes(m.memoryId + "@" + m.version))
    .map((m) => ({ id: m.memoryId, version: m.version })),
);
const recipient = ref("");
const closing = ref("");
const allowInheritance = ref(false);
type Report = { state: Label; count?: number; updatedAtMs?: number };
const report = ref<Report>({ state: "none" });
watch([recipient, mode, picked], () => {
  allowInheritance.value = false;
});
watch([question, materials, models], () => {
  review.value = undefined;
});
watch([request, patch, kind], () => {
  candidate.value = undefined;
});
watch(channels, (values) => {
  models.value = models.value.filter((m) => values.includes(m));
});
const ready = computed(
  () =>
    entries.value.length > 0 &&
    entries.value.length <= 32 &&
    entries.value.length === picked.value.length &&
    (mode.value !== "amber" || !!closing.value.trim()) &&
    (mode.value !== "heirloom" ||
      (allowInheritance.value && /^[a-zA-Z0-9_.-]{1,64}$/.test(recipient.value))) &&
    (mode.value !== "drill" || report.value.state !== "waiting"),
);

async function perform(action: "review" | "candidate" | "export" | "drill" | "cancel" | "refresh") {
  if (busy.value) return;
  busy.value = true;
  try {
    if (action === "refresh") {
      report.value = await props.backend.getJson<Report>("/workshop");
      return;
    }
    const confirmKey = {
      review: "reviewConfirm",
      candidate: "candidateConfirm",
      export: "exportConfirm",
      drill: "drillConfirm",
      cancel: "clearConfirm",
    } as const;
    if (
      (action !== "review" || models.value.length > 0) &&
      !(await props.feedback.message.question(w(confirmKey[action])))
    )
      return;
    if (disposed) return;
    const post = <T>(params: Record<string, unknown>) =>
      props.backend.postJson<T>("/workshop", { action, confirmed: true, ...params });
    if (action === "review") {
      review.value = await post<NonNullable<typeof review.value>>({
        question: question.value,
        evidence: evidence.value,
        models: models.value,
      });
    } else if (action === "candidate") {
      candidate.value = await post<NonNullable<typeof candidate.value>>({
        request: request.value,
        patch: patch.value,
        kind: kind.value,
      });
    } else if (action === "cancel") {
      report.value = await post<Report>({});
    } else if (ready.value) {
      const scope = { projectId: props.projectId, entries: entries.value };
      if (action === "drill") {
        report.value = await post<Report>(scope);
      } else {
        const result = await post<{ preview?: boolean }>({
          ...scope,
          mode: mode.value,
          recipient: mode.value === "heirloom" ? recipient.value : "",
          allowInheritance: allowInheritance.value,
          closing: mode.value === "amber" ? closing.value : "",
        });
        if (disposed) return;
        if (result.preview) props.feedback.tip.success(w("preview"));
        else downloadSelection("mind-" + mode.value, result);
      }
      picked.value = [];
    }
  } catch (err) {
    props.feedback.notifyError(err, w("error"));
  } finally {
    busy.value = false;
  }
}
onMounted(() => perform("refresh"));
</script>
<template>
  <div class="mind-page-scroll workshop">
    <div class="work-actions">
      <button
        v-for="(icon, name) in icons"
        :key="name"
        type="button"
        class="button"
        :class="panel === name ? 'primary' : 'secondary'"
        :aria-pressed="panel === name"
        @click="panel = name"
      >
        <component :is="icon" :size="16" />{{ w(name) }}
      </button>
    </div>
    <fieldset class="mind-section-card" :disabled="busy" :aria-busy="busy">
      <template v-if="panel === 'review'">
        <h2 class="mind-section-title">{{ w("reviewTitle") }}</h2>
        <label>{{ w("question") }}<textarea v-model="question" maxlength="1200" rows="3" /></label>
        <label>{{ w("evidence") }}<textarea v-model="materials" maxlength="1805" rows="3" /></label>
        <p>{{ w("policy") }}</p>
        <div class="work-actions">
          <label v-for="name in channels" :key="name" class="choose"
            ><input
              v-model="models"
              type="checkbox"
              :value="name"
              :disabled="models.length >= 3 && !models.includes(name)"
            />{{ name }}</label
          >
          <button
            class="button primary"
            type="button"
            :disabled="
              !question.trim() || evidence.length > 6 || evidence.some((e) => e.length > 300)
            "
            @click="perform('review')"
          >
            {{ w(models.length ? "run" : "manual") }}
          </button>
        </div>
        <section v-if="review" aria-live="polite">
          <h3>{{ w(review.mode) }}</h3>
          <p v-if="review.stopped">{{ w("stopped") }}</p>
          <strong v-if="review.disagreement">{{ w("disagree") }}</strong>
          <article v-for="row in review.rows" :key="row.model">
            <strong>{{ row.model }} · {{ w(row.stance) }}</strong>
            <template v-if="row.note">
              <p>{{ row.note }}</p>
              <small
                >{{ row.references?.join(" · ") || w("uncited") }} · {{ w("usage") }}
                {{ row.tokens ?? "—" }} / {{ row.cost ?? "—" }}</small
              >
            </template>
          </article>
          <p v-for="(fact, i) in evidence" :key="i">E{{ i + 1 }} · {{ fact }}</p>
        </section>
        <p v-else-if="!models.length">{{ w("manualHint") }}</p>
        <ol>
          <li v-for="item in checks" :key="item">{{ w(item) }}</li>
        </ol>
      </template>
      <template v-else-if="panel === 'candidate'">
        <h2 class="mind-section-title">{{ w("candidateTitle") }}</h2>
        <div class="work-actions">
          <label v-for="item in ['checklist', 'sum'] as const" :key="item" class="choose"
            ><input v-model="kind" type="radio" :value="item" />{{ w(item) }}</label
          >
          <label class="choose"
            >{{ w("version") }} 1.0.<input v-model.number="patch" type="number" min="0" max="9999"
          /></label>
        </div>
        <label>{{ w("request") }}<textarea v-model="request" rows="6" maxlength="1532" /></label>
        <p>{{ w("candidateHint") }}</p>
        <button
          type="button"
          class="button primary"
          :disabled="
            fields.length < 2 ||
            fields.length > 21 ||
            fields.some((l) => !l.trim() || l.length > 72) ||
            !Number.isInteger(patch) ||
            patch < 0 ||
            patch > 9999
          "
          @click="perform('candidate')"
        >
          {{ w("generate") }}
        </button>
        <template v-if="candidate">
          <strong>SHA-256 · {{ candidate.sha256 }}</strong>
          <details v-for="(text, file) in candidate.files" :key="file">
            <summary>{{ file }}</summary>
            <pre>{{ text }}</pre>
          </details>
          <p>{{ w(candidate.preview ? "preview" : "candidateNext") }}</p>
          <button
            v-if="!candidate.preview"
            type="button"
            class="button secondary"
            @click="downloadSelection('mind-' + kind + '-1.0.' + patch, candidate)"
          >
            {{ w("candidateSave") }}
          </button>
        </template>
      </template>
      <template v-else>
        <h2 class="mind-section-title">
          {{ w("scope") }} · {{ projectId || w("personal") }} · {{ entries.length }} / 32
        </h2>
        <p>{{ w("scopeHint") }}</p>
        <div class="work-actions">
          <label v-for="id in modes" :key="id" class="choose"
            ><input v-model="mode" type="radio" :value="id" />{{ w(id) }}</label
          >
        </div>
        <div v-if="visible.length" class="options">
          <label v-for="m in visible" :key="m.memoryId + '@' + m.version" class="choose">
            <input
              v-model="picked"
              type="checkbox"
              :value="m.memoryId + '@' + m.version"
              :disabled="picked.length >= 32 && !picked.includes(m.memoryId + '@' + m.version)"
            />
            <span
              ><strong>{{ m.title }} · v{{ m.version }}</strong
              ><br />{{ m.content }}</span
            >
          </label>
        </div>
        <button v-else class="button secondary" type="button" @click="$emit('memory')">
          {{ w("go") }}
        </button>
        <label v-if="mode === 'amber'"
          >{{ w("closing") }}<textarea v-model="closing" rows="3" maxlength="512" />
        </label>
        <template v-if="mode === 'heirloom'">
          <label
            >{{ w("recipient") }}<input v-model="recipient" type="text" maxlength="64"
          /></label>
          <label class="choose"
            ><input v-model="allowInheritance" type="checkbox" />{{ w("inherit") }}</label
          >
        </template>
        <p>{{ w(mode === "drill" ? "drillInfo" : "exportInfo") }}</p>
        <button
          type="button"
          class="button primary"
          :disabled="!ready"
          @click="perform(mode === 'drill' ? 'drill' : 'export')"
        >
          {{ w(mode === "drill" ? "queue" : "export") }}
        </button>
        <article v-if="mode === 'drill'">
          <strong role="status"
            >{{ w(report.state === "manual" ? "verify" : report.state) }}
            {{ report.count || "" }}</strong
          >
          <p v-if="report.updatedAtMs">{{ formatDateTime(report.updatedAtMs) }}</p>
          <div class="work-actions">
            <button type="button" class="button secondary" @click="perform('refresh')">
              <RefreshCw :size="14" />{{ w("refresh") }}
            </button>
            <button
              v-if="report.state !== 'none'"
              type="button"
              class="button secondary"
              @click="perform('cancel')"
            >
              {{ w("clear") }}
            </button>
          </div>
        </article>
      </template>
    </fieldset>
  </div>
</template>
<style scoped>
.workshop {
  overflow-wrap: anywhere;
}
fieldset {
  min-width: 0;
  margin: 0;
}
.work-actions,
.choose {
  display: flex;
  align-items: center;
  gap: 10px;
}
.work-actions {
  flex-wrap: wrap;
}
label:not(.choose) {
  display: grid;
  gap: 6px;
}
input[type="text"],
input[type="number"],
textarea {
  padding: 8px 10px;
  min-width: 0;
  color: var(--ink);
  background: var(--paper);
  border: 1px solid var(--line);
  border-radius: 6px;
  font: inherit;
  resize: vertical;
}
input[type="number"] {
  width: 6em;
}
input {
  accent-color: var(--primary);
}
p,
ol {
  margin: 0;
  line-height: 1.65;
  color: var(--muted);
}
fieldset > .button {
  align-self: flex-start;
}
article,
.options .choose {
  border-top: 1px solid var(--line);
  padding: 12px 0;
}
article .work-actions {
  margin-top: 10px;
}
.options {
  max-height: 32vh;
  overflow: auto;
}
pre {
  white-space: pre-wrap;
  max-height: 32vh;
  overflow: auto;
}
summary {
  cursor: pointer;
}
</style>
