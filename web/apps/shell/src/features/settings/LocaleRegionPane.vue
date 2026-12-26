<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { Check, Globe } from "lucide-vue-next";
import TimeZoneSelect from "@desktop/ui/TimeZoneSelect.vue";
import type { DesktopPreferences } from "@desktop/core";
import { request } from "../auth/api";
import { getShellLabels, isEnglish } from "./i18n";
import { normalizeLocale, resolveBackendTimeZoneId, type SupportedLocale } from "./types";

const props = defineProps<{
  displayName: string;
  preferredLocale: SupportedLocale;
  preferences: DesktopPreferences;
  savePreferences: (next: DesktopPreferences) => Promise<boolean>;
  refreshLocale: (nextLocale: SupportedLocale) => Promise<void>;
}>();

const draftLocale = ref<SupportedLocale>(normalizeLocale(props.preferredLocale));
const draftTimeZone = ref<string>(props.preferences.timeZone || "Asia/Shanghai");
const busy = ref(false);
const error = ref("");
const success = ref("");

const en = computed(() => isEnglish(props.preferredLocale));
const labels = computed(() => getShellLabels(props.preferredLocale));

watch(
  () => [props.preferredLocale, props.preferences.timeZone] as const,
  ([locale, zone]) => {
    draftLocale.value = normalizeLocale(locale);
    draftTimeZone.value = zone || "Asia/Shanghai";
  },
);

const dirty = computed(
  () =>
    draftLocale.value !== normalizeLocale(props.preferredLocale) ||
    draftTimeZone.value !== props.preferences.timeZone,
);

const languageOptions: ReadonlyArray<{
  code: SupportedLocale;
  title: string;
  subtitle: string;
}> = [
  { code: "zh-CN", title: "简体中文", subtitle: "Simplified Chinese (zh-CN)" },
  { code: "en-US", title: "English", subtitle: "English (en-US)" },
];

function reset(): void {
  draftLocale.value = normalizeLocale(props.preferredLocale);
  draftTimeZone.value = props.preferences.timeZone || "Asia/Shanghai";
  error.value = "";
  success.value = "";
}

async function save(): Promise<void> {
  if (busy.value) return;
  busy.value = true;
  error.value = "";
  success.value = "";
  try {
    const backendZone = resolveBackendTimeZoneId(draftTimeZone.value);
    await request("/api/auth/preferences", {
      method: "PUT",
      body: JSON.stringify({
        displayName: props.displayName || "User",
        preferredLocale: draftLocale.value,
        timeZoneId: backendZone,
      }),
    });
    const ok = await props.savePreferences({
      ...props.preferences,
      timeZone: draftTimeZone.value,
      shortcutAppIds: [...props.preferences.shortcutAppIds],
    });
    if (!ok) {
      error.value = en.value
        ? "Account locale saved, but desktop time zone sync failed."
        : "账号语言已保存，但桌面时区同步失败，请重试。";
      return;
    }
    await props.refreshLocale(draftLocale.value);
    success.value =
      draftLocale.value === "en-US"
        ? "Language and time zone updated live."
        : "语言与时区已保存并实时生效。";
  } catch (caught) {
    error.value =
      caught instanceof Error
        ? caught.message
        : en.value
          ? "Failed to save language and time zone."
          : "保存语言与时区失败，请重试。";
  } finally {
    busy.value = false;
  }
}
</script>

<template>
  <section
    id="settings-panel-locale"
    class="settings-pane"
    role="tabpanel"
    aria-labelledby="settings-tab-locale"
    data-testid="settings-panel-locale"
  >
    <header class="pane-header">
      <div>
        <h2>{{ labels.tabs.locale }}</h2>
        <p>
          {{
            en
              ? "Switch interface language and display time zone without reloading the desktop."
              : "免刷新切换桌面与系统应用语言及显示时区，并同步保存到当前账号。"
          }}
        </p>
      </div>
    </header>

    <div class="pane-body">
      <div class="field-section">
        <span class="section-label">
          <Globe :size="15" />{{ en ? "Display Language" : "界面语言" }}
        </span>
        <div class="language-grid" role="radiogroup" :aria-label="en ? 'Display Language' : '界面语言'">
          <button
            v-for="item in languageOptions"
            :key="item.code"
            type="button"
            role="radio"
            class="language-card"
            :class="{ selected: draftLocale === item.code }"
            :aria-checked="draftLocale === item.code"
            :data-testid="`locale-option-${item.code}`"
            @click="draftLocale = item.code"
          >
            <div>
              <strong>{{ item.title }}</strong>
              <small>{{ item.subtitle }}</small>
            </div>
            <Check v-if="draftLocale === item.code" :size="16" class="check-icon" />
          </button>
        </div>
      </div>

      <div class="field-section">
        <label class="section-label" for="settings-timezone-select">
          {{ en ? "Display Time Zone" : "显示时区" }}
        </label>
        <TimeZoneSelect
          v-model="draftTimeZone"
          input-id="settings-timezone-select"
          :aria-label="en ? 'Display Time Zone' : '显示时区'"
          :include-system="true"
          :show-quick-actions="true"
          :show-preview="true"
        />
        <small class="field-hint">
          {{
            en
              ? "When following browser time zone, the server stores the resolved IANA identifier."
              : "选择跟随浏览器系统时区时，服务端会同步保存解析后的标准 IANA 时区标识。"
          }}
        </small>
      </div>

      <div v-if="error" class="pane-alert error" role="alert">{{ error }}</div>
      <div v-else-if="success" class="pane-alert success" role="status">{{ success }}</div>
    </div>

    <footer class="pane-footer">
      <button type="button" class="btn secondary" :disabled="busy || !dirty" @click="reset">
        {{ labels.reset }}
      </button>
      <button
        type="button"
        class="btn primary"
        data-testid="settings-save-locale"
        :disabled="busy || !dirty"
        @click="save"
      >
        {{ labels.save }}
      </button>
    </footer>
  </section>
</template>

<style scoped>
.settings-pane {
  display: flex;
  flex-direction: column;
  flex: 1 0 auto;
  width: 100%;
  gap: 16px;
}
.pane-header h2 {
  margin: 0;
  color: var(--text-strong);
  font-size: 18px;
  font-weight: 600;
}
.pane-header p {
  margin: 4px 0 0;
  color: var(--text-muted);
  font-size: 13px;
  line-height: 1.5;
}
.pane-body {
  display: grid;
  gap: 20px;
  flex: 1;
  align-content: start;
}
.field-section {
  display: grid;
  gap: 10px;
}
.section-label {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  color: var(--text-strong);
  font-size: 13px;
  font-weight: 600;
}
.language-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
}
.language-card {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 12px 14px;
  text-align: left;
  border-radius: 6px;
  border: 1px solid var(--border-strong);
  background: var(--surface-subtle);
  color: var(--text);
  cursor: pointer;
}
.language-card:hover {
  background: var(--control-hover);
}
.language-card.selected {
  border-color: var(--accent);
  background: var(--accent-soft);
}
.language-card strong {
  display: block;
  color: var(--text-strong);
  font-size: 14px;
}
.language-card small {
  display: block;
  margin-top: 2px;
  color: var(--text-muted);
  font-size: 12px;
}
.check-icon {
  color: var(--accent-text);
  flex: none;
}
.field-hint {
  color: var(--text-muted);
  font-size: 12px;
  line-height: 1.5;
}
.pane-alert {
  padding: 10px 12px;
  border-radius: 6px;
  font-size: 13px;
}
.pane-alert.error {
  color: var(--danger);
  background: var(--danger-subtle);
  border: 1px solid var(--danger-border);
}
.pane-alert.success {
  color: var(--accent-text);
  background: var(--accent-soft);
  border: 1px solid color-mix(in srgb, var(--accent) 30%, transparent);
}
.pane-footer {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
  padding-top: 12px;
  border-top: 1px solid var(--border);
}
.btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  height: 32px;
  padding: 0 14px;
  border-radius: 4px;
  font-size: 13px;
  cursor: pointer;
  border: 1px solid var(--border-strong);
  background: var(--control);
  color: var(--text);
}
.btn.primary {
  border-color: var(--accent);
  background: var(--accent);
  color: var(--on-accent);
}
.btn.primary:hover:not(:disabled) {
  background: var(--accent-hover);
}
.btn.secondary:hover:not(:disabled) {
  background: var(--control-hover);
}
.btn:disabled {
  opacity: 0.55;
  cursor: default;
}
@media (max-width: 640px) {
  .language-grid {
    grid-template-columns: 1fr;
  }
}
</style>
