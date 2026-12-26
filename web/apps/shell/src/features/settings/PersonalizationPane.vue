<script setup lang="ts">
import { computed, ref, watch } from "vue";
import type { DesktopPreferences } from "@desktop/core";
import { wallpapers } from "../preferences/constants";
import ThemeFields from "../preferences/ThemeFields.vue";
import { getShellLabels, isEnglish } from "./i18n";
import type { SupportedLocale } from "./types";

const props = defineProps<{
  value: DesktopPreferences;
  locale: SupportedLocale;
  busy: boolean;
  error: string;
}>();

const emit = defineEmits<{
  save: [DesktopPreferences];
  reload: [];
}>();

const en = computed(() => isEnglish(props.locale));
const labels = computed(() => getShellLabels(props.locale));

const draft = ref<DesktopPreferences>({
  ...props.value,
  shortcutAppIds: [...props.value.shortcutAppIds],
});
const feedback = ref("");

watch(
  () => props.value,
  (next) => {
    draft.value = { ...next, shortcutAppIds: [...next.shortcutAppIds] };
  },
  { deep: true },
);

const dirty = computed(
  () =>
    draft.value.themeMode !== props.value.themeMode ||
    draft.value.accentColor.toLowerCase() !== props.value.accentColor.toLowerCase() ||
    draft.value.wallpaperId !== props.value.wallpaperId ||
    draft.value.backgroundColor.toLowerCase() !== props.value.backgroundColor.toLowerCase(),
);

function reset(): void {
  draft.value = { ...props.value, shortcutAppIds: [...props.value.shortcutAppIds] };
  feedback.value = "";
}

function submit(): void {
  feedback.value = "";
  emit("save", {
    ...draft.value,
    timeZone: props.value.timeZone,
    shortcutAppIds: [...props.value.shortcutAppIds],
  });
  feedback.value = en.value ? "Appearance preferences saved." : "个性化设置已保存并同步到服务器。";
}
</script>

<template>
  <section
    id="settings-panel-personalization"
    class="settings-pane"
    role="tabpanel"
    aria-labelledby="settings-tab-personalization"
    data-testid="settings-panel-personalization"
  >
    <header class="pane-header">
      <div>
        <h2>{{ labels.tabs.personalization }}</h2>
        <p>
          {{
            en
              ? "Theme mode, accent color and wallpaper are synced across browsers in real time."
              : "外观主题、强调色与桌面壁纸均实时保存到服务器并在跨浏览器间同步。"
          }}
        </p>
      </div>
    </header>

    <div class="pane-body">
      <ThemeFields v-model:mode="draft.themeMode" v-model:accent="draft.accentColor" />

      <fieldset class="wallpaper-fieldset">
        <legend>{{ en ? "Wallpaper" : "选择壁纸" }}</legend>
        <div class="wallpaper-options">
          <button
            v-for="wallpaper in wallpapers"
            :key="wallpaper.id"
            type="button"
            class="wallpaper-option"
            :class="{ selected: draft.wallpaperId === wallpaper.id }"
            :aria-pressed="draft.wallpaperId === wallpaper.id"
            @click="draft.wallpaperId = wallpaper.id"
          >
            <span class="wallpaper-preview" :style="{ background: wallpaper.background }" />
            <span>{{ wallpaper.name }}</span>
          </button>
        </div>
      </fieldset>

      <label v-if="draft.wallpaperId === 'solid'" class="color-picker-row">
        <span>{{ en ? "Background color" : "背景颜色" }}</span>
        <input v-model="draft.backgroundColor" type="color" />
      </label>

      <p class="pane-note">
        {{
          en
            ? "Desktop layout, icons and app preferences are cached in browser SQLite and mirrored to the kernel."
            : "窗口布局、桌面图标与个性化设置会自动加载到浏览器 SQLite 缓存，并在变更时实时双写到服务器。"
        }}
      </p>

      <div v-if="error" class="pane-alert error" role="alert">
        <span>{{ error }}</span>
        <button type="button" class="link-button" @click="emit('reload')">
          {{ en ? "Reload from server" : "重新加载服务端设置" }}
        </button>
      </div>
      <div v-else-if="feedback && !dirty" class="pane-alert success" role="status">
        {{ feedback }}
      </div>
    </div>

    <footer class="pane-footer">
      <button type="button" class="btn secondary" :disabled="busy || !dirty" @click="reset">
        {{ labels.reset }}
      </button>
      <button
        type="button"
        class="btn primary"
        data-testid="settings-save-personalization"
        :disabled="busy || !dirty"
        @click="submit"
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
  max-width: 560px;
  margin-inline: auto;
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
  gap: 16px;
  flex: 1;
  align-content: start;
}
.color-picker-row {
  display: inline-flex;
  align-items: center;
  gap: 12px;
  color: var(--text);
  font-size: 13px;
}
.pane-note {
  margin: 0;
  color: var(--text-muted);
  font-size: 12px;
  line-height: 1.6;
}
.pane-alert {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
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
.link-button {
  padding: 0;
  border: 0;
  background: transparent;
  color: inherit;
  text-decoration: underline;
  font-size: 12px;
  cursor: pointer;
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
</style>
