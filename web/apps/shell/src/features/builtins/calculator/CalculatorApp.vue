<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { Delete } from "lucide-vue-next";
import type { StorageService } from "@desktop/contracts";
import {
  appendCalculatorInput,
  calculateExpression,
  CALCULATOR_INPUT_LIMIT,
  toggleTrailingSign,
} from "./calculator";

const STATE_KEY = "state:v1";
const HISTORY_LIMIT = 20;

interface CalculatorPersistedState {
  expression: string;
  history: string[];
  justEvaluated: boolean;
}

const props = defineProps<{ storage?: StorageService }>();
const expression = ref("0");
const history = ref<string[]>([]);
const calculator = ref<HTMLElement>();
let saveTimer: ReturnType<typeof setTimeout> | undefined;
let unsubscribe: (() => void) | undefined;

async function restoreState() {
  if (!props.storage) return;
  try {
    const entry = await props.storage.get<Partial<CalculatorPersistedState>>(STATE_KEY);
    if (!entry?.value) return;
    if (
      typeof entry.value.expression === "string" &&
      entry.value.expression.length <= CALCULATOR_INPUT_LIMIT
    ) {
      expression.value = entry.value.expression || "0";
    }
    if (Array.isArray(entry.value.history)) {
      history.value = entry.value.history
        .filter((item): item is string => typeof item === "string")
        .slice(0, HISTORY_LIMIT);
    }
    if (typeof entry.value.justEvaluated === "boolean") {
      justEvaluated.value = entry.value.justEvaluated;
    }
  } catch {
    // Keep default calculator state if persisted state cannot be read.
  }
}

function scheduleSave() {
  if (!props.storage) return;
  clearTimeout(saveTimer);
  saveTimer = setTimeout(() => {
    void props.storage
      ?.set(
        STATE_KEY,
        {
          expression: expression.value,
          history: history.value.slice(0, HISTORY_LIMIT),
          justEvaluated: justEvaluated.value,
        } satisfies CalculatorPersistedState,
        { ttlMs: null },
      )
      .catch(() => undefined);
  }, 150);
}

watch(
  () => props.storage,
  (store) => {
    unsubscribe?.();
    unsubscribe = undefined;
    if (!store) return;
    unsubscribe = store.onChange?.((event) => {
      if (event.key === "*" || event.key === STATE_KEY) {
        void restoreState();
      }
    });
    void restoreState();
  },
  { immediate: true },
);

onMounted(async () => {
  await nextTick();
  calculator.value?.focus({ preventScroll: true });
});
onBeforeUnmount(() => {
  clearTimeout(saveTimer);
  unsubscribe?.();
});
const message = ref("");
const justEvaluated = ref(false);
const displayExpression = computed(() =>
  expression.value.replaceAll("*", "×").replaceAll("/", "÷"),
);
interface CalculatorKey {
  label: string;
  value: string;
  kind?: "utility" | "operator" | "zero" | "equals";
  accessible?: string;
}
const keys: CalculatorKey[] = [
  { label: "%", value: "%", kind: "utility" },
  { label: "±", value: "sign", kind: "utility" },
  { label: "C", value: "clear", kind: "utility" },
  { label: "⌫", value: "backspace", kind: "utility", accessible: "退格" },
  { label: "7", value: "7" },
  { label: "8", value: "8" },
  { label: "9", value: "9" },
  { label: "÷", value: "/", kind: "operator" },
  { label: "4", value: "4" },
  { label: "5", value: "5" },
  { label: "6", value: "6" },
  { label: "×", value: "*", kind: "operator" },
  { label: "1", value: "1" },
  { label: "2", value: "2" },
  { label: "3", value: "3" },
  { label: "−", value: "-", kind: "operator" },
  { label: "0", value: "0", kind: "zero" },
  { label: ".", value: "." },
  { label: "=", value: "equals", kind: "equals" },
  { label: "+", value: "+", kind: "operator" },
];

function clear() {
  expression.value = "0";
  message.value = "";
  justEvaluated.value = false;
  scheduleSave();
}

function evaluate() {
  const input = expression.value;
  const result = calculateExpression(input);
  if (!result.ok) {
    message.value = result.error === "divide-by-zero" ? "无法除以零" : "表达式有误";
    return;
  }
  const formatted = `${input.replaceAll("*", "×").replaceAll("/", "÷")} = ${result.text}`;
  history.value = [formatted, ...history.value.filter((item) => item !== formatted)].slice(
    0,
    HISTORY_LIMIT,
  );
  expression.value = result.text;
  message.value = "";
  justEvaluated.value = true;
  scheduleSave();
}

function press(value: string) {
  message.value = "";
  if (value === "clear") return clear();
  if (value === "backspace") {
    expression.value = expression.value.length > 1 ? expression.value.slice(0, -1) : "0";
    justEvaluated.value = false;
    scheduleSave();
    return;
  }
  if (value === "sign") {
    expression.value = toggleTrailingSign(expression.value);
    scheduleSave();
    return;
  }
  if (value === "equals") return evaluate();
  if (justEvaluated.value && /[\d.]/.test(value)) expression.value = "0";
  justEvaluated.value = false;
  const next = appendCalculatorInput(expression.value, value);
  if (next === expression.value && expression.value.length >= CALCULATOR_INPUT_LIMIT)
    message.value = `最多输入 ${CALCULATOR_INPUT_LIMIT} 个字符`;
  expression.value = next;
  scheduleSave();
}

function onKeydown(event: KeyboardEvent) {
  if (/^\d$/.test(event.key) || ["+", "-", "*", "/", "%", "."].includes(event.key)) {
    event.preventDefault();
    press(event.key);
  } else if (event.key === "x" || event.key === "X") {
    event.preventDefault();
    press("*");
  } else if (event.key === "Enter" || event.key === "=") {
    event.preventDefault();
    press("equals");
  } else if (event.key === "Backspace") {
    event.preventDefault();
    press("backspace");
  } else if (event.key === "Escape" || event.key.toLowerCase() === "c") {
    event.preventDefault();
    press("clear");
  }
}
</script>

<template>
  <section
    ref="calculator"
    class="calculator-app"
    tabindex="0"
    aria-label="计算器，聚焦后可使用键盘"
    @keydown="onKeydown"
  >
    <div class="calculator-display" aria-live="polite">
      <span class="calculator-caption">标准计算器</span>
      <output :class="{ error: message }">{{ message || displayExpression }}</output>
    </div>
    <div class="calculator-keypad" aria-label="计算器按键">
      <button
        v-for="key in keys"
        :key="key.value"
        type="button"
        :class="[`key-${key.kind ?? 'number'}`]"
        :aria-label="key.accessible ?? key.label"
        @click="press(key.value)"
      >
        <Delete v-if="key.value === 'backspace'" :size="20" />
        <span v-else>{{ key.label }}</span>
      </button>
    </div>
    <p class="keyboard-hint">键盘：数字与运算符 · Enter 计算 · Esc 清除</p>
  </section>
</template>

<style scoped>
.calculator-app {
  box-sizing: border-box;
  display: grid;
  grid-template-rows: minmax(124px, 1fr) auto auto;
  gap: 14px;
  width: 100%;
  height: 100%;
  min-height: 0;
  padding: 18px;
  overflow: auto;
  color: var(--text);
  background: var(--surface-muted);
  outline: none;
}
.calculator-app:focus-visible {
  box-shadow: inset 0 0 0 2px var(--focus-ring);
}
.calculator-display {
  display: flex;
  flex-direction: column;
  justify-content: space-between;
  min-width: 0;
  padding: 16px 18px;
  overflow: hidden;
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-radius: 8px;
  box-shadow: var(--shadow-soft);
}
.calculator-caption,
.keyboard-hint {
  color: var(--text-muted);
  font-size: 12px;
}
output {
  overflow: hidden;
  color: var(--text-strong);
  font-variant-numeric: tabular-nums;
  font-weight: 500;
  font-size: clamp(30px, 8vh, 48px);
  line-height: 1.2;
  text-align: right;
  text-overflow: ellipsis;
  white-space: nowrap;
}
output.error {
  color: var(--danger);
  font-size: 24px;
}
.calculator-keypad {
  display: grid;
  grid-template-columns: repeat(4, minmax(50px, 1fr));
  gap: 8px;
}
.calculator-keypad button {
  min-height: 52px;
  font: inherit;
  font-variant-numeric: tabular-nums;
  font-size: 18px;
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-radius: 6px;
  box-shadow: var(--shadow-soft);
  cursor: pointer;
}
.calculator-keypad button:hover {
  background: var(--control-hover);
  border-color: var(--accent-border);
}
.calculator-keypad button:active {
  background: var(--control-active);
  transform: translateY(1px);
}
.calculator-keypad .key-utility {
  color: var(--text-muted);
  background: var(--surface-subtle);
}
.calculator-keypad .key-operator {
  color: var(--accent-text);
  background: var(--accent-subtle);
  border-color: var(--accent-border);
}
.calculator-keypad .key-equals {
  color: var(--on-accent);
  background: var(--accent);
  border-color: var(--accent);
}
.calculator-keypad .key-equals:hover {
  background: var(--accent-hover);
}
.keyboard-hint {
  margin: 0;
  text-align: center;
}
@media (max-height: 500px) {
  .calculator-app {
    grid-template-rows: 88px auto auto;
    gap: 8px;
    padding: 12px;
  }
  .calculator-keypad button {
    min-height: 40px;
  }
}
</style>
