<script lang="ts">
  import { generateSafeId } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { ChevronLeft, ChevronRight, Trash2 } from "@lucide/svelte";
  import { desktopStorage } from "../core/storage.svelte";
  import { t } from "../i18n/messages";

  let {}: Record<string, never> = $props();
  type AgendaItem = { id: string; text: string; done: boolean };
  type Events = Record<string, AgendaItem[]>;
  const en = $derived(harborEnv.locale === "en-US");
  let now = $state(Date.now());
  $effect(() => {
    const timer = setInterval(() => now = Date.now(), 30000);
    return () => clearInterval(timer);
  });

  // Use UTC as a civil-date coordinate so DST cannot shift a day in the grid.
  const today = $derived.by(() => {
    const zone = harborEnv.timeZoneId;
    const parts = new Intl.DateTimeFormat(harborEnv.locale, {
      timeZone: zone === "system" ? undefined : zone,
      year: "numeric", month: "numeric", day: "numeric", numberingSystem: "latn", calendar: "gregory",
    }).formatToParts(now);
    const part = (name: string) => Number(parts.find(p => p.type === name)?.value);
    return Date.UTC(part("year"), part("month") - 1, part("day"));
  });
  let chosen = $state<number | null>(null);
  const selected = $derived(new Date(chosen ?? today));
  const year = $derived(selected.getUTCFullYear());
  const month = $derived(selected.getUTCMonth());
  const first = $derived(new Date(Date.UTC(year, month, 1)).getUTCDay());
  const days = $derived(Array.from({ length: 42 }, (_, i) => new Date(Date.UTC(year, month, 1 - first + i))));
  const monthTitle = $derived(new Intl.DateTimeFormat(harborEnv.locale, {
    year: "numeric", month: "long", timeZone: "UTC",
  }).format(selected));
  const weekday = $derived(new Intl.DateTimeFormat(harborEnv.locale, { weekday: "short", timeZone: "UTC" }));
  const dateLabel = $derived(new Intl.DateTimeFormat(harborEnv.locale, { dateStyle: "long", timeZone: "UTC" }));
  const key = (date: Date) => date.toISOString().slice(0, 10);
  const dayKey = $derived(key(selected));
  let events = $state(desktopStorage.readJson<Events>("calendar", "events", {}));
  const items = $derived(events[dayKey] ?? []);
  let draft = $state("");
  let saving = $state(false);
  let failed = $state(false);

  function move(offset: number) {
    const end = new Date(Date.UTC(year, month + offset + 1, 0)).getUTCDate();
    chosen = Date.UTC(year, month + offset, Math.min(end, selected.getUTCDate()));
  }

  async function save(next: AgendaItem[]) {
    if (saving) return;
    saving = true;
    if (next.length) events[dayKey] = next;
    else delete events[dayKey];
    try {
      await desktopStorage.writeJson("calendar", "events", events);
      failed = false;
    } catch {
      failed = true;
    } finally {
      saving = false;
    }
  }

  function add(event: SubmitEvent) {
    event.preventDefault();
    if (!draft.trim() || saving) return;
    void save([...items, { id: generateSafeId(), text: draft.trim(), done: false }]);
    draft = "";
  }
</script>

<div class="calendar tabular-nums">
  <section>
    <header>
      <h2>{monthTitle}</h2>
      <button class="button" onclick={() => move(-1)} aria-label={en ? "Previous month" : "上个月"}><ChevronLeft size={16} /></button>
      <button class="button" onclick={() => chosen = null}>{t("cal.today")}</button>
      <button class="button" onclick={() => move(1)} aria-label={en ? "Next month" : "下个月"}><ChevronRight size={16} /></button>
    </header>
    <div class="grid">
      {#each days.slice(0, 7) as day}<span>{weekday.format(day)}</span>{/each}
      {#each days as day (key(day))}
        <button class={{ other: day.getUTCMonth() !== month, today: day.getTime() === today,
          marked: !!events[key(day)]?.length }} aria-label={dateLabel.format(day)}
          aria-pressed={key(day) === dayKey} onclick={() => chosen = day.getTime()}>
          {day.getUTCDate()}
        </button>
      {/each}
    </div>
  </section>
  <aside>
    <header><h2>{dateLabel.format(selected)}</h2></header>
    <form onsubmit={add}>
      <input class="input" aria-label={t("cal.addEvent")} placeholder={t("cal.eventPlaceholder")} bind:value={draft} />
      <button class="button primary" disabled={saving || !draft.trim()}>{t("cal.addEvent")}</button>
    </form>
    {#if failed}
      <button class="button" disabled={saving} onclick={() => save(items)}>{en ? "Sync failed · Retry" : "同步失败 · 重试"}</button>
    {/if}
    {#each items as item (item.id)}
      <div class="item">
        <label class={{ done: item.done }}>
          <input type="checkbox" checked={item.done} disabled={saving}
            onchange={() => save(items.map(i => i.id === item.id ? { ...i, done: !i.done } : i))} />
          {item.text}
        </label>
        <button class="button" disabled={saving} aria-label={t("common.delete")}
          onclick={() => save(items.filter(i => i.id !== item.id))}><Trash2 size={14} /></button>
      </div>
    {:else}
      <p>{t("cal.noEvents")}</p>
    {/each}
  </aside>
</div>

<style>
  .calendar { height: 100%; display: flex; flex-wrap: wrap; overflow: auto; }
  section { flex: 3 1 310px; padding: 0 12px 12px; display: flex; flex-direction: column; }
  aside { flex: 2 1 232px; background: var(--surface-muted); padding: 0 12px 12px; overflow: auto; max-height: 100%; }
  header, form, .item, label { display: flex; align-items: center; gap: 6px; }
  header { height: 44px; }
  h2 { flex: 1; font-size: 15px; color: var(--text-strong); margin: 0; }
  .grid { flex: 1; display: grid; grid-template-columns: repeat(7, 1fr); grid-template-rows: 32px repeat(6, minmax(32px, 1fr)); gap: 3px; }
  span { text-align: center; align-self: center; }
  span, p, .grid .other, .done { color: var(--text-muted); }
  .grid button { position: relative; font: inherit; color: var(--text); background: transparent; border: 1px solid transparent; border-radius: 6px; cursor: pointer; }
  .grid button:hover { background: var(--control-hover); }
  .grid .today { border-color: var(--accent); font-weight: 700; }
  .grid button[aria-pressed=true] { background: var(--accent); color: var(--on-accent); }
  .marked::after { content: ""; position: absolute; bottom: 3px; left: calc(50% - 2px); width: 4px; height: 4px; border-radius: 50%; background: currentColor; }
  form { margin-bottom: 10px; }
  .input, label { min-width: 0; flex: 1; overflow-wrap: anywhere; }
  .item { padding: 8px 0; border-bottom: 1px solid var(--border); }
  input[type=checkbox] { flex: none; accent-color: var(--accent); }
  .done { text-decoration: line-through; }
</style>
