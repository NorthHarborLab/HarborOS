<script lang="ts">
  import { Delete, History } from "@lucide/svelte";
  import { createReactiveTranslator } from "@harbor/app-sdk/svelte";
  import { desktopStorage } from "../core/storage.svelte";
  import { t } from "../i18n/messages";
  import { appendCalculatorInput, calculateExpression, CALCULATOR_INPUT_LIMIT, toggleTrailingSign } from "./helpers/calculator";

  const label = createReactiveTranslator({
    "zh-CN": {
      title: "标准计算器", back: "退格", sign: "切换正负号", clear: "清除",
      hint: "键盘：数字与运算符 · Enter 计算 · Esc 清除",
      "divide-by-zero": "无法除以零", "invalid-expression": "表达式有误", limit: "最多输入 {n} 个字符",
    },
    "en-US": {
      title: "Standard calculator", back: "Backspace", sign: "Change sign", clear: "Clear",
      hint: "Numbers and operators · Enter to calculate · Esc to clear",
      "divide-by-zero": "Cannot divide by zero", "invalid-expression": "Invalid expression", limit: "Limit of {n} characters",
    },
  });
  const keys = ["%", "±", "C", "⌫", "7", "8", "9", "/", "4", "5", "6", "*", "1", "2", "3", "-", "0", ".", "=", "+"];
  const shortcuts: Record<string, string> = {
    Enter: "=", Escape: "C", Delete: "C", Backspace: "⌫", c: "C", F9: "±", x: "*", X: "*",
  };
  const symbols = (value: string) => value.replaceAll("*", "×").replaceAll("/", "÷");
  type State = { expression: string; history: string[]; justEvaluated: boolean };
  const saved = $derived(desktopStorage.readJson<Partial<State>>("calculator", "state:v1", {}));
  const expression = $derived(typeof saved?.expression === "string" && saved.expression.length <= CALCULATOR_INPUT_LIMIT
    ? saved.expression || "0" : "0");
  const history = $derived(Array.isArray(saved?.history)
    ? saved.history.filter(item => typeof item === "string").slice(0, 20) : []);
  let expanded = $state(false);
  let error = $state("");
  let root: HTMLDivElement;

  $effect(() => desktopStorage.subscribe((app, key) => {
    if (app === "*" || (app === "calculator" && (key === "*" || key === "state:v1"))) error = "";
  }));

  function save(value: string, evaluated = false, entries = history) {
    if (value.length > CALCULATOR_INPUT_LIMIT) {
      error = "limit";
      return;
    }
    error = "";
    void desktopStorage.writeJson("calculator", "state:v1", {
      expression: value || "0", history: entries, justEvaluated: evaluated,
    } satisfies State);
  }

  function press(key: string) {
    if (key === "C") return save("0");
    if (key === "⌫") return save(expression.slice(0, -1));
    if (key === "±") return save(toggleTrailingSign(expression), saved?.justEvaluated);
    if (key === "=") {
      const result = calculateExpression(expression);
      if (!result.ok) {
        error = result.error;
        return;
      }
      const entry = symbols(expression) + " = " + result.text;
      return save(result.text, true, [entry, ...history.filter(item => item !== entry)].slice(0, 20));
    }
    const input = saved?.justEvaluated && /[\d.]/.test(key) ? "0" : expression;
    if (input.length >= CALCULATOR_INPUT_LIMIT) {
      error = "limit";
      return;
    }
    save(appendCalculatorInput(input, key));
  }

  function keyboard(event: KeyboardEvent) {
    const frame = root.closest(".window-frame");
    if (frame && !frame.matches(".focused:not(.minimized)")) return;
    if (document.querySelector(".lock-overlay")) return;
    if (event.defaultPrevented || event.isComposing || event.altKey || event.ctrlKey || event.metaKey) return;
    if (event.target instanceof HTMLElement && event.target.closest("input, textarea, select, [contenteditable], [role=dialog]")) return;
    if (event.key === "Enter" && event.target instanceof HTMLElement && event.target.closest(".history-controls")) return;
    const key = shortcuts[event.key] ?? event.key;
    if (keys.includes(key)) {
      event.preventDefault();
      press(key);
    }
  }
</script>

<svelte:window onkeydown={keyboard} />
<div class="calculator-app" bind:this={root}>
  <div class="calculator-display">
    <header class="history-controls">
      <span class="calculator-caption">{label("title")}</span>
      <button aria-expanded={expanded} onclick={() => expanded = !expanded}>
        <History size={16} />{t("calc.history")}
      </button>
    </header>
    <output class={[{ error, long: expression.length > 10 }]}>
      {error ? label(error, { n: CALCULATOR_INPUT_LIMIT }) : symbols(expression)}
    </output>
  </div>
  {#if expanded}
    <aside class="history-controls">
      <header>
        <strong>{t("calc.history")}</strong>
        <button disabled={!history.length} onclick={() => save(expression, saved?.justEvaluated, [])}>{t("calc.clearHistory")}</button>
      </header>
      {#each history as entry}
        <button class="entry" onclick={() => { save(entry.split(" = ").at(-1) ?? "0", true); expanded = false; }}>{entry}</button>
      {:else}
        <p>{t("calc.emptyHistory")}</p>
      {/each}
    </aside>
  {:else}
    <div class="calculator-keypad">
      {#each keys as key, i}
        <button class={[{ "key-utility": i < 4, "key-operator": i > 3 && i % 4 === 3, "key-equals": key === "=" }]}
          aria-label={key === "⌫" ? label("back") : key === "±" ? label("sign") : key === "C" ? label("clear") : symbols(key)}
          onclick={() => press(key)}>
          {#if key === "⌫"}<Delete size={20} />{:else}{key === "-" ? "−" : symbols(key)}{/if}
        </button>
      {/each}
    </div>
  {/if}
  <p class="keyboard-hint">{label("hint")}</p>
</div>

<style>
  header, .history-controls button { display: flex; align-items: center; gap: 6px; }
  header { justify-content: space-between; }
  button { color: inherit; }
  .history-controls button { border: none; background: transparent; padding: 6px; border-radius: 4px; cursor: pointer; }
  .history-controls button:hover { background: var(--control-hover); }
  aside { height: 292px; overflow: auto; font-size: 13px; }
  aside header { position: sticky; top: 0; background: var(--surface-muted); }
  .entry { width: 100%; justify-content: end; overflow-wrap: anywhere; }
  output.long { font-size: 23px; white-space: normal; overflow-wrap: anywhere; overflow: auto; }
.calculator-app {
  box-sizing: border-box;
  display: grid;
  grid-template-rows: minmax(112px, 1fr) auto auto;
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
  color: var(--accent);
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
