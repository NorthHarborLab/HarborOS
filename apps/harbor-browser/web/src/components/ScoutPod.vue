<script setup lang="ts">
import { AppIcon, useDesktopFormatters } from "@mistyberry/desktop-sdk";
import { computed, onMounted, ref } from "vue";
import type { BrowserApiClient } from "../api";
import { t } from "../i18n";
import {
  prepareScreenshot,
  reviewStatus,
  type ScoutCommand,
  type ScoutShare,
  type ScoutSource,
  type ScoutState,
} from "../scout";
import type { BrowserSession } from "../types";

const props = defineProps<{
  api: BrowserApiClient;
  shareOnly?: boolean;
  pageLink?: string;
  confirmDanger: (title: string, content: string, confirmLabel: string) => Promise<boolean>;
}>();
const emit = defineEmits<{
  open: [session: BrowserSession];
  changed: [];
  error: [error: unknown];
}>();
const formatters = useDesktopFormatters();
const panel = ref<"sources" | "inbox">(props.shareOnly ? "inbox" : "sources");
const receipt = ref<"scoutSaved" | "scoutFailed">();
const state = ref<ScoutState>({ journal: { sources: [], inbox: [] } });
const busy = ref(false);
const reading = ref("");
const url = ref("");
const budget = ref(3);
const intervalMinutes = ref(60);
const sourceKind = ref<ScoutSource["kind"]>("feed");
const shareKind = ref<ScoutShare["kind"]>("text");
const text = ref("");
const image = ref("");
const fileError = ref(false);
const encoding = ref(false);
const current = computed(() =>
  state.value.journal.sources.find((s) => state.value.session?.profileId === "scout_" + s.id),
);
const sourceNames = { feed: "scoutFeed", api: "scoutApi", page: "scoutPage" } as const;
const shareNames = { text: "scoutText", link: "scoutLink", image: "scoutImage" } as const;
let sequence = 0;

function date(ms: number) {
  return formatters.formatDateTime(new Date(ms).toISOString());
}

async function run(command?: ScoutCommand) {
  const token = ++sequence;
  busy.value = true;
  reading.value = command?.action === "read" || command?.action === "verify" ? command.id : "";
  try {
    if (props.shareOnly) {
      if (command?.action !== "share") return;
      receipt.value = undefined;
      await props.api.shareToScout(command);
      text.value = "";
      image.value = "";
      shareKind.value = "text";
      receipt.value = "scoutSaved";
      return;
    }
    const result = await props.api.scout(command);
    if (token !== sequence) return;
    state.value = result;
    if (command?.action === "allow") url.value = "";
    if (command?.action === "share") {
      text.value = "";
      image.value = "";
      shareKind.value = "text";
    }
    if (command?.action === "open" && result.session) emit("open", result.session);
    if (command?.action === "collect" || command?.action === "revoke") emit("changed");
  } catch (error) {
    if (token !== sequence) return;
    if (props.shareOnly) {
      receipt.value = "scoutFailed";
      return;
    }
    emit("error", error);
    if (command) {
      if (command.action === "collect" || command.action === "open") emit("changed");
      await run();
    }
  } finally {
    if (token === sequence) {
      busy.value = false;
      reading.value = "";
    }
  }
}

async function remove(action: "revoke" | "forget", id: string) {
  const label = t(action === "revoke" ? "scoutRevoke" : "scoutForget");
  if (
    await props.confirmDanger(
      label,
      t(action === "revoke" ? "scoutRevokeNote" : "scoutForgetNote"),
      label,
    )
  )
    await run({ action, id });
}

async function chooseImage(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  if (!file) return;
  input.value = "";
  fileError.value = false;
  image.value = "";
  encoding.value = true;
  try {
    image.value = await prepareScreenshot(file);
  } catch {
    fileError.value = true;
  } finally {
    encoding.value = false;
  }
}

onMounted(() => {
  if (!props.shareOnly) void run();
});
</script>

<template>
  <section class="section-page scout" :class="{ 'share-only': shareOnly }">
    <div v-if="!shareOnly" class="scout-row">
      <button
        v-for="tab in ['sources', 'inbox'] as const"
        :key="tab"
        type="button"
        class="button scout-view"
        :aria-pressed="panel === tab"
        @click="panel = tab"
      >
        {{ t(tab === "sources" ? "scoutSources" : "scoutInbox") }}
        {{ formatters.formatNumber(state.journal[tab].length) }}
      </button>
      <button class="button push" type="button" :disabled="busy" @click="run()">
        <AppIcon name="lucide:refresh-cw" :size="14" />{{ t("refresh") }}
      </button>
    </div>
    <template v-if="panel === 'sources'">
      <div v-if="current && state.session" class="security-card handoff">
        <strong>{{ t("scoutHandoff") }}</strong>
        <bdi>{{ current.url }}</bdi>
        <span class="field-hint">{{ t("scoutCollectNote") }}</span>
        <div class="scout-row">
          <button
            class="button"
            type="button"
            :disabled="busy"
            @click="emit('open', state.session)"
          >
            {{ t("scoutResume") }}
          </button>
          <button
            class="button primary"
            type="button"
            :disabled="busy"
            @click="run({ action: 'collect', id: current.id, sessionId: state.session.id })"
          >
            {{ t("scoutCollect") }}
          </button>
        </div>
      </div>
      <form
        class="security-card source-form"
        @submit.prevent="run({ action: 'allow', url, kind: sourceKind, budget, intervalMinutes })"
      >
        <header>
          <h2>{{ t("scoutAddSource") }}</h2>
          <span class="field-hint">{{ t("scoutIntro") }}</span>
        </header>
        <div class="source-fields">
          <label class="source-url"
            >{{ t("scoutAddress") }}
            <input
              v-model.trim="url"
              required
              maxlength="1024"
              type="url"
              class="fluent-input"
              dir="ltr"
              placeholder="https://example.org/feed"
              autocomplete="off"
            />
          </label>
          <label
            >{{ t("scoutType") }}
            <select v-model="sourceKind" class="fluent-select">
              <option v-for="(name, kind) in sourceNames" :key="kind" :value="kind">
                {{ t(name) }}
              </option>
            </select>
          </label>
          <label
            >{{ t("scoutInterval")
            }}<input
              v-model.number="intervalMinutes"
              required
              type="number"
              min="1"
              max="720"
              class="fluent-input"
          /></label>
          <label
            >{{ t("scoutBudget")
            }}<input
              v-model.number="budget"
              required
              type="number"
              min="1"
              max="24"
              class="fluent-input"
          /></label>
          <button
            class="button primary"
            type="submit"
            :disabled="busy || !url || state.journal.sources.length >= 8"
          >
            {{ t("scoutAllow") }}
          </button>
        </div>
        <aside class="field-hint source-limits">
          <AppIcon name="lucide:shield-check" :size="16" />
          <div>
            <strong>{{ t("scoutLimits") }}</strong>
            <p>{{ t(sourceKind === "page" ? "scoutPageNote" : "scoutReadNote") }}</p>
            <p>{{ t("scoutDns") }}</p>
          </div>
        </aside>
      </form>
      <p class="field-hint">{{ t("scoutEvidenceNote") }}</p>
      <article v-for="source in state.journal.sources" :key="source.id" class="security-card">
        <div class="scout-row">
          <strong>{{ t(sourceNames[source.kind]) }}</strong>
          <bdi class="grow">{{ source.url }}</bdi>
        </div>
        <p class="field-hint">
          {{
            t("scoutUsage", {
              count: formatters.formatNumber(source.remaining),
              minutes: formatters.formatNumber(source.intervalMinutes),
              expires: date(source.expiresAt),
            })
          }}
        </p>
        <p v-if="source.nextAt && source.remaining" class="field-hint">
          {{ t("scoutNext", { time: date(source.nextAt) }) }}
        </p>
        <template v-if="source.first">
          <strong :class="{ mismatch: reviewStatus(source) === 'scoutConflict' }">{{
            t(reviewStatus(source))
          }}</strong>
          <div class="comparison">
            <template v-for="(entry, index) in [source.first, source.latest]" :key="index">
              <div v-if="entry" class="evidence">
                <span class="field-hint"
                  >{{ t(index ? "scoutLatest" : "scoutFirst") }} · {{ date(entry.time) }}</span
                >
                <pre dir="auto">{{ entry.excerpt }}</pre>
                <code>{{ entry.digest }}</code>
              </div>
            </template>
          </div>
        </template>
        <div class="scout-row">
          <button
            v-if="source.kind === 'page'"
            type="button"
            class="button"
            :disabled="busy || !!current || !source.remaining"
            @click="run({ action: 'open', id: source.id })"
          >
            {{ t("scoutOpen") }}
          </button>
          <button
            v-else
            type="button"
            class="button"
            :disabled="busy || !source.remaining"
            @click="run({ action: source.first ? 'verify' : 'read', id: source.id })"
          >
            {{
              t(reading === source.id ? "scoutReading" : source.first ? "scoutVerify" : "scoutRead")
            }}
          </button>
          <button
            type="button"
            class="button push"
            :disabled="busy && reading !== source.id"
            @click="remove('revoke', source.id)"
          >
            {{ t("scoutRevoke") }}
          </button>
        </div>
      </article>
    </template>
    <template v-else>
      <form
        class="security-card"
        @input="receipt = undefined"
        @submit.prevent="
          run({
            action: 'share',
            kind: shareKind,
            text,
            image: shareKind === 'image' ? image : undefined,
          })
        "
      >
        <div class="scout-row">
          <select
            v-model="shareKind"
            class="fluent-select"
            :aria-label="t('scoutType')"
            :disabled="encoding"
            @change="
              image = '';
              fileError = false;
            "
          >
            <option v-for="(name, kind) in shareNames" :key="kind" :value="kind">
              {{ t(name) }}
            </option>
          </select>
          <button
            v-if="shareKind === 'link' && pageLink && /^https?:/.test(pageLink)"
            type="button"
            class="button"
            @click="text = pageLink"
          >
            {{ t("scoutCurrent") }}
          </button>
        </div>
        <template v-if="shareKind === 'image'">
          <label
            >{{ t("scoutChoose")
            }}<input
              type="file"
              accept="image/jpeg,image/png,image/webp"
              :disabled="encoding"
              @change="chooseImage"
          /></label>
          <p v-if="fileError" role="alert">{{ t("scoutImageFailed") }}</p>
          <img v-if="image" :src="'data:image/jpeg;base64,' + image" :alt="t('scoutImage')" />
        </template>
        <textarea
          v-model.trim="text"
          class="fluent-textarea"
          :aria-label="t('scoutText')"
          :placeholder="t(shareKind === 'image' ? 'scoutCaption' : 'scoutPaste')"
          maxlength="4000"
        />
        <p class="field-hint">{{ t("scoutShareNote") }}</p>
        <p v-if="receipt" role="status">{{ t(receipt) }}</p>
        <div class="scout-row">
          <button
            class="button primary push"
            type="submit"
            :disabled="busy || encoding || (shareKind === 'image' ? !image : !text)"
          >
            {{ t("scoutSave") }}
          </button>
        </div>
      </form>
      <article v-for="entry in state.journal.inbox" :key="entry.id" class="security-card">
        <div class="scout-row">
          <strong>{{ t(shareNames[entry.kind]) }}</strong>
          <span class="field-hint">{{ date(entry.time) }}</span>
          <button
            class="button push"
            type="button"
            :disabled="busy"
            @click="remove('forget', entry.id)"
          >
            {{ t("scoutForget") }}
          </button>
        </div>
        <img
          v-if="entry.image"
          :src="'data:image/jpeg;base64,' + entry.image"
          :alt="t('scoutImage')"
        />
        <pre v-if="entry.text" dir="auto">{{ entry.text }}</pre>
      </article>
    </template>
  </section>
</template>

<style scoped>
.scout {
  font-size: 13px;
  line-height: 1.5;
  overflow-wrap: anywhere;
}
.scout-view[aria-pressed="true"] {
  background: var(--accent-soft);
  color: var(--accent-text);
  border-color: var(--accent);
  font-weight: 600;
}
.scout .source-form {
  gap: 16px;
  background-color: var(--surface-elevated);
  padding: 18px 20px;
}
.source-form h2 {
  font-size: 18px;
  font-weight: 600;
  margin: 0 0 3px;
}
.source-fields {
  display: grid;
  gap: 14px;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  align-items: end;
}
.source-url {
  grid-column: span 2;
}
.source-fields :is(input, select, button) {
  min-width: 0;
  width: 100%;
  height: 36px;
}
.source-limits {
  display: flex;
  gap: 8px;
  border-top: 1px solid var(--border);
  padding-top: 14px;
}
.source-limits strong {
  color: var(--text);
  font-weight: 600;
}
.source-limits :deep(svg) {
  flex: none;
  color: var(--accent-text);
}
.source-limits p {
  margin: 4px 0 0;
}
@container manager-content (max-width: 540px) {
  .source-fields {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
  .source-fields > :is(label:nth-child(2), button) {
    grid-column: span 2;
  }
  .scout .source-form {
    padding: 14px;
  }
}
.share-only {
  height: 100%;
  max-width: 560px;
  margin: auto;
  justify-content: safe center;
}
.share-only :is(input, textarea, select, button) {
  min-height: 44px;
  max-width: 100%;
  font-size: 16px;
}
.share-only textarea {
  min-height: 150px;
}
.share-only img {
  max-height: 30vh;
}
.share-only button {
  width: 100%;
}
.scout-row {
  display: flex;
  gap: 10px;
  align-items: end;
  flex-wrap: wrap;
}
.scout-row > select {
  width: auto;
}
.grow {
  flex: 1 1 210px;
  min-width: 0;
}
.push {
  margin-inline-start: auto;
}
.security-card {
  gap: 12px;
  flex-shrink: 0;
}
label {
  display: grid;
  gap: 5px;
  min-width: 0;
  font-weight: 500;
}
.handoff {
  border-inline-start: 3px solid var(--accent);
}
.comparison {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 270px), 1fr));
  gap: 12px;
}
.evidence {
  background: var(--canvas);
  border-radius: 5px;
  padding: 10px;
  min-width: 0;
}
pre {
  margin: 8px 0;
  white-space: pre-wrap;
  overflow: auto;
  max-height: 220px;
  font: inherit;
}
code {
  font-family: var(--font-mono);
  font-size: 12px;
  color: var(--text-muted);
}
.mismatch {
  color: var(--warning);
}
img {
  max-width: 100%;
  max-height: 360px;
  align-self: flex-start;
  object-fit: contain;
}
</style>
