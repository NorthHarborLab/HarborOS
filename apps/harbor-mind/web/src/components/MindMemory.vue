<script setup lang="ts">
import { vFormLabels } from "../formLabels";
import { computed, ref } from "vue";
import {
  EmptyState,
  FormModal,
  desktopLocale,
  SearchBox,
  SquareSwitch,
  useDesktopFormatters,
  type AppFeedbackController,
  type createDesktopClient,
} from "@mistyberry/desktop-sdk";
import {
  LockKeyhole,
  LockKeyholeOpen,
  Pencil,
  Plus,
  RefreshCw,
  Trash2,
  ChevronDown,
} from "lucide-vue-next";
import { t } from "../i18n";
import { memoryDraft, memoryWrite, projectMemories, linkTargets } from "../memory";
import type { MindMemoryItemDto as Memory } from "../types";

const props = defineProps<{
  backend: ReturnType<typeof createDesktopClient>["appBackend"];
  feedback: AppFeedbackController;
  items: Memory[];
  projectId: string;
  busy: boolean;
  refresh: () => Promise<void>;
}>();
defineEmits<{ chooseProject: [] }>();
const kinds = {
  preference: "kindPreference",
  fact: "kindFact",
  episodic: "kindEpisodic",
  ephemeral: "kindEphemeral",
} as const;
const { formatDateTime, formatNumber } = useDesktopFormatters();
const search = ref("");
const saving = ref(false);
const editing = ref(false);
const draft = ref(memoryDraft(props.projectId));
const busy = computed(() => props.busy || saving.value);
const matches = computed(() => projectMemories(props.items, props.projectId, search.value));
const lookup = computed(
  () => new Map(projectMemories(props.items, props.projectId).map((m) => [m.memoryId, m])),
);
const targets = computed(() => linkTargets(props.items, draft.value));
const valid = computed(() => {
  const { title, content, ttlHours } = draft.value;
  return (
    !!title.trim() &&
    !!content.trim() &&
    (ttlHours === "" || (Number.isInteger(ttlHours) && ttlHours >= 1 && ttlHours <= 8760))
  );
});

function edit(item?: Memory) {
  draft.value = memoryDraft(props.projectId, item);
  editing.value = true;
}
async function commit(input: ReturnType<typeof memoryDraft>, confirm = false) {
  if (busy.value) return;
  saving.value = true;
  try {
    if (confirm && !(await props.feedback.message.question(t("confirmMemoryQuestion")))) return;
    const saved = await props.backend.postJson<Memory>(
      "/memories",
      memoryWrite(input, confirm ? "confirm" : input.memoryId ? "correct" : "upsert"),
    );
    editing.value = false;
    search.value = "";
    props.feedback.tip.success(
      t(saved.status === "pending" ? "memoryAwaiting" : "memoryCreatedSuccess"),
    );
  } catch (err) {
    props.feedback.notifyError(err, t("memoryError"));
  } finally {
    await props.refresh();
    saving.value = false;
  }
}
async function forget(item: Memory) {
  if (busy.value) return;
  saving.value = true;
  try {
    if (!(await props.feedback.message.question(t("forgetConfirm")))) return;
    await props.backend.deleteJson(
      `/memories/${encodeURIComponent(item.memoryId)}?version=${item.version}`,
    );
    props.feedback.tip.success(t("forgottenSuccess"));
  } catch (err) {
    props.feedback.notifyError(err, t("memoryError"));
  } finally {
    await props.refresh();
    saving.value = false;
  }
}
</script>

<template>
  <div class="mind-page-scroll memory-page" :aria-busy="busy">
    <section class="mind-section-card">
      <div class="mind-toolbar">
        <button class="button secondary" :disabled="busy" @click="$emit('chooseProject')">
          {{ projectId || t("personalMemory") }} <ChevronDown :size="14" />
        </button>
        <SearchBox
          v-model="search"
          :placeholder="t('memorySearchPlaceholder')"
          :aria-label="t('memorySearchPlaceholder')"
        />
        <div class="mind-card-btns">
          <button
            class="button secondary"
            :disabled="busy"
            :aria-label="t('opRefresh')"
            :title="t('opRefresh')"
            @click="refresh()"
          >
            <RefreshCw :size="15" />
          </button>
          <button class="button primary" :disabled="busy" @click="edit()">
            <Plus :size="15" /> {{ t("addMemory") }}
          </button>
        </div>
      </div>
      <EmptyState
        v-if="!matches.length && !busy"
        :description="t(search ? 'noMatches' : 'memoryEmpty')"
      />
      <div v-else class="memory-list-grid">
        <article
          v-for="m in matches"
          :key="m.memoryId"
          class="mind-rich-card"
          :data-status="m.status"
        >
          <div class="mind-rich-card-head">
            <strong>{{ m.title }}</strong>
            <span class="mind-badge"
              >{{ t(m.status === "pending" ? "memoryPending" : "memoryActive") }} · v{{
                formatNumber(m.version)
              }}</span
            >
          </div>
          <p class="memory-content">{{ m.content }}</p>
          <div v-if="m.conflictWith" class="conflict">
            <strong>{{ t("conflictCurrent") }}</strong>
            <p class="memory-content">{{ lookup.get(m.conflictWith)?.content }}</p>
            <small v-if="lookup.get(m.conflictWith)?.locked">{{ t("conflictLocked") }}</small>
          </div>
          <small>
            {{ t(kinds[m.kind]) }} ·
            {{ t(m.purpose === "journal" ? "journalOnly" : "chatMemory") }} ·
            {{ t(m.sensitivity === "local_only" ? "sensLocalOnly" : "sensNormal") }}
          </small>
          <small>
            {{ t("evidenceCount", { count: formatNumber(m.evidenceCount ?? 1) }) }}
            · {{ t("memorySource") }} · {{ m.sourceRef || t("manualMemory") }}
          </small>
          <small v-if="m.expiresAtMs"
            >{{ t("memoryUntil") }} · {{ formatDateTime(m.expiresAtMs) }}</small
          >
          <small v-if="m.relatedIds?.length"
            >{{ t("related") }} ·
            {{
              m.relatedIds
                .map((id) => lookup.get(id)?.title)
                .filter(Boolean)
                .join(" · ")
            }}</small
          >
          <div class="mind-card-btns">
            <button
              v-if="m.status === 'pending'"
              class="button primary"
              :disabled="busy || !!(m.conflictWith && (lookup.get(m.conflictWith)?.locked ?? true))"
              @click="commit(memoryDraft(projectId, m), true)"
            >
              {{ t("confirmMemory") }}
            </button>
            <template v-else>
              <button class="button secondary" :disabled="busy" @click="edit(m)">
                <Pencil :size="14" /> {{ t("correctMemory") }}
              </button>
              <button
                class="button secondary"
                :disabled="busy"
                @click="commit({ ...memoryDraft(projectId, m), locked: !m.locked })"
              >
                <LockKeyhole v-if="m.locked" :size="14" /><LockKeyholeOpen v-else :size="14" />
                {{ t(m.locked ? "unlockMemory" : "lockMemory") }}
              </button>
            </template>
            <button class="button secondary" :disabled="busy" @click="forget(m)">
              <Trash2 :size="14" />
              {{ t(m.status === "pending" ? "dismissMemory" : "forgetMemory") }}
            </button>
          </div>
        </article>
      </div>
    </section>
    <FormModal
      v-form-labels="desktopLocale"
      :busy-text="t('formSaving')"
      :open="editing"
      :title="t(draft.memoryId ? 'correctMemory' : 'memoryModalTitle')"
      :maximizable="false"
      :show-reset="false"
      :busy="saving"
      :confirm-disabled="busy || !valid"
      :confirm-text="t('saveMemory')"
      @confirm="valid && commit(draft)"
      @cancel="editing = false"
    >
      <div class="memory-form">
        <strong>{{ projectId || t("personalMemory") }}</strong>
        <div class="options">
          <label class="field">
            <span>{{ t("fieldMemoryKind") }}</span>
            <select v-model="draft.kind" class="mind-select">
              <option v-for="(key, kind) in kinds" :key="kind" :value="kind">{{ t(key) }}</option>
            </select>
          </label>
          <label class="field">
            <span>{{ t("memoryPurpose") }}</span>
            <select
              v-model="draft.purpose"
              class="mind-select"
              :disabled="!!draft.memoryId"
              @change="draft.relatedIds = []"
            >
              <option value="chat">{{ t("chatMemory") }}</option>
              <option value="journal">{{ t("journalOnly") }}</option>
            </select>
          </label>
        </div>
        <label class="field">
          <span>{{ t("fieldMemoryTitle") }}</span>
          <input v-model="draft.title" type="text" maxlength="120" required />
        </label>
        <label class="field">
          <span>{{ t("fieldMemoryContent") }}</span>
          <textarea
            v-model="draft.content"
            rows="3"
            maxlength="2000"
            required
          />
        </label>
        <div class="options">
          <label class="field">
            <span>{{ t("fieldMemorySensitivity") }}</span>
            <select v-model="draft.sensitivity" class="mind-select" @change="draft.relatedIds = []">
              <option value="normal">{{ t("sensNormal") }}</option>
              <option value="local_only">{{ t("sensLocalOnly") }}</option>
            </select>
          </label>
          <label class="field">
            <span>{{ t("ttlHours") }}</span>
            <input
              v-model.number="draft.ttlHours"
              type="number"
              min="1"
              max="8760"
              :placeholder="
                t(
                  draft.memoryId
                    ? 'keepExpiry'
                    : draft.kind === 'ephemeral'
                      ? 'temporaryExpiry'
                      : 'noExpiry',
                )
              "
            />
          </label>
        </div>
        <details v-if="targets.length">
          <summary>{{ t("related") }} · {{ formatNumber(draft.relatedIds.length) }}/8</summary>
          <label v-for="m in targets" :key="m.memoryId" class="relation">
            <input
              v-model="draft.relatedIds"
              type="checkbox"
              :value="m.memoryId"
              :disabled="draft.relatedIds.length >= 8 && !draft.relatedIds.includes(m.memoryId)"
            />
            {{ m.title }}
          </label>
        </details>
        <SquareSwitch v-model="draft.locked" :label="t('fieldMemoryLocked')" />
      </div>
    </FormModal>
  </div>
</template>

<style scoped>
.memory-page,
.memory-form {
  font-variant-numeric: tabular-nums;
  overflow-wrap: anywhere;
}
.memory-page small {
  font-size: 12px;
  color: var(--muted);
}
.memory-page .mind-badge {
  font-family: var(--font-sans);
  font-size: 12px;
  color: var(--muted);
  background: var(--paper);
}
.memory-page .memory-content {
  white-space: pre-wrap;
  color: var(--ink);
  font-size: 14px;
}
.memory-page article .mind-card-btns {
  margin-top: auto;
}
.memory-page [data-status="pending"] .mind-badge {
  background: var(--accent-soft);
  color: var(--accent-text);
}
.conflict {
  padding: 8px 12px;
  background: var(--paper);
  border-inline-start: 2px solid var(--accent);
  font-size: 12px;
}
.memory-form {
  display: grid;
  gap: 12px;
}
.memory-form .options {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(190px, 100%), 1fr));
  gap: 12px;
}
.memory-form .field,
.memory-form .mind-select {
  min-width: 0;
  width: 100%;
}
.memory-form details {
  max-height: 9rem;
  overflow: auto;
}
.memory-form summary {
  cursor: pointer;
}
.relation {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 4px;
}
</style>
