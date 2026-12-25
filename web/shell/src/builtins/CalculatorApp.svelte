<script lang="ts">
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { desktopStorage } from "../core/storage.svelte";
  import { t } from "../i18n/messages";

  let {}: Record<string, never> = $props();

  type Entry = { expr: string; result: string };
  const keys = ["%", "C", "⌫", "÷", "7", "8", "9", "×", "4", "5", "6", "−", "1", "2", "3", "+", "±", "0", ".", "="];
  const shortcuts: Record<string, string> = {
    Enter: "=", Escape: "C", Delete: "C", Backspace: "⌫", "*": "×", "/": "÷", "-": "−", c: "C", F9: "±",
  };
  const en = $derived(harborEnv.locale === "en-US");
  let root: HTMLDivElement;
  let history = $state(desktopStorage.readJson<Entry[]>("calculator", "history", []).slice(0, 20));
  let failed = $state(false);
  let pending = Promise.resolve();
  let display = $state("0");
  let left = $state(0);
  let op = $state("");
  let phase = $state<"input" | "waiting" | "result" | "error">("input");
  let last = $state("");
  const expression = $derived(op ? `${left} ${op}` : last);

  function save(next: Entry[]) {
    history = next;
    pending = pending.then(async () => {
      try {
        await desktopStorage.writeJson("calculator", "history", next);
        failed = false;
      } catch {
        failed = true;
      }
    });
  }

  function reset(value = "0") {
    display = value;
    left = 0;
    op = last = "";
    phase = "input";
  }

  function show(value: number) {
    if (!Number.isFinite(value)) {
      reset();
      phase = "error";
      return false;
    }
    display = String(Number(value.toPrecision(15)));
    return true;
  }

  function press(key: string) {
    if (key === "C") return reset();
    if (phase === "error") reset();
    if (/^[0-9.]$/.test(key)) {
      if (phase !== "input" || display.includes("e")) display = "0";
      phase = "input";
      last = "";
      if (key === ".") {
        if (!display.includes(".")) display += ".";
      } else if (display.replace(/\D/g, "").length < 15) {
        display = display.replace(/^(-?)0$/, "$1") + key;
      }
      return;
    }
    if (key === "⌫") {
      if (phase === "input" && !display.includes("e")) {
        display = display.slice(0, -1).replace(/^-?$/, "0");
      }
      return;
    }
    if (key === "±" || key === "%") {
      last = "";
      if (phase === "waiting") display = "0";
      phase = "input";
      if (key === "±") display = display.startsWith("-") ? display.slice(1) : "-" + display;
      else show(Number(display) / 100 * (op === "+" || op === "−" ? left : 1));
      return;
    }

    // Standard calculator mode evaluates each pending operation from left to right.
    if (op && (phase !== "waiting" || key === "=")) {
      const right = Number(display);
      const expr = `${left} ${op} ${display}`;
      const result = op === "+" ? left + right : op === "−" ? left - right :
        op === "×" ? left * right : left / right;
      if (!show(result)) return;
      last = expr + " =";
      save([{ expr, result: display }, ...history].slice(0, 20));
    }
    left = Number(display);
    op = key === "=" ? "" : key;
    phase = op ? "waiting" : "result";
  }

  function keyboard(event: KeyboardEvent) {
    const frame = root.closest(".window-frame");
    if (frame && !frame.matches(".focused:not(.minimized)")) return;
    if (document.querySelector(".lock-overlay")) return;
    if (event.defaultPrevented || event.isComposing || event.altKey || event.ctrlKey || event.metaKey) return;
    if (event.target instanceof HTMLElement && event.target.closest("input, textarea, select, [contenteditable], [role=dialog]")) return;
    const key = shortcuts[event.key] ?? event.key;
    if (keys.includes(key)) {
      event.preventDefault();
      press(key);
    }
  }
</script>

<svelte:window onkeydown={keyboard} />

<div class="calculator tabular-nums" bind:this={root}>
  <section>
    <small>{expression}</small>
    <output class={{ compact: display.length > 10 || phase === "error" }}>
      {phase === "error" ? (en ? "Invalid operation" : "无法计算") : display}
    </output>
    <div class="keys">
      {#each keys as key}
        <button class={{ number: /^[0-9.±]$/.test(key), equals: key === "=" }}
          aria-label={key === "⌫" ? (en ? "Backspace" : "退格") : key}
          onclick={() => press(key)}>{key}</button>
      {/each}
    </div>
  </section>
  <aside>
    <header>
      <strong>{t("calc.history")}</strong>
      <button disabled={!history.length} onclick={() => save([])}>{t("calc.clearHistory")}</button>
    </header>
    {#if failed}
      <button onclick={() => save(history)}>{en ? "Sync failed · Retry" : "同步失败 · 重试"}</button>
    {/if}
    {#each history as entry}
      <button class="entry" onclick={() => { reset(entry.result); phase = "result"; }}>
        <small>{entry.expr} =</small>
        <strong>{entry.result}</strong>
      </button>
    {:else}
      <p>{t("calc.emptyHistory")}</p>
    {/each}
  </aside>
</div>

<style>
  .calculator { height: 100%; display: flex; flex-wrap: wrap; align-content: stretch; overflow: auto; background: var(--canvas); }
  section { flex: 3 1 254px; min-width: 0; display: flex; flex-direction: column; padding: 10px; text-align: right; }
  small, p { display: block; color: var(--text-muted); overflow-wrap: anywhere; }
  small { min-height: 20px; }
  output { font-size: 36px; line-height: 1.2; font-weight: 600; color: var(--text-strong); overflow-wrap: anywhere; margin: 4px 0 14px; }
  output.compact { font-size: 20px; }
  .keys { flex: 1; display: grid; grid-template-columns: repeat(4, 1fr); grid-template-rows: repeat(5, minmax(34px, 1fr)); gap: 4px; }
  button { font: inherit; color: var(--text); background: var(--surface-muted); border: 1px solid var(--border); border-radius: 5px; cursor: pointer; padding: 5px 8px; }
  .keys button { font-size: 18px; }
  .number { background: var(--surface-elevated); font-weight: 600; }
  button:hover:not(:disabled) { background: var(--control-hover); }
  .keys .equals, .keys .equals:hover { background: var(--accent); color: var(--on-accent); }
  button:active { opacity: .75; }
  aside { flex: 2 1 164px; min-width: 0; background: var(--surface); overflow: auto; min-height: 92px; contain: size; padding: 0 10px; }
  header { position: sticky; top: 0; background: var(--surface); display: flex; align-items: center; justify-content: space-between; height: 42px; }
  .entry { width: 100%; text-align: right; overflow-wrap: anywhere; background: transparent; border: none; padding: 10px; }
  .entry strong { font-size: 17px; }
</style>
