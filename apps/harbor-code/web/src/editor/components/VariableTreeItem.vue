<script setup lang="ts">
import { ChevronDown, ChevronRight, Pencil, Plus } from "lucide-vue-next";
import { computed, inject, nextTick, ref, watch } from "vue";
import type { DapVariable } from "../helpers/dapClient";

const props = defineProps<{
  variable: DapVariable;
  parentReference: number;
  depth: number;
  expandedMap: Record<number, boolean>;
  childrenMap: Record<number, DapVariable[]>;
  loadingMap: Record<number, boolean>;
  editable: boolean;
  childrenEditable?: boolean;
  ancestors?: readonly number[];
}>();
const emit = defineEmits<{
  toggle: [variable: DapVariable];
  "set-value": [
    payload: {
      variablesReference: number;
      name: string;
      value: string;
      onDone: (ok: boolean, error?: string) => void;
    },
  ];
  "add-watch": [expression: string];
}>();

const t = inject("debugTranslate", (zh: string, en: string) =>
  typeof document !== "undefined" && document.documentElement.lang.startsWith("en") ? en : zh,
);
const reference = computed(() => props.variable.variablesReference);
const cycle = computed(() => props.ancestors?.includes(reference.value));
const expanded = computed(
  () => reference.value > 0 && !cycle.value && props.expandedMap[reference.value],
);
const editing = ref(false);
const saving = ref(false);
const draft = ref("");
const error = ref("");
const input = ref<HTMLInputElement>();
const expression = computed(() => props.variable.evaluateName || props.variable.name);
const tone = computed(() => {
  const { value, type } = props.variable;
  if (/^(null|undefined|nil|none)$/iu.test(value) && !/string/iu.test(type)) return "nil";
  if (/string|char|^str$/iu.test(type) || /^["']/u.test(value)) return "string";
  if (/bool/iu.test(type) || /^(true|false)$/iu.test(value)) return "boolean";
  if (
    /^(?:u?int\d*|long|short|byte|number|float|double|decimal|bigint)$/iu.test(type) ||
    /^[+-]?(?:\d+\.?\d*|\.\d+)(?:e[+-]?\d+)?$/iu.test(value)
  )
    return "number";
  return "object";
});

function beginEdit() {
  if (!props.editable || saving.value) return;
  draft.value = props.variable.value;
  error.value = "";
  editing.value = true;
  void nextTick(() => {
    input.value?.focus();
    input.value?.select();
  });
}

watch(
  () => props.editable,
  (editable) => {
    if (!editable) editing.value = false;
  },
);

function submit() {
  if (saving.value || !props.editable) return;
  saving.value = true;
  error.value = "";
  emit("set-value", {
    variablesReference: props.parentReference,
    name: props.variable.name,
    value: draft.value,
    onDone(ok, reason) {
      saving.value = false;
      if (ok) editing.value = false;
      else {
        error.value = reason || t("修改失败", "Update failed");
        void nextTick(() => input.value?.focus());
      }
    },
  });
}
</script>

<template>
  <div class="var-row" :style="{ paddingInlineStart: depth * 15 + 6 + 'px' }">
    <button
      v-if="reference > 0 && !cycle"
      :aria-expanded="!!expanded"
      :title="expanded ? t('折叠', 'Collapse') : t('展开', 'Expand')"
      @click="emit('toggle', variable)"
    >
      <component :is="expanded ? ChevronDown : ChevronRight" :size="13" />
    </button>
    <span v-else class="spacer">{{ cycle ? "↩" : "" }}</span>
    <span class="name" :title="expression">{{ variable.name }}</span>
    <span>=</span>
    <span v-if="variable.type" class="type">{{ "{" + variable.type + "}" }}</span>
    <template v-if="editing">
      <input
        ref="input"
        v-model="draft"
        :disabled="saving"
        :aria-label="variable.name"
        @keydown.enter.stop.prevent="submit"
        @keydown.esc.stop.prevent="editing = false"
      />
      <span v-if="error" class="error" role="alert">{{ error }}</span>
    </template>
    <template v-else>
      <span class="value" :class="tone" :title="variable.value" @dblclick="beginEdit">{{
        variable.value || (reference > 0 ? "{…}" : '""')
      }}</span>
      <span v-if="loadingMap[reference]">…</span>
      <span class="actions">
        <button v-if="editable" :title="t('修改值', 'Set value')" @click="beginEdit">
          <Pencil :size="12" />
        </button>
        <button :title="t('添加到监视', 'Add to watches')" @click="emit('add-watch', expression)">
          <Plus :size="14" />
        </button>
      </span>
    </template>
  </div>
  <template v-if="expanded">
    <VariableTreeItem
      v-for="(child, index) in childrenMap[reference]"
      :key="reference + ':' + child.name + ':' + index"
      :variable="child"
      :parent-reference="reference"
      :depth="depth + 1"
      :ancestors="[...(ancestors ?? []), reference]"
      :expanded-map="expandedMap"
      :children-map="childrenMap"
      :loading-map="loadingMap"
      :editable="childrenEditable || editable"
      @toggle="emit('toggle', $event)"
      @set-value="emit('set-value', $event)"
      @add-watch="emit('add-watch', $event)"
    />
  </template>
</template>

<style scoped>
.var-row {
  display: flex;
  align-items: center;
  min-height: 24px;
  gap: 5px;
  padding-right: 6px;
  font: 12px/1.5 var(--font-mono);
  color: var(--text-muted);
  white-space: nowrap;
}
.var-row:hover,
.var-row:focus-within {
  background: var(--surface-muted);
}
button,
.spacer {
  flex: none;
  display: inline-grid;
  place-items: center;
  width: 17px;
  height: 19px;
  padding: 0;
  background: transparent;
  border: none;
  color: inherit;
  border-radius: 3px;
}
button {
  cursor: pointer;
}
button:hover {
  background: var(--accent-soft);
  color: var(--accent-text);
}
.name,
.type,
.value {
  overflow: hidden;
  text-overflow: ellipsis;
}
.name {
  color: var(--text-strong);
  max-width: 40%;
}
.type {
  max-width: 32%;
}
.value {
  white-space: pre;
  min-width: 2ch;
}
.object {
  color: var(--text);
}
.string {
  color: var(--success);
}
.number {
  color: var(--accent-text);
}
.boolean {
  color: var(--warning);
}
.nil {
  font-style: italic;
}
.actions {
  display: flex;
  gap: 2px;
  opacity: 0;
  margin-left: auto;
}
.var-row:hover .actions,
.actions:focus-within {
  opacity: 1;
}
input {
  flex: 1;
  min-width: 5ch;
  color: var(--text);
  background: var(--surface);
  font: inherit;
  border: 1px solid var(--accent);
  border-radius: 3px;
}
.error {
  color: var(--danger);
  white-space: normal;
  overflow-wrap: anywhere;
  max-width: 48%;
}
</style>
