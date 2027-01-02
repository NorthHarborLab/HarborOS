<script setup lang="ts">
import { Check, ChevronDown, Clock, X } from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, ref, useId, watch } from "vue";
import {
  formatDesktopTimeZoneOptionLabel,
  formatUtcToDesktopDateTime,
  isValidDesktopTimeZone,
  isValidIanaTimeZone,
  listSupportedDesktopTimeZones,
  listSupportedIanaTimeZones,
  resolveDesktopTimeZone,
  useDesktopTimeZone,
  type DesktopTimeZoneOption,
} from "./dateTime";

const props = withDefaults(
  defineProps<{
    modelValue?: string | null;
    includeSystem?: boolean;
    allowEmpty?: boolean;
    disabled?: boolean;
    required?: boolean;
    placeholder?: string;
    showPreview?: boolean;
    showQuickActions?: boolean;
    inputId?: string;
    ariaLabel?: string;
    testId?: string;
  }>(),
  {
    modelValue: "",
    includeSystem: false,
    allowEmpty: false,
    disabled: false,
    required: false,
    placeholder: "选择或搜索时区，如 Asia/Shanghai",
    showPreview: false,
    showQuickActions: true,
    ariaLabel: "时区",
  },
);

const emit = defineEmits<{
  "update:modelValue": [value: string];
  change: [value: string];
}>();

const rootRef = ref<HTMLElement>();
const inputRef = ref<HTMLInputElement>();
const open = ref(false);
const searchMode = ref(false);
const query = ref("");
const activeIndex = ref(0);
const previewNow = ref(new Date());
let previewTimer: ReturnType<typeof setInterval> | undefined;

const fallbackId = useId();
const effectiveId = computed(() => props.inputId || `tz-select-${fallbackId}`);
const listboxId = computed(() => `${effectiveId.value}-listbox`);

const { resolvedTimeZone: desktopResolvedZone } = useDesktopTimeZone();

const allOptions = computed<DesktopTimeZoneOption[]>(() => {
  const reference = previewNow.value;
  if (props.includeSystem) {
    const raw = listSupportedDesktopTimeZones();
    return raw.map((item) => ({
      value: item.value,
      label: formatDesktopTimeZoneOptionLabel(item.value, reference),
      shortLabel: item.value === "system" ? "系统" : item.label.split(" ")[0],
      offsetLabel: item.offsetLabel ?? (item.value === "UTC" ? "UTC+0" : undefined),
      keywords: `${item.value} ${item.label} ${item.offsetLabel ?? ""} ${
        item.value === "system" ? "system browser auto 浏览器 自动 系统" : ""
      }`.toLowerCase(),
    }));
  }
  return listSupportedIanaTimeZones(reference);
});

const optionByLower = computed(() => {
  const map = new Map<string, DesktopTimeZoneOption>();
  for (const opt of allOptions.value) {
    map.set(opt.value.toLowerCase(), opt);
  }
  return map;
});

const currentValue = computed(() => (props.modelValue ?? "").trim());

const isValidCurrent = computed(() => {
  if (!currentValue.value) return props.allowEmpty || !props.required;
  return props.includeSystem
    ? isValidDesktopTimeZone(currentValue.value)
    : isValidIanaTimeZone(currentValue.value);
});

const validationMessage = computed(() => {
  if (!currentValue.value) {
    return props.required && !props.allowEmpty ? "请选择或输入有效的时区标识" : "";
  }
  if (!isValidCurrent.value) {
    return props.includeSystem
      ? "请输入有效的时区标识（如 Asia/Shanghai、UTC 或 system）"
      : "请输入有效的 IANA 时区标识（如 Asia/Shanghai、UTC）";
  }
  return "";
});

const currentOffsetBadge = computed(() => {
  if (!currentValue.value || !isValidCurrent.value) return "";
  const matched = optionByLower.value.get(currentValue.value.toLowerCase());
  if (matched?.offsetLabel) return matched.offsetLabel;
  if (currentValue.value === "UTC") return "UTC+0";
  if (currentValue.value === "system") {
    const sys = resolveDesktopTimeZone("system");
    return optionByLower.value.get(sys.toLowerCase())?.offsetLabel ?? sys;
  }
  return "";
});

const displayText = computed({
  get: () => (searchMode.value ? query.value : currentValue.value),
  set: (value: string) => {
    query.value = value;
    searchMode.value = true;
    activeIndex.value = 0;
    const trimmed = value.trim();
    emit("update:modelValue", trimmed);
    emit("change", trimmed);
    if (!open.value && !props.disabled) {
      open.value = true;
    }
  },
});

const filteredOptions = computed(() => {
  const term = (searchMode.value ? query.value : "").trim().toLowerCase();
  if (!term) return allOptions.value.slice(0, 80);
  const terms = term.split(/\s+/).filter(Boolean);
  return allOptions.value
    .filter((item) => {
      const haystack = item.keywords ?? `${item.value} ${item.label}`.toLowerCase();
      return terms.every((t) => haystack.includes(t));
    })
    .slice(0, 80);
});

const quickChoices = computed(() => {
  const items: { label: string; value: string }[] = [];
  if (props.includeSystem) {
    items.push({ label: "跟随系统", value: "system" });
  }
  items.push({
    label: `桌面 (${desktopResolvedZone.value === "Asia/Shanghai" ? "北京时间" : desktopResolvedZone.value})`,
    value: desktopResolvedZone.value,
  });
  if (desktopResolvedZone.value !== "UTC") {
    items.push({ label: "UTC", value: "UTC" });
  }
  if (desktopResolvedZone.value !== "Asia/Shanghai") {
    items.push({ label: "Asia/Shanghai", value: "Asia/Shanghai" });
  }
  return items;
});

const previewText = computed(() => {
  if (!currentValue.value || !isValidCurrent.value) return "";
  return formatUtcToDesktopDateTime(previewNow.value, {
    timeZone: currentValue.value,
    includeZoneLabel: true,
    includeSeconds: true,
  });
});

function startPreviewTimer() {
  stopPreviewTimer();
  previewNow.value = new Date();
  if (props.showPreview) {
    previewTimer = setInterval(() => {
      previewNow.value = new Date();
    }, 1000);
  }
}

function stopPreviewTimer() {
  if (previewTimer !== undefined) {
    clearInterval(previewTimer);
    previewTimer = undefined;
  }
}

function openDropdown() {
  if (props.disabled) return;
  open.value = true;
  query.value = "";
  searchMode.value = false;
  const idx = filteredOptions.value.findIndex((item) => item.value === currentValue.value);
  activeIndex.value = idx >= 0 ? idx : 0;
}

function closeDropdown() {
  open.value = false;
  searchMode.value = false;
  query.value = "";
  normalizeCurrentValue();
}

function normalizeCurrentValue() {
  const trimmed = currentValue.value;
  if (!trimmed) return;
  const canonical = optionByLower.value.get(trimmed.toLowerCase());
  if (canonical && canonical.value !== trimmed) {
    emit("update:modelValue", canonical.value);
    emit("change", canonical.value);
  }
}

function selectOption(value: string) {
  if (props.disabled) return;
  open.value = false;
  searchMode.value = false;
  query.value = "";
  emit("update:modelValue", value);
  emit("change", value);
}

function clearValue() {
  if (props.disabled || !props.allowEmpty) return;
  emit("update:modelValue", "");
  emit("change", "");
  searchMode.value = false;
  query.value = "";
  void nextTick(() => inputRef.value?.focus({ preventScroll: true }));
}

function toggleDropdown() {
  if (props.disabled) return;
  if (open.value) {
    closeDropdown();
  } else {
    openDropdown();
    void nextTick(() => inputRef.value?.focus({ preventScroll: true }));
  }
}

function onKeydown(event: KeyboardEvent) {
  if (props.disabled) return;
  if (event.key === "ArrowDown") {
    event.preventDefault();
    if (!open.value) {
      openDropdown();
      return;
    }
    if (filteredOptions.value.length) {
      activeIndex.value = (activeIndex.value + 1) % filteredOptions.value.length;
    }
  } else if (event.key === "ArrowUp") {
    event.preventDefault();
    if (!open.value) {
      openDropdown();
      return;
    }
    if (filteredOptions.value.length) {
      activeIndex.value =
        (activeIndex.value - 1 + filteredOptions.value.length) % filteredOptions.value.length;
    }
  } else if (event.key === "Enter" && open.value) {
    const picked = filteredOptions.value[activeIndex.value];
    if (picked) {
      event.preventDefault();
      selectOption(picked.value);
    }
  } else if (event.key === "Escape" && open.value) {
    event.preventDefault();
    event.stopPropagation();
    closeDropdown();
  }
}

function onFocusOut(event: FocusEvent) {
  const nextTarget = event.relatedTarget as Node | null;
  if (nextTarget && rootRef.value?.contains(nextTarget)) return;
  if (open.value) closeDropdown();
  else normalizeCurrentValue();
}

function onDocumentPointerDown(event: PointerEvent) {
  if (!open.value) return;
  if (rootRef.value && !rootRef.value.contains(event.target as Node)) {
    closeDropdown();
  }
}

watch(
  () => props.showPreview,
  () => startPreviewTimer(),
  { immediate: true },
);

onMounted(() => {
  document.addEventListener("pointerdown", onDocumentPointerDown, true);
});

onBeforeUnmount(() => {
  stopPreviewTimer();
  document.removeEventListener("pointerdown", onDocumentPointerDown, true);
});
</script>

<template>
  <div ref="rootRef" class="mistyberry-tz-select" @focusout="onFocusOut">
    <div
      class="mistyberry-tz-control"
      :class="{
        'is-open': open,
        'is-disabled': disabled,
        'is-invalid': Boolean(validationMessage),
      }"
    >
      <Clock :size="14" class="mistyberry-tz-icon" aria-hidden="true" />
      <input
        :id="effectiveId"
        ref="inputRef"
        v-model="displayText"
        type="text"
        role="combobox"
        autocomplete="off"
        spellcheck="false"
        class="mistyberry-tz-input"
        :data-testid="testId"
        :aria-label="ariaLabel"
        :aria-expanded="open"
        :aria-controls="listboxId"
        :aria-invalid="Boolean(validationMessage) || undefined"
        :placeholder="placeholder"
        :disabled="disabled"
        :required="required"
        @focus="openDropdown"
        @keydown="onKeydown"
      />
      <span v-if="currentOffsetBadge && !open" class="mistyberry-tz-offset">{{
        currentOffsetBadge
      }}</span>
      <button
        v-if="allowEmpty && currentValue && !disabled"
        type="button"
        class="mistyberry-tz-action"
        aria-label="清除时区"
        tabindex="-1"
        @mousedown.prevent
        @click="clearValue"
      >
        <X :size="14" />
      </button>
      <button
        type="button"
        class="mistyberry-tz-action"
        :disabled="disabled"
        aria-label="展开时区列表"
        tabindex="-1"
        @mousedown.prevent
        @click="toggleDropdown"
      >
        <ChevronDown :size="14" class="mistyberry-tz-chevron" :class="{ rotated: open }" />
      </button>
    </div>

    <div v-if="open" class="mistyberry-tz-popover">
      <div v-if="showQuickActions && quickChoices.length" class="mistyberry-tz-quick">
        <button
          v-for="item in quickChoices"
          :key="item.value"
          type="button"
          class="mistyberry-tz-chip"
          :class="{ active: currentValue === item.value }"
          @mousedown.prevent
          @click="selectOption(item.value)"
        >
          {{ item.label }}
        </button>
      </div>
      <div :id="listboxId" role="listbox" class="mistyberry-tz-list">
        <button
          v-for="(option, index) in filteredOptions"
          :key="option.value"
          type="button"
          role="option"
          class="mistyberry-tz-option"
          :class="{
            'is-active': index === activeIndex,
            'is-selected': option.value === currentValue,
          }"
          :aria-selected="option.value === currentValue"
          @mouseenter="activeIndex = index"
          @mousedown.prevent
          @click="selectOption(option.value)"
        >
          <span class="mistyberry-tz-option-main">
            <span class="mistyberry-tz-option-name">{{ option.shortLabel || option.value }}</span>
            <span class="mistyberry-tz-option-id">{{ option.value }}</span>
          </span>
          <span class="mistyberry-tz-option-meta">
            <span v-if="option.offsetLabel" class="mistyberry-tz-option-offset">{{
              option.offsetLabel
            }}</span>
            <Check v-if="option.value === currentValue" :size="14" class="mistyberry-tz-check" />
          </span>
        </button>
        <p v-if="!filteredOptions.length" class="mistyberry-tz-empty">未找到匹配的时区</p>
      </div>
    </div>

    <p v-if="validationMessage" class="mistyberry-tz-error" role="alert">{{ validationMessage }}</p>
    <p v-else-if="showPreview && previewText" class="mistyberry-tz-preview">
      当前时间预览：{{ previewText }}
    </p>
  </div>
</template>

<style scoped>
.mistyberry-tz-select {
  position: relative;
  display: grid;
  gap: 4px;
  min-width: 0;
  width: 100%;
}
.mistyberry-tz-control {
  display: flex;
  align-items: center;
  gap: 6px;
  min-height: 34px;
  padding: 0 6px 0 9px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  transition:
    border-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out),
    background-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out);
}
.mistyberry-tz-control:hover:not(.is-disabled) {
  border-color: color-mix(in srgb, var(--accent) 42%, var(--border-strong));
}
.mistyberry-tz-control:focus-within:not(.is-disabled),
.mistyberry-tz-control.is-open:not(.is-disabled) {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}
.mistyberry-tz-control.is-invalid {
  border-color: var(--danger);
}
.mistyberry-tz-control.is-disabled {
  color: var(--text-muted);
  background: var(--surface-muted);
  opacity: 0.72;
  cursor: not-allowed;
}
.mistyberry-tz-icon {
  display: block;
  flex: none;
  color: var(--text-muted);
}
.mistyberry-tz-select .mistyberry-tz-control input.mistyberry-tz-input {
  flex: 1 1 auto;
  min-width: 0;
  width: 100%;
  min-height: 30px;
  padding: 0;
  color: inherit;
  background: transparent;
  border: 0;
  outline: none;
  box-shadow: none;
  font-family: var(--font-mono);
  font-size: 13px;
  line-height: 1.4;
}
.mistyberry-tz-select .mistyberry-tz-control input.mistyberry-tz-input::placeholder {
  color: var(--text-subtle);
  font-family: var(--font-sans);
}
.mistyberry-tz-select .mistyberry-tz-control input.mistyberry-tz-input:focus,
.mistyberry-tz-select .mistyberry-tz-control input.mistyberry-tz-input:focus-visible {
  border: 0;
  outline: none;
  box-shadow: none;
}
.mistyberry-tz-offset {
  flex: none;
  padding: 1px 6px;
  color: var(--text-muted);
  background: var(--surface-subtle);
  border-radius: 4px;
  font-family: var(--font-mono);
  font-size: 11px;
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
}
.mistyberry-tz-action {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex: none;
  width: 24px;
  height: 24px;
  padding: 0;
  color: var(--text-muted);
  background: transparent;
  border: 0;
  border-radius: 4px;
  cursor: pointer;
}
.mistyberry-tz-action:hover:not(:disabled) {
  color: var(--text-strong);
  background: var(--control-hover);
}
.mistyberry-tz-action:disabled {
  cursor: not-allowed;
  opacity: 0.45;
}
.mistyberry-tz-action > svg {
  display: block;
  flex: none;
}
.mistyberry-tz-chevron {
  transition: transform var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out);
}
.mistyberry-tz-chevron.rotated {
  transform: rotate(180deg);
}
.mistyberry-tz-popover {
  position: absolute;
  top: calc(100% + 4px);
  left: 0;
  right: 0;
  z-index: 60;
  display: grid;
  overflow: hidden;
  background: var(--surface-elevated);
  border: 1px solid var(--border-strong);
  border-radius: 8px;
  box-shadow: var(--shadow-soft);
}
.mistyberry-tz-quick {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  padding: 8px;
  background: var(--surface-muted);
  border-bottom: 1px solid var(--border);
}
.mistyberry-tz-chip {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-height: 24px;
  padding: 0 8px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  font-size: 12px;
  line-height: 1;
  cursor: pointer;
  white-space: nowrap;
}
.mistyberry-tz-chip:hover {
  background: var(--control-hover);
}
.mistyberry-tz-chip.active {
  color: var(--accent-text);
  background: var(--accent-soft);
  border-color: var(--accent-border);
}
.mistyberry-tz-list {
  display: grid;
  max-height: 240px;
  overflow-y: auto;
  padding: 4px;
  gap: 2px;
}
.mistyberry-tz-option {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  width: 100%;
  min-height: 32px;
  padding: 4px 8px;
  color: var(--text);
  background: transparent;
  border: 0;
  border-radius: 4px;
  font-size: 13px;
  text-align: left;
  cursor: pointer;
}
.mistyberry-tz-option.is-active {
  background: var(--control-hover);
}
.mistyberry-tz-option.is-selected {
  color: var(--accent-text);
  background: var(--accent-soft);
}
.mistyberry-tz-option-main {
  display: flex;
  align-items: baseline;
  gap: 8px;
  min-width: 0;
  overflow: hidden;
}
.mistyberry-tz-option-name {
  flex: none;
  font-weight: 500;
  white-space: nowrap;
}
.mistyberry-tz-option-id {
  overflow: hidden;
  color: var(--text-muted);
  font-family: var(--font-mono);
  font-size: 12px;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.mistyberry-tz-option-meta {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  flex: none;
}
.mistyberry-tz-option-offset {
  color: var(--text-muted);
  font-family: var(--font-mono);
  font-size: 11px;
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
}
.mistyberry-tz-check {
  display: block;
  flex: none;
  color: var(--accent);
}
.mistyberry-tz-empty {
  margin: 0;
  padding: 12px 8px;
  color: var(--text-muted);
  font-size: 12px;
  text-align: center;
}
.mistyberry-tz-error {
  margin: 0;
  color: var(--danger);
  font-size: 12px;
}
.mistyberry-tz-preview {
  margin: 0;
  color: var(--text-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
</style>
