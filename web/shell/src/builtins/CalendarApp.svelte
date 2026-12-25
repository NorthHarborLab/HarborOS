<script lang="ts">
  import { generateSafeId } from "@harbor/app-sdk";
  import { createReactiveTranslator, harborEnv } from "@harbor/app-sdk/svelte";
  import { CalendarDays, ChevronLeft, ChevronRight, Pencil, Plus, Trash2, Triangle } from "@lucide/svelte";
  import { desktopStorage } from "../core/storage.svelte";
  import { t } from "../i18n/messages";
  import { desktopTime, readMemos, type Schedule } from "./helpers/agenda";

  let { compact = false, onselectdate, onopenmemo }: {
    compact?: boolean;
    onselectdate?: (key: string) => void;
    onopenmemo?: (id: string) => void;
  } = $props();
  const label = createReactiveTranslator({
    "zh-CN": {
      day: "选择月份", month: "选择年份", year: "年份范围", prevday: "上个月", nextday: "下个月",
      prevmonth: "上一年", nextmonth: "下一年", prevyear: "前 12 年", nextyear: "后 12 年",
      selected: "已选择", marked: "有日程或备忘提醒", add: "添加日程", title: "日程标题", time: "日程时间",
      notes: "备注（可选）", save: "保存日程", allDay: "全天", edit: "编辑日程", remove: "删除日程",
      empty: "无日程或提醒", failed: "无法更新日程", required: "请输入日程标题", reminders: "当天备忘提醒",
    },
    "en-US": {
      day: "Choose month", month: "Choose year", year: "Year range", prevday: "Previous month", nextday: "Next month",
      prevmonth: "Previous year", nextmonth: "Next year", prevyear: "Previous 12 years", nextyear: "Next 12 years",
      selected: "Selected", marked: "Schedule or reminder", add: "Add schedule", title: "Schedule title", time: "Schedule time",
      notes: "Notes (optional)", save: "Save schedule", allDay: "All day", edit: "Edit schedule", remove: "Delete schedule",
      empty: "No schedules or reminders", failed: "Could not update schedule", required: "Enter a schedule title", reminders: "Memo reminders",
    },
  });

  let now = $state(Date.now());
  $effect(() => {
    const timer = setInterval(() => now = Date.now(), 30000);
    return () => clearInterval(timer);
  });
  const clock = $derived(desktopTime(harborEnv.timeZoneId));
  const today = $derived(clock.local(now).slice(0, 10));
  const persisted = $derived(compact ? undefined : desktopStorage.readJson<{ selectedDate?: string }>("calendar", "view:v1", {})?.selectedDate);
  let localSelection = $state("");
  const selected = $derived((compact ? localSelection : persisted && /^\d{4}-\d\d-\d\d$/.test(persisted)
    && Number.isFinite(Date.parse(persisted)) ? persisted : "") || today);
  let year = $derived(Number(selected.slice(0, 4)));
  let month = $derived(Number(selected.slice(5, 7)) - 1);
  let level = $state<"day" | "month" | "year">("day");
  let page = $derived(Math.floor(year / 12) * 12);
  const dateFormat = (options: Intl.DateTimeFormatOptions) =>
    new Intl.DateTimeFormat(harborEnv.locale, { ...options, timeZone: "UTC" });
  const full = $derived(dateFormat({ dateStyle: "full" }));
  const weekday = $derived(dateFormat({ weekday: harborEnv.locale === "zh-CN" ? "narrow" : "short" }));
  const monthName = $derived(dateFormat({ month: "short" }));
  const title = $derived(level === "year" ? page + " – " + (page + 11) :
    dateFormat({ year: "numeric", month: level === "day" ? "long" : undefined }).format(Date.UTC(year, month)));
  const byMonth = $derived(level === "month");
  const options = $derived(Array.from({ length: 12 }, (_, i) => byMonth ? i : page + i));
  const lunar = new Intl.DateTimeFormat("zh-CN-u-ca-chinese", { month: "long", day: "numeric", timeZone: "UTC" });
  function dayLabel(date: Date) {
    if (!compact || harborEnv.locale !== "zh-CN") return "";
    if (date.getUTCMonth() === 11 && date.getUTCDate() === 25) return "圣诞节";
    const parts = lunar.formatToParts(date);
    const day = Number(parts.find(p => p.type === "day")?.value);
    if (day === 1) return parts.find(p => p.type === "month")?.value ?? "";
    if (day === 10 || day === 20 || day === 30) return ["初十", "二十", "三十"][day / 10 - 1];
    return "初十廿"[Math.floor(day / 10)] + "一二三四五六七八九"[day % 10 - 1];
  }
  const days = $derived.by(() => {
    const first = (new Date(Date.UTC(year, month)).getUTCDay() + 6) % 7;
    return Array.from({ length: 42 }, (_, i) => {
      const date = new Date(Date.UTC(year, month, 1 + i - first));
      return { date, subtitle: dayLabel(date), key: date.toISOString().slice(0, 10) };
    });
  });
  const schedules = $derived(desktopStorage.listByPrefix<Schedule>("calendar", "schedule:")
    .filter(({ value, key }) => value?.id && key === "schedule:" + value.id && typeof value.title === "string")
    .map(row => row.value));
  const reminders = $derived(readMemos().flatMap(m => !m.completed && m.reminderAt
    ? [{ ...m, local: clock.local(Date.parse(m.reminderAt)) }] : []));
  const marked = $derived(new Set([...schedules.map(s => s.date), ...reminders.map(m => m.local.slice(0, 10))]));
  const items = $derived(schedules.filter(s => s.date === selected)
    .sort((a, b) => String(a.time ?? "").localeCompare(b.time ?? "")));
  const memos = $derived(reminders.filter(m => m.local.startsWith(selected)).sort((a, b) => a.local.localeCompare(b.local)));
  let expandedMemo = $state("");
  let draft = $state<Schedule>();
  let error = $state("");

  function move(delta: number) {
    if (level === "year") page += delta * 12;
    else if (level === "month") year += delta;
    else {
      const next = new Date(Date.UTC(year, month + delta));
      year = next.getUTCFullYear();
      month = next.getUTCMonth();
    }
  }

  function choose(key: string) {
    if (key !== selected) draft = undefined;
    error = "";
    level = "day";
    year = Number(key.slice(0, 4));
    month = Number(key.slice(5, 7)) - 1;
    if (compact) localSelection = key;
    else void desktopStorage.writeJson("calendar", "view:v1", { selectedDate: key });
    onselectdate?.(key);
  }

  export function goToday() {
    now = Date.now();
    choose(today);
  }

  function edit(item?: Schedule) {
    error = "";
    draft = item ? { ...item } : {
      id: generateSafeId(), date: selected, title: "", time: "", notes: "", createdAt: "", updatedAt: "",
    };
  }

  async function update(item: Schedule, remove = false) {
    const stamp = new Date().toISOString();
    const title = item.title.trim();
    if (!remove && !title) {
      error = "required";
      return;
    }
    error = "";
    try {
      await desktopStorage.writeJson("calendar", "schedule:" + item.id, remove ? null : {
        ...item, title, notes: item.notes?.trim(), time: item.time || null,
        createdAt: item.createdAt || stamp, updatedAt: stamp,
      });
      if (draft?.id === item.id) draft = undefined;
    } catch {
      error = "failed";
    }
  }
</script>

<section class={["calendar-app", { compact, flyout: compact }]}>
  <header class="calendar-toolbar">
    <div class="calendar-heading">
      <h2><button class="picker-title" disabled={level === "year"} aria-label={label(level) + " " + title}
        onclick={() => { page = Math.floor(year / 12) * 12; level = level === "day" ? "month" : "year"; }}>
        {title}
      </button></h2>
    </div>
    <div class="calendar-actions">
      <button aria-label={label("prev" + level)} onclick={() => move(-1)}>
        {#if compact}<Triangle size={10} fill="currentColor" />{:else}<ChevronLeft size={18} />{/if}
      </button>
      {#if !compact}<button class="today-button" onclick={goToday}>{t("cal.today")}</button>{/if}
      <button aria-label={label("next" + level)} onclick={() => move(1)}>
        {#if compact}<span class="next-arrow"><Triangle size={10} fill="currentColor" /></span>{:else}<ChevronRight size={18} />{/if}
      </button>
    </div>
  </header>
  <div class="calendar-content">
    {#if level === "day"}
      <div class="calendar-grid" role="group" aria-label={title}>
        {#each days.slice(0, 7) as day}<span class="weekday">{weekday.format(day.date)}</span>{/each}
        {#each days as {date, key, subtitle}, index (key)}
          <button class={["day", { outside: date.getUTCMonth() !== month, today: today === key,
            selected: selected === key, weekend: !compact && index % 7 > 4 }]}
            aria-label={full.format(date) + (marked.has(key) ? " · " + label("marked") : "")}
            aria-pressed={selected === key} onclick={() => choose(key)}>
            <span>{date.getUTCDate()}</span>
            {#if subtitle}<small>{subtitle}</small>{/if}
            {#if marked.has(key)}<i class="reminder-dot" aria-hidden="true"></i>{/if}
          </button>
        {/each}
      </div>
    {:else}
      <div class="picker-grid">
        {#each options as value}
          <button class={[{ current: byMonth ? today.startsWith(year + "-" + String(value + 1).padStart(2, "0")) : value === Number(today.slice(0, 4)),
            selected: value === (byMonth ? month : year) }]}
            onclick={() => {
              if (byMonth) { month = value; level = "day"; }
              else { year = value; level = "month"; }
            }}>
            {byMonth ? monthName.format(Date.UTC(year, value)) : value}
          </button>
        {/each}
      </div>
    {/if}
    {#if !compact || items.length || memos.length}
      <aside class="date-detail" aria-live="polite">
        {#if !compact}
          <div class="date-detail-heading">
            <CalendarDays size={22} />
            <div class="date-summary"><span>{label("selected")}</span><strong>{full.format(Date.parse(selected))}</strong></div>
            {#if draft?.date !== selected}<button class="schedule-add-button" onclick={() => edit()}><Plus size={14} />{label("add")}</button>{/if}
          </div>
          {#if draft && draft.date === selected}
            <form class="schedule-form" onsubmit={e => { e.preventDefault(); if (draft) void update(draft); }}>
              <div class="schedule-form-row">
                <input maxlength="100" placeholder={label("title")} aria-label={label("title")} bind:value={draft.title} {@attach node => node.focus()} />
                <input type="time" aria-label={label("time")} bind:value={draft.time} />
              </div>
              <input maxlength="1000" placeholder={label("notes")} aria-label={label("notes")} bind:value={draft.notes} />
              <div class="schedule-form-actions">
                <button type="button" class="schedule-btn" onclick={() => { draft = undefined; error = ""; }}>{t("common.cancel")}</button>
                <button class="schedule-btn primary">{label("save")}</button>
              </div>
            </form>
          {/if}
          {#if error}<p role="alert" class="schedule-error">{label(error)}</p>{/if}
        {/if}
        {#if items.length}
          <div class="agenda">
            {#each items as item (item.id)}
              <div class="schedule-item">
                <time>{item.time || label("allDay")}</time>
                <div class="schedule-item-copy"><strong>{item.title}</strong>{#if item.notes}<small>{item.notes}</small>{/if}</div>
                {#if !compact}
                  <div class="schedule-item-actions">
                    <button class="icon-action" aria-label={label("edit")} onclick={() => edit(item)}><Pencil size={13} /></button>
                    <button class="icon-action danger" aria-label={label("remove")} onclick={() => update(item, true)}><Trash2 size={13} /></button>
                  </div>
                {/if}
              </div>
            {/each}
          </div>
        {/if}
        {#if memos.length}
          <div class="agenda" role="group" aria-label={label("reminders")}>
            {#each memos as memo (memo.id)}
              <button onclick={() => {
                if (onopenmemo) onopenmemo(memo.id);
                else expandedMemo = expandedMemo === memo.id ? "" : memo.id;
              }}>
                <time>{memo.local.slice(11)}</time><span>{memo.title}</span><ChevronRight size={14} />
              </button>
              {#if expandedMemo === memo.id}<div class="memo-detail">{memo.content || memo.title}</div>{/if}
            {/each}
          </div>
        {:else if !items.length && !draft}
          <span class="agenda-empty">{label("empty")}</span>
        {/if}
      </aside>
    {/if}
  </div>
</section>

<style>
  .memo-detail { white-space: pre-wrap; overflow-wrap: anywhere; font-size: 13px; }
  .schedule-form input { min-width: 0; }
  .flyout .day small { font-size: 11px; line-height: 14px; white-space: nowrap; }
.calendar-app {
  box-sizing: border-box;
  display: flex;
  flex-direction: column;
  width: 100%;
  height: 100%;
  min-width: 0;
  min-height: 0;
  padding: 20px;
  overflow: auto;
  color: var(--text);
  background: var(--surface-muted);
}
.calendar-toolbar {
  display: flex;
  flex: 0 0 auto;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  margin-bottom: 16px;
}
.calendar-heading {
  min-width: 0;
}
h2 {
  margin: 0;
}
.picker-title {
  max-width: 100%;
  margin: 3px 0 0;
  padding: 2px 5px;
  color: var(--text-strong);
  font: inherit;
  font-weight: 600;
  font-size: 18px;
  white-space: nowrap;
  background: transparent;
  border: 0;
  border-radius: 4px;
  cursor: pointer;
}
.picker-title:not(:disabled):hover {
  color: var(--accent);
  background: var(--control-hover);
}
.picker-title:disabled {
  cursor: default;
}
.calendar-actions {
  display: flex;
  flex: 0 0 auto;
  gap: 6px;
}
.calendar-actions button {
  display: grid;
  min-width: 34px;
  height: 34px;
  padding: 0 9px;
  place-items: center;
  color: var(--text);
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-radius: 6px;
  cursor: pointer;
}
.calendar-actions button:hover {
  color: var(--accent);
  background: var(--accent-subtle);
  border-color: var(--accent-border);
}
.calendar-actions .today-button {
  color: var(--accent);
}
.calendar-content {
  flex: 1 0 auto;
  display: grid;
  grid-template-rows: minmax(300px, 1fr) auto;
  min-width: 0;
  min-height: 0;
  overflow: hidden;
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-radius: 8px;
  box-shadow: var(--shadow-soft);
}
.calendar-grid {
  display: grid;
  grid-template-columns: repeat(7, minmax(0, 1fr));
  grid-template-rows: 34px repeat(6, minmax(42px, 1fr));
  min-width: 0;
  min-height: 300px;
  padding: 10px;
}
.weekday {
  display: grid;
  place-items: center;
  color: var(--text-muted);
  font-size: 12px;
}
.day {
  position: relative;
  display: grid;
  min-width: 0;
  margin: 2px;
  place-items: center;
  color: var(--text);
  font: inherit;
  font-variant-numeric: tabular-nums;
  background: transparent;
  border: 1px solid transparent;
  border-radius: 6px;
  cursor: pointer;
}
.day:hover {
  background: var(--control-hover);
  border-color: var(--border);
}
.day.outside {
  color: var(--text-subtle);
}
.day.weekend:not(.outside, .selected) {
  color: var(--accent);
}
.day.today {
  color: var(--accent);
  font-weight: 650;
  background: var(--accent-subtle);
}
.day.selected {
  color: var(--on-accent);
  background: var(--accent);
  border-color: var(--accent);
}
.reminder-dot {
  position: absolute;
  bottom: 5px;
  width: 5px;
  height: 5px;
  background: currentColor;
  border-radius: 50%;
}
.picker-grid {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  grid-template-rows: repeat(3, minmax(70px, 1fr));
  gap: 6px;
  min-height: 300px;
  padding: 12px;
}
.picker-grid button {
  color: var(--text);
  font: inherit;
  font-variant-numeric: tabular-nums;
  background: transparent;
  border: 1px solid transparent;
  border-radius: 6px;
  cursor: pointer;
}
.picker-grid button:hover {
  color: var(--accent);
  background: var(--control-hover);
  border-color: var(--border);
}
.picker-grid button.current {
  color: var(--accent);
  background: var(--accent-subtle);
}
.picker-grid button.selected {
  color: var(--on-accent);
  background: var(--accent);
  border-color: var(--accent);
}
.date-detail {
  display: flex;
  flex-direction: column;
  align-items: stretch;
  gap: 8px;
  min-height: 58px;
  padding: 9px 16px;
  color: var(--accent);
  background: var(--accent-subtle);
  border-top: 1px solid var(--border);
}
.date-detail-heading {
  display: flex;
  align-items: center;
  gap: 11px;
}
.date-summary {
  display: grid;
  gap: 2px;
}
.date-summary span,
.agenda-empty {
  color: var(--text-muted);
  font-size: 12px;
}
.date-summary strong {
  font-weight: 560;
  font-size: 14px;
}
.agenda {
  max-height: 180px;
  overflow-y: auto;
  display: grid;
  min-width: 0;
  gap: 5px;
}
.agenda > button {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr) auto;
  align-items: center;
  width: 100%;
  min-width: 0;
  gap: 6px;
  padding: 5px 8px;
  color: var(--text);
  font: inherit;
  font-size: 12px;
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-radius: 6px;
  cursor: pointer;
}
.agenda > button:hover {
  color: var(--accent);
  border-color: var(--accent-border);
}
.agenda time {
  color: var(--text-muted);
  font-variant-numeric: tabular-nums;
}
.agenda > button span {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
@media (max-width: 560px) {
  .calendar-app {
    padding: 12px;
  }
  .calendar-toolbar {
    margin-bottom: 10px;
  }
}
.compact {
  height: auto;
  padding: 10px 16px;
  overflow: visible;
  background: transparent;
}
.compact .calendar-toolbar {
  gap: 8px;
  margin-bottom: 6px;
}
.compact .picker-title {
  font-size: 16px;
}
.compact .calendar-content {
  grid-template-rows: auto auto;
  background: transparent;
  border: 0;
  border-radius: 0;
  box-shadow: none;
}
.compact .calendar-grid {
  min-height: 0;
  padding: 0;
  grid-template-rows: 24px repeat(6, 34px);
}
.compact .picker-grid {
  min-height: 228px;
  padding: 0;
  grid-template-rows: repeat(3, 72px);
}
.compact .date-detail {
  margin-top: 6px;
  padding: 9px 12px;
  border: 0;
  border-radius: 6px;
}
.flyout {
  --day-size: 46px;
  --week-height: 40px;
  padding: 0 3px 4px;
}
.flyout .calendar-toolbar {
  height: 52px;
  padding: 0 6px 0 12px;
  margin: 0;
}
.flyout .picker-title {
  display: block;
  margin: 0;
  font-size: 14px;
  line-height: 20px;
}
.flyout .calendar-actions button {
  width: 44px;
  height: 36px;
  background: transparent;
  border: 0;
  color: var(--text-muted);
}
.flyout .calendar-actions button:hover {
  background: var(--control-hover);
}
.next-arrow {
  transform: rotate(180deg);
}
.flyout .calendar-grid {
  grid-template-rows: var(--week-height) repeat(6, var(--day-size));
}
.flyout .picker-grid {
  min-height: calc(var(--week-height) + 6 * var(--day-size));
  grid-template-rows: repeat(3, 1fr);
}
.flyout .weekday {
  font-size: 12px;
  line-height: 16px;
  color: var(--text-muted);
}
.flyout .day {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  place-self: center;
  width: min(100%, var(--day-size));
  aspect-ratio: 1;
  padding: 0;
  margin: 0;
  font-size: 14px;
  line-height: 18px;
  color: var(--text);
  border-radius: 50%;
}
.flyout .day.outside {
  color: color-mix(in srgb, var(--text-muted) 70%, var(--text-subtle));
}
.flyout .day.today {
  color: var(--on-accent);
  background: var(--accent);
  font-weight: 600;
}
.flyout .day.selected:not(.today) {
  background: transparent;
  color: var(--text-strong);
  border-color: var(--accent);
}
.flyout .day:not(.today):hover {
  background: var(--control-hover);
}
.flyout .reminder-dot {
  top: 5px;
  right: 4px;
  background: var(--accent);
}
.flyout .today .reminder-dot {
  background: currentColor;
  right: 20%;
  top: 16%;
}
.flyout .date-detail {
  min-height: 0;
  margin: 4px 8px;
  padding: 0;
  background: transparent;
}
@media (max-height: 950px), (max-width: 390px) {
  .flyout {
    --day-size: 44px;
    --week-height: 36px;
  }
}
@media (max-height: 810px), (max-width: 340px) {
  .flyout {
    --day-size: 38px;
    --week-height: 32px;
  }
  .flyout .calendar-toolbar {
    height: 44px;
  }
}
@media (max-height: 680px) {
  .flyout {
    --day-size: 34px;
    --week-height: 26px;
  }
  .flyout .calendar-toolbar {
    height: 38px;
  }
  .flyout .day {
    line-height: 16px;
  }
}
.schedule-add-button {
  margin-left: auto;
  display: inline-flex;
  align-items: center;
  gap: 4px;
  height: 28px;
  padding: 0 10px;
  color: var(--accent);
  background: var(--surface-elevated);
  border: 1px solid var(--accent-border);
  border-radius: 5px;
  font-size: 12px;
  cursor: pointer;
}
.schedule-add-button:hover {
  background: var(--control-hover);
}
.schedule-form {
  display: grid;
  gap: 6px;
  padding: 8px;
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-radius: 6px;
}
.schedule-form-row {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 110px;
  gap: 6px;
}
.schedule-form input {
  height: 30px;
  padding: 0 8px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  font-size: 12px;
}
.schedule-form-actions {
  display: flex;
  justify-content: flex-end;
  gap: 6px;
}
.schedule-btn {
  height: 28px;
  padding: 0 10px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border);
  border-radius: 4px;
  font-size: 12px;
  cursor: pointer;
}
.schedule-btn.primary {
  color: var(--on-accent);
  background: var(--accent);
  border-color: var(--accent);
}
.schedule-error {
  margin: 0;
  color: var(--danger);
  font-size: 12px;
}
.schedule-item {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr) auto;
  align-items: center;
  gap: 8px;
  padding: 5px 8px;
  color: var(--text);
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-radius: 6px;
  font-size: 12px;
}
.schedule-item-copy {
  display: grid;
  min-width: 0;
}
.schedule-item-copy strong {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-weight: 500;
}
.schedule-item-copy small {
  color: var(--text-muted);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.schedule-item-actions {
  display: inline-flex;
  gap: 4px;
}
.icon-action {
  display: grid;
  place-items: center;
  width: 24px;
  height: 24px;
  padding: 0;
  color: var(--text-muted);
  background: transparent;
  border: 0;
  border-radius: 4px;
  cursor: pointer;
}
.icon-action:hover {
  background: var(--control-hover);
  color: var(--text);
}
.icon-action.danger:hover {
  color: var(--danger);
}
</style>
