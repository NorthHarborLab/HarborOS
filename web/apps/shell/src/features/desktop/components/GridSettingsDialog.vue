<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { Monitor } from "lucide-vue-next";
import AppIcon from "@desktop/ui/AppIcon.vue";
import FormModal from "@desktop/ui/FormModal.vue";
import { appIconStyle } from "@desktop/ui/appAppearance";
import { gridPresets, gridLimits, gridMinimum, type GridSettings } from "../gridSettings";

const props = defineProps<{
  open: boolean;
  resolution: string;
  background: string;
  value: GridSettings;
  busy: boolean;
}>();
const emit = defineEmits<{ save: [value: GridSettings]; cancel: [] }>();
const examples = [
  { icon: "CalendarDays", name: "日历" },
  { icon: "Users", name: "用户管理" },
  { icon: "Settings", name: "设置" },
];
const fields = [
  { key: "iconSize", name: "图标大小" },
  { key: "cellWidth", name: "网格宽度" },
  { key: "cellHeight", name: "网格高度" },
] as const;
const draft = ref({ ...props.value });
let initial = { ...props.value };
let spacing = { ...props.value };
const minimum = computed(() => ({
  iconSize: gridLimits.iconSize[0],
  ...gridMinimum(draft.value.iconSize),
}));
function select(grid: GridSettings) {
  spacing = { ...grid };
  draft.value = { ...grid };
}
watch(
  () => props.open,
  (open) => {
    if (open) {
      initial = { ...props.value };
      select(initial);
    }
  },
);
function matches(grid: GridSettings) {
  return fields.every(({ key }) => draft.value[key] === grid[key]);
}
function adjust(key: keyof GridSettings, event: Event) {
  if (!(event.target instanceof HTMLInputElement)) return;
  draft.value[key] = event.target.valueAsNumber;
  if (key !== "iconSize") {
    spacing = { ...draft.value };
    return;
  }
  const delta = draft.value.iconSize - spacing.iconSize;
  for (const size of ["cellWidth", "cellHeight"] as const) {
    draft.value[size] = Math.max(
      minimum.value[size],
      Math.min(gridLimits[size][1], spacing[size] + delta),
    );
  }
}
</script>
<template>
  <FormModal
    :open="open"
    title="图标和网格"
    :busy="busy"
    :maximizable="false"
    @confirm="emit('save', { ...draft })"
    @cancel="emit('cancel')"
    @reset="select(initial)"
  >
    <div v-if="open" class="grid-settings">
      <div class="screen"><Monitor :size="16" />当前屏幕 {{ resolution.replace("x", " × ") }}</div>
      <div
        class="preview"
        aria-hidden="true"
        :style="{ background, '--icon': draft.iconSize + 'px' }"
      >
        <div
          v-for="example in examples"
          :key="example.name"
          class="sample"
          :style="{ width: draft.cellWidth + 'px', height: draft.cellHeight + 'px' }"
        >
          <div class="desktop-shortcut">
            <span class="shortcut-icon" :style="appIconStyle(example.icon)">
              <AppIcon :name="example.icon" :size="Math.round(draft.iconSize / 4) * 2" />
            </span>
            {{ example.name }}
          </div>
        </div>
      </div>
      <div class="presets" role="group" aria-label="常用尺寸">
        <button
          v-for="preset in gridPresets"
          :key="preset.name"
          class="button secondary"
          type="button"
          :disabled="busy"
          :aria-pressed="matches(preset.grid)"
          @click="select(preset.grid)"
        >
          {{ preset.name }}
        </button>
      </div>
      <div class="sliders">
        <label v-for="field in fields" :key="field.key">
          {{ field.name }}
          <input
            type="range"
            :aria-label="field.name"
            :value="draft[field.key]"
            :min="minimum[field.key]"
            :max="gridLimits[field.key][1]"
            :disabled="busy"
            @input="adjust(field.key, $event)"
          />
          <span>{{ draft[field.key] }} px</span>
        </label>
      </div>
      <p>
        调整图标大小时网格会一起缩放，宽高可单独微调。<br />按屏幕分辨率分别保存并实时双写到服务器。
      </p>
    </div>
  </FormModal>
</template>
<style scoped>
.grid-settings {
  display: grid;
  gap: 14px;
}
.screen,
.preview,
.presets {
  display: flex;
  align-items: center;
  gap: 8px;
}
.screen {
  font-weight: 600;
  font-variant-numeric: tabular-nums;
}
.preview {
  justify-content: center;
  height: 184px;
  gap: 0;
  overflow: hidden;
  border-radius: 6px;
  pointer-events: none;
}
.sample {
  flex: none;
  outline: 1px dashed rgb(255 255 255 / 40%);
  outline-offset: -1px;
  color: inherit;
}
.sample .desktop-shortcut {
  width: 100%;
  min-height: 0;
  line-height: 18px;
}
.sample .shortcut-icon {
  width: var(--icon);
  height: var(--icon);
  border-radius: calc(var(--icon) * 0.22);
}
.presets button {
  flex: 1;
}
.presets [aria-pressed="true"] {
  color: var(--accent-text);
  border-color: var(--accent);
  background: var(--accent-soft);
}
.sliders {
  display: grid;
  gap: 8px;
}
.sliders label {
  display: grid;
  grid-template-columns: 64px minmax(0, 1fr) 58px;
  gap: 12px;
  align-items: center;
  min-height: 30px;
}
.sliders input {
  width: 100%;
  margin: 0;
  accent-color: var(--accent);
  cursor: pointer;
}
.sliders span {
  text-align: right;
  font-variant-numeric: tabular-nums;
}
.grid-settings p {
  margin: 0;
  color: var(--text-muted);
  font-size: 12px;
}
</style>
