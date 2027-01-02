<script setup lang="ts">
import { AppIcon, useDesktopFormatters } from "@mistyberry/desktop-sdk";
import { computed, ref, watch } from "vue";
import { t } from "../i18n";
import type { BrowserEngine, BrowserMode, BrowserProfile, BrowserSession } from "../types";

const props = defineProps<{
  current?: string;
  engine: BrowserEngine;
  sessions: BrowserSession[];
  profiles: BrowserProfile[];
  busy: boolean;
}>();
const emit = defineEmits<{
  refresh: [];
  resume: [id: string];
  close: [session: BrowserSession];
  launch: [profile: BrowserProfile | null | undefined, url: string, mode: BrowserMode];
}>();
const format = useDesktopFormatters();
const settings = ref<HTMLDetailsElement>();
function showSettings() {
  if (!settings.value) return;
  settings.value.open = true;
  settings.value.scrollIntoView({ block: "nearest" });
  settings.value.querySelector("select")?.focus({ preventScroll: true });
}
const selected = ref("@personal");
const mode = ref<BrowserMode>("personal");
const address = ref("");
const available = computed(() =>
  props.profiles.filter(
    (item) =>
      !item.personalDefault &&
      !props.sessions.some(
        (session) => session.profileId === item.id && session.mode === mode.value,
      ),
  ),
);
const profile = computed(() => available.value.find((entry) => entry.id === selected.value));
const persistent = computed(() => mode.value === "personal" && selected.value === "@personal");
const runningDefault = computed(
  () =>
    persistent.value &&
    props.sessions.some(
      (session) =>
        session.mode === "personal" &&
        props.profiles.some((p) => p.personalDefault && p.id === session.profileId),
    ),
);
watch(mode, (value) => {
  selected.value = value === "personal" ? "@personal" : "";
});
watch(profile, (current, previous) => {
  if (previous && !current && selected.value === previous.id)
    selected.value = mode.value === "personal" ? "@personal" : "";
});
watch(
  () => props.current,
  (id) => {
    if (id) {
      address.value = "";
      mode.value = "personal";
    }
  },
);
function open() {
  if (!props.busy)
    emit("launch", persistent.value ? null : profile.value, address.value.trim(), mode.value);
}
</script>
<template>
  <main class="browser-launcher section-page">
    <form class="launch-form" @submit.prevent="open">
      <header class="launch-heading">
        <h2>{{ t("startHeading") }}</h2>
        <button type="button" class="engine-link" :title="t('engineLabel')" @click="showSettings">
          <AppIcon
            :name="engine === 'selkies' ? 'lucide:container' : 'lucide:shield-check'"
            :size="16"
          />
          {{ t(engine === "selkies" ? "selkiesEngine" : "nativeEngine") }}
          <AppIcon name="lucide:chevron-right" :size="14" />
        </button>
      </header>
      <div class="launch-modes" role="group" :aria-label="t('browsingMode')">
        <button
          v-for="item in ['personal', 'collaboration'] as const"
          :key="item"
          type="button"
          :aria-pressed="mode === item"
          :disabled="busy"
          @click="mode = item"
        >
          <AppIcon :name="item === 'personal' ? 'lucide:shield-check' : 'lucide:bot'" :size="16" />
          {{ t(item === "personal" ? "personalMode" : "collaborationMode") }}
        </button>
      </div>
      <div class="launch-fields">
        <label>
          <span>{{ t("launchProfile") }}</span>
          <select v-model="selected" class="fluent-select" :disabled="busy">
            <option v-if="mode === 'personal'" value="@personal">{{ t("personalDefault") }}</option>
            <option value="">{{ t("newAnonymous") }}</option>
            <option v-for="entry in available" :key="entry.id" :value="entry.id">
              {{ entry.name }}
            </option>
          </select>
        </label>
        <label class="launch-address">
          <span>{{ t("startUrl") }}</span>
          <input
            v-model="address"
            class="fluent-input"
            :placeholder="t('startUrlHint')"
            inputmode="url"
            maxlength="4096"
            autocomplete="off"
            spellcheck="false"
            :disabled="busy"
          />
        </label>
        <button class="button primary launcher-open" type="submit" :disabled="busy">
          <AppIcon name="lucide:arrow-up-right" :size="16" />{{
            t(runningDefault ? "resumeDefault" : "openBrowser")
          }}
        </button>
      </div>
      <p class="launch-note">
        <AppIcon
          :name="persistent || profile ? 'lucide:lock-keyhole' : 'lucide:shield-check'"
          :size="14"
        />
        <span
          >{{ t(mode === "personal" ? "personalModeHint" : "collaborationHint") }}
          {{
            t(persistent || profile?.kind === "authenticated" ? "personalHint" : "anonymousHint")
          }}</span
        >
      </p>
    </form>
    <slot name="connect" />
    <details ref="settings" class="launch-settings">
      <summary>
        <AppIcon name="lucide:settings-2" :size="16" />{{ t("navProfiles")
        }}<AppIcon name="lucide:chevron-down" :size="16" />
      </summary>
      <div class="launch-options"><slot /></div>
    </details>
    <section class="session-list" :aria-label="t('runningSessions')">
      <header class="launch-heading">
        <h2>
          {{ t("runningSessions") }} <span>{{ format.formatNumber(sessions.length) }}</span>
        </h2>
        <button
          type="button"
          class="icon-btn"
          :title="t('refresh')"
          :aria-label="t('refresh')"
          :disabled="busy"
          @click="emit('refresh')"
        >
          <AppIcon name="lucide:refresh-cw" :size="16" />
        </button>
      </header>
      <div class="session-rows">
        <div v-if="!sessions.length" class="sessions-empty">
          <AppIcon name="lucide:panels-top-left" :size="32" />
          <strong>{{ t("noWindows") }}</strong>
          <span>{{ t("noWindowsHint") }}</span>
        </div>
        <article v-for="entry in sessions" :key="entry.id" class="session-row">
          <div class="session-symbol">
            <AppIcon
              :name="entry.mode === 'personal' ? 'lucide:shield-check' : 'lucide:bot'"
              :size="18"
            />
          </div>
          <div class="session-info">
            <strong
              ><bdi>{{
                entry.mode === "personal" && entry.engine === "selkies"
                  ? t("personalWindow")
                  : entry.title && entry.title !== "about:blank"
                    ? entry.title
                    : entry.currentUrl === "about:blank"
                      ? t("emptyTab")
                      : entry.currentUrl
              }}</bdi></strong
            >
            <span
              >{{ t(entry.mode === "personal" ? "personalMode" : "collaborationMode") }} ·
              {{ entry.profileName || entry.id }} ·
              {{ t(entry.engine === "selkies" ? "selkiesEngine" : "nativeEngine") }}</span
            >
          </div>
          <span v-if="entry.id === current" class="current-tag">{{ t("currentBrowser") }}</span>
          <button type="button" class="button" :disabled="busy" @click="emit('resume', entry.id)">
            {{ t("resumeBrowser") }}<AppIcon name="lucide:arrow-up-right" :size="14" />
          </button>
          <button
            type="button"
            class="icon-btn row-close"
            :title="t('closeSelected')"
            :aria-label="t('closeSelected')"
            :disabled="busy"
            @click="emit('close', entry)"
          >
            <AppIcon name="lucide:x" :size="16" />
          </button>
        </article>
      </div>
    </section>
  </main>
</template>
<style scoped>
.launch-settings {
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-radius: 8px;
}
.launch-settings > summary {
  list-style: none;
  display: flex;
  align-items: center;
  gap: 9px;
  padding: 0 16px;
  min-height: 44px;
  cursor: pointer;
  font-weight: 600;
  border-radius: 8px;
}
.launch-settings > summary:hover {
  background: var(--control-hover);
}
.launch-settings > summary:focus-visible {
  outline: 2px solid var(--accent);
}
.launch-settings > summary :last-child {
  margin-left: auto;
}
.launch-settings[open] > summary :last-child {
  transform: rotate(180deg);
}
.launch-options {
  padding: 0 14px 14px;
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 12px;
}
.browser-launcher {
  gap: 14px;
  padding: 20px;
}
.launch-form,
.session-rows {
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-radius: 8px;
}
.launch-form {
  padding: 16px 20px;
  display: grid;
  gap: 14px;
}
.launch-heading,
.engine-link,
.launch-note,
.session-row,
.launch-heading h2 {
  display: flex;
  align-items: center;
  gap: 8px;
}
.launch-heading {
  justify-content: space-between;
}
.launch-heading h2 {
  font-size: 18px;
  font-weight: 600;
  line-height: 1.5;
  margin: 0;
}
.engine-link {
  font: inherit;
  font-size: 13px;
  color: var(--accent-text);
  border: 0;
  cursor: pointer;
  border-radius: 4px;
  padding: 6px;
  background: transparent;
}
.engine-link:hover {
  background: var(--control-hover);
}
.launch-modes {
  display: flex;
  flex-wrap: wrap;
  width: fit-content;
  padding: 3px;
  gap: 3px;
  border: 1px solid var(--border);
  border-radius: 7px;
  background: var(--control-hover);
}
.launch-modes button {
  display: inline-flex;
  align-items: center;
  gap: 7px;
  padding: 6px 12px;
  border-radius: 4px;
  font: inherit;
  font-size: 13px;
  border: 1px solid transparent;
  color: inherit;
  background: transparent;
  cursor: pointer;
}
.launch-modes button:hover {
  background: var(--surface-elevated);
}
.launch-modes button[aria-pressed="true"] {
  color: var(--accent);
  border-color: var(--accent);
  background: var(--surface-elevated);
  font-weight: 600;
}
.launch-fields {
  display: grid;
  grid-template-columns: minmax(150px, 1fr) minmax(200px, 2fr) auto;
  align-items: end;
  gap: 12px;
}
.launch-fields label {
  display: grid;
  gap: 7px;
  font-size: 13px;
  font-weight: 500;
  min-width: 0;
}
.launch-fields :is(input, select, button) {
  width: 100%;
  height: 36px;
  min-width: 0;
}
.launcher-open {
  padding-inline: 20px;
}
.launch-note {
  font-size: 12px;
  color: var(--text-muted);
  margin: 0;
  line-height: 1.5;
}
.launch-note :deep(svg),
.engine-link :deep(svg) {
  flex: none;
}
.session-list {
  display: flex;
  flex-direction: column;
  gap: 10px;
}
.session-rows {
  display: flex;
  flex-direction: column;
}
.sessions-empty {
  flex: 1;
  min-height: clamp(104px, 22vh, 180px);
  display: flex;
  align-items: center;
  justify-content: center;
  flex-direction: column;
  gap: 8px;
  padding: 20px;
  text-align: center;
  font-size: 13px;
  line-height: 1.5;
  color: var(--text-muted);
}
.sessions-empty strong {
  color: var(--text);
  font-size: 14px;
  font-weight: 500;
  margin-top: 4px;
}
.session-row {
  gap: 12px;
  padding: 14px 16px;
}
.session-row + .session-row {
  border-top: 1px solid var(--border);
}
.session-symbol {
  display: grid;
  place-items: center;
  height: 36px;
  width: 36px;
  flex: none;
  color: var(--accent-text);
  background: var(--accent-soft);
  border-radius: 8px;
}
.session-info {
  min-width: 0;
  flex: 1;
  display: grid;
  gap: 4px;
}
.session-info strong,
.session-info span {
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
  font-weight: 500;
  font-size: 14px;
}
.session-info span {
  color: var(--text-muted);
  font-size: 12px;
  font-weight: 400;
}
.launch-heading h2 span,
.current-tag {
  font-size: 12px;
  line-height: 20px;
  min-width: 20px;
  text-align: center;
  padding: 0 6px;
  border-radius: 6px;
  color: var(--text-muted);
  background: var(--control-hover);
  font-weight: 500;
}
.current-tag {
  background: var(--accent-soft);
  color: var(--accent-text);
}
.row-close:hover {
  color: var(--danger);
  background: var(--danger-soft);
}
@container manager-content (max-width: 620px) {
  .browser-launcher {
    padding: 14px;
  }
  .launch-fields {
    grid-template-columns: minmax(0, 1fr) auto;
  }
  .launch-address {
    grid-column: 1/-1;
    grid-row: 1;
  }
  .launch-form {
    padding: 14px;
  }
  .current-tag {
    display: none;
  }
}
@container manager-content (max-width: 460px) {
  .launch-fields {
    display: flex;
    flex-direction: column;
    align-items: stretch;
  }
  .session-row {
    gap: 6px;
    padding: 10px 6px;
  }
  .session-symbol {
    display: none;
  }
  .launch-heading {
    flex-wrap: wrap;
  }
  .engine-link {
    padding-inline: 0;
    max-width: 100%;
  }
}
</style>
