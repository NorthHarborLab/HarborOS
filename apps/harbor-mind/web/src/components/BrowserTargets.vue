<script setup lang="ts">
import { ref, computed, onUnmounted } from "vue";
import { ArrowDown, ArrowUp, Globe, RefreshCw, X } from "lucide-vue-next";
import type { AppFeedbackController, createDesktopClient } from "@mistyberry/desktop-sdk";
import { t } from "../i18n";

interface Target {
  id: string;
  name: string;
  engine: "chrome" | "native" | "selkies";
  mode: "paused" | "read" | "scroll";
}
const props = defineProps<{
  backend: ReturnType<typeof createDesktopClient>["appBackend"];
  feedback: AppFeedbackController;
}>();
const open = ref(false);
const busy = ref(false);
const selected = ref("");
const targets = ref<Target[]>([]);
const target = computed(() => targets.value.find((item) => item.id === selected.value));
const preview = ref<string | null>(null);
let revision = 0;
function close() {
  revision++;
  open.value = false;
  busy.value = false;
  preview.value = null;
  targets.value = [];
  selected.value = "";
}
onUnmounted(close);
async function refresh() {
  const current = ++revision;
  open.value = true;
  busy.value = true;
  preview.value = null;
  const previous = selected.value;
  selected.value = "";
  targets.value = [];
  try {
    const result = await props.backend.getJson<Target[]>("/browser/targets");
    if (current !== revision) return;
    targets.value = result;
    if (result.some((item) => item.id === previous)) selected.value = previous;
  } catch (error) {
    if (current === revision) props.feedback.notifyError(error, t("browserFailed"));
  } finally {
    if (current === revision) busy.value = false;
  }
}
async function act(action: "read" | "up" | "down" | "takeover") {
  const id = selected.value;
  if (!target.value || busy.value) return;
  const current = ++revision;
  preview.value = null;
  busy.value = true;
  try {
    const result = await props.backend.postJson<{ id: string; action: string; text?: string }>(
      "/browser/action",
      { id, action },
    );
    if (revision !== current || id !== selected.value) return;
    if (result.id !== id || result.action !== action) throw new Error(t("browserFailed"));
    if (action === "read") preview.value = result.text || t("browserNoText");
    if (action === "takeover") {
      props.feedback.tip.success(t("browserStopped"));
      await refresh();
    }
  } catch (error) {
    if (revision === current) {
      selected.value = "";
      targets.value = [];
      props.feedback.notifyError(error, t("browserFailed"));
    }
  } finally {
    if (current === revision) busy.value = false;
  }
}
</script>
<template>
  <div class="browser-control" @keydown.esc="close">
    <button
      class="mind-mic"
      type="button"
      :aria-label="t('browserTargets')"
      :title="t('browserTargets')"
      :aria-expanded="open"
      @click="open ? close() : refresh()"
    >
      <Globe :size="19" />
    </button>
    <section
      v-if="open"
      class="browser-targets"
      :aria-label="t('browserTargets')"
      :aria-busy="busy"
    >
      <div>
        <strong>{{ t("browserTargets") }}</strong>
        <button
          class="icon-button"
          type="button"
          :disabled="busy"
          :aria-label="t('browserRefresh')"
          @click="refresh"
        >
          <RefreshCw :size="16" />
        </button>
        <button class="icon-button" type="button" :aria-label="t('formClose')" @click="close">
          <X :size="17" />
        </button>
      </div>
      <small v-if="!targets.length">{{ t(busy ? "browserLoading" : "browserEmpty") }}</small>
      <template v-else>
        <select
          v-model="selected"
          :disabled="busy"
          :aria-label="t('browserSelect')"
          class="fluent-select"
          @change="preview = null"
        >
          <option value="" disabled>{{ t("browserSelect") }}</option>
          <option v-for="entry in targets" :key="entry.id" :value="entry.id">
            {{
              entry.engine === "chrome"
                ? "Chrome"
                : entry.engine === "selkies"
                  ? "Docker"
                  : t("browserNative")
            }}
            · {{ entry.name }} · {{ entry.id.slice(-6) }}
          </option>
        </select>
        <small v-if="target?.mode === 'paused'">{{ t("browserPaused") }}</small>
        <template v-else-if="target">
          <div>
            <button type="button" class="button" :disabled="busy" @click="act('read')">
              {{ t("browserRead") }}
            </button>
            <template v-if="target.mode === 'scroll'">
              <button
                class="icon-button"
                type="button"
                :disabled="busy"
                :aria-label="t('browserUp')"
                @click="act('up')"
              >
                <ArrowUp :size="17" />
              </button>
              <button
                class="icon-button"
                type="button"
                :disabled="busy"
                :aria-label="t('browserDown')"
                @click="act('down')"
              >
                <ArrowDown :size="17" />
              </button>
            </template>
            <button type="button" class="button" :disabled="busy" @click="act('takeover')">
              {{ t("browserTakeover") }}
            </button>
          </div>
          <small>{{ t("browserHint") }}</small>
          <p v-if="preview !== null" dir="auto">{{ preview }}</p>
        </template>
      </template>
    </section>
  </div>
</template>
<style scoped>
.browser-control {
  position: relative;
}
.browser-control [aria-expanded="true"] {
  color: var(--indigo);
  background: var(--tint);
}
.browser-targets {
  position: absolute;
  z-index: 10;
  bottom: calc(100% + 20px);
  right: -78px;
  width: min(395px, calc(100vw - 105px));
  max-height: 55vh;
  overflow: auto;
  display: grid;
  gap: 12px;
  background: var(--compose);
  color: var(--ink);
  padding: 15px;
  border: 1px solid var(--line);
  border-radius: 12px;
  box-shadow: 0 8px 24px #0002;
}
.browser-targets > div {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}
.browser-targets strong {
  flex: 1;
  font-size: 14px;
}
.browser-targets small {
  font-size: 12px;
  line-height: 1.6;
  color: var(--muted);
}
.browser-targets select {
  width: 100%;
  min-width: 0;
  max-width: 100%;
}
.browser-targets > * {
  min-width: 0;
}
.browser-targets p {
  white-space: pre-wrap;
  overflow-wrap: anywhere;
  line-height: 1.6;
  margin: 0;
  font-size: 13px;
  max-height: 22vh;
  overflow: auto;
}
.browser-targets button,
.browser-targets select {
  border: 1px solid var(--line);
  background: var(--paper);
  color: var(--ink);
  border-radius: 7px;
  min-height: 32px;
  padding: 5px 10px;
  font: inherit;
  font-size: 13px;
  cursor: pointer;
}
.browser-targets button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  font-weight: 550;
}
.browser-targets .icon-button {
  padding: 0;
  width: 32px;
}
.browser-targets > div:first-child .icon-button {
  background: transparent;
  border-color: transparent;
}
.browser-targets button:enabled:hover,
.browser-targets select:hover {
  background: var(--tint);
}
.browser-targets button:disabled {
  opacity: 0.56;
  cursor: progress;
}
.browser-targets :is(button, select):focus-visible {
  outline: 2px solid var(--indigo);
  outline-offset: 2px;
}
.browser-targets .button:first-child {
  background: var(--primary);
  color: white;
  border-color: transparent;
}
.browser-targets .button:first-child:enabled:hover {
  background: color-mix(in srgb, var(--primary) 90%, black);
}
.browser-targets .button:last-child {
  margin-left: auto;
  color: var(--indigo);
}
.browser-targets p {
  padding: 10px;
  border: 1px solid var(--line);
  border-radius: 8px;
  background: var(--paper);
}
</style>
