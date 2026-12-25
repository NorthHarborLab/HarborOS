<script setup lang="ts">
import type { DesktopPreferences } from "@desktop/core";
const mode = defineModel<DesktopPreferences["themeMode"]>("mode", { required: true });
const accent = defineModel<string>("accent", { required: true });
const modes = [
  { value: "light", label: "浅色" },
  { value: "dark", label: "暗色" },
  { value: "system", label: "跟随系统" },
] as const;
const colors = [
  { value: "#0067c0", label: "Windows 蓝" },
  { value: "#7c3aed", label: "紫罗兰" },
  { value: "#0f766e", label: "松石绿" },
  { value: "#be185d", label: "玫瑰红" },
  { value: "#c2410c", label: "落日橙" },
  { value: "#475569", label: "石墨灰" },
];
function isSelected(value: string) {
  const current = accent.value.toLowerCase();
  return current === value || (value === "#0067c0" && current === "#2674df");
}
</script>

<template>
  <fieldset class="theme-fieldset">
    <legend>外观模式</legend>
    <div class="mode-options">
      <label v-for="item in modes" :key="item.value" class="mode-option">
        <input v-model="mode" type="radio" name="theme-mode" :value="item.value" />
        <span>{{ item.label }}</span>
      </label>
    </div>
  </fieldset>
  <fieldset class="theme-fieldset">
    <legend>主题色</legend>
    <div class="accent-options">
      <button
        v-for="color in colors"
        :key="color.value"
        type="button"
        class="accent-option"
        :aria-label="color.label"
        :aria-pressed="isSelected(color.value)"
        :style="{ '--swatch': color.value }"
        @click="accent = color.value"
      >
        <span aria-hidden="true" />
      </button>
      <label class="custom-accent"
        >自定义<input v-model="accent" type="color" aria-label="自定义主题色"
      /></label>
    </div>
    <p class="theme-hint">用于按钮、选中状态与焦点提示，保存后同步到已打开的应用。</p>
  </fieldset>
</template>

<style scoped>
.theme-fieldset {
  border: 0;
  margin: 0 0 20px;
  padding: 0;
  min-width: 0;
}
legend {
  margin-bottom: 10px;
  color: var(--text);
  font-size: 12px;
  font-weight: 600;
}
.mode-options,
.accent-options {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 10px;
}
.mode-option {
  display: flex;
  align-items: center;
  gap: 7px;
  padding: 10px 14px;
  border: 1px solid var(--border);
  border-radius: 4px;
  background: var(--surface-muted);
  cursor: pointer;
  font-size: 12px;
}
.mode-option:has(input:checked) {
  border-color: var(--accent);
  background: var(--accent-soft);
}
.mode-option input {
  accent-color: var(--accent);
  margin: 0;
}
.accent-option {
  display: grid;
  place-items: center;
  width: 36px;
  height: 36px;
  padding: 4px;
  border: 2px solid transparent;
  background: transparent;
  border-radius: 6px;
}
.accent-option span {
  width: 24px;
  height: 24px;
  border-radius: 4px;
  background: var(--swatch);
}
.accent-option[aria-pressed="true"] {
  border-color: var(--text);
}
.accent-option:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}
.custom-accent {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-left: 6px;
  font-size: 12px;
}
.custom-accent input {
  width: 38px;
  height: 30px;
  padding: 2px;
  background: var(--surface);
  border: 1px solid var(--border);
  border-radius: 4px;
}
.theme-hint {
  color: var(--text-muted);
  font-size: 12px;
  margin: 10px 0 0;
}
</style>
