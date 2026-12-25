<script lang="ts">
  import { formatDesktopClock } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { fluentEnter } from "@harbor/ui";
  import { Bell, CheckCheck, ChevronDown, ChevronUp, Minus, Play, Plus, Square } from "@lucide/svelte";
  import { systemApi, type InboxMessageDto } from "../systemApi";
  import { desktopStorage } from "../browserStorage/storageCoordinator.svelte";

  interface Props {
    open: boolean;
    nowMs: number;
    inboxItems: readonly InboxMessageDto[];
    focusMinutes: number;
    focusUntilMs: number;
    onrefreshinbox: () => void;
    onfocuschange: (minutes: number, untilMs: number) => void;
    onclose: () => void;
    onopencalendar: () => void;
  }

  let {
    open,
    nowMs,
    inboxItems,
    focusMinutes,
    focusUntilMs,
    onrefreshinbox,
    onfocuschange,
    onclose,
    onopencalendar,
  }: Props = $props();

  const en = $derived(harborEnv.locale === "en-US");
  let calendarExpanded = $state(true);
  let viewOffsetMonths = $state(0);

  const clock = $derived(formatDesktopClock(nowMs, harborEnv.locale, harborEnv.timeZoneId));
  const focusRemainingSec = $derived(Math.max(0, Math.ceil((focusUntilMs - nowMs) / 1000)));
  const focusText = $derived(
    `${Math.floor(focusRemainingSec / 60)}:${String(focusRemainingSec % 60).padStart(2, "0")}`,
  );

  const monthView = $derived.by(() => {
    const base = new Date(nowMs);
    const target = new Date(base.getFullYear(), base.getMonth() + viewOffsetMonths, 1);
    const year = target.getFullYear();
    const month = target.getMonth();
    const startWeekday = (target.getDay() + 6) % 7; // Mon = 0
    const todayKey = `${base.getFullYear()}-${String(base.getMonth() + 1).padStart(2, "0")}-${String(base.getDate()).padStart(2, "0")}`;

    const memoDates = new Set(
      desktopStorage
        .listByPrefix<{ reminderAt?: string | null; completed?: boolean }>("memos", "memo:")
        .filter((r) => !r.value.completed && r.value.reminderAt)
        .map((r) => r.value.reminderAt!.slice(0, 10)),
    );
    const scheduleDates = new Set(
      desktopStorage
        .listByPrefix<{ date?: string }>("calendar", "schedule:")
        .map((r) => r.value.date ?? ""),
    );

    const cells: Array<{ day: number; key: string; inMonth: boolean; isToday: boolean; hasEvent: boolean }> = [];
    for (let i = 0; i < 42; i++) {
      const d = new Date(year, month, i - startWeekday + 1);
      const key = `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
      cells.push({
        day: d.getDate(),
        key,
        inMonth: d.getMonth() === month,
        isToday: key === todayKey,
        hasEvent: memoDates.has(key) || scheduleDates.has(key),
      });
    }
    return {
      label: `${year}-${String(month + 1).padStart(2, "0")}`,
      cells,
    };
  });

  const weekdays = $derived(en ? ["Mo", "Tu", "We", "Th", "Fr", "Sa", "Su"] : ["一", "二", "三", "四", "五", "六", "日"]);

  async function markAllRead() {
    for (const item of inboxItems) {
      if (!item.isRead) {
        await systemApi.markInboxRead(item.id).catch(() => undefined);
      }
    }
    onrefreshinbox();
  }
</script>

{#if open}
  <!-- svelte-ignore a11y_click_events_have_key_events -->
  <div class="flyout-backdrop" role="presentation" onclick={onclose}></div>

  <div
    class="clock-panel"
    role="dialog"
    tabindex="-1"
    aria-label={en ? "Notifications & Calendar" : "通知与日历"}
    {@attach fluentEnter({ x: 18, y: 8, scale: 0.985, duration: 0.2 })}
  >
    <!-- Inbox Card -->
    <div class="flyout-card acrylic">
      <header class="card-head">
        <div class="head-title">
          <Bell size={15} />
          <strong>{en ? "Notifications" : "通知中心"}</strong>
          {#if focusRemainingSec > 0}
            <span class="dnd-pill">{en ? "Focus" : "专注中"}</span>
          {/if}
        </div>
        <button type="button" class="mini-btn" onclick={() => void markAllRead()} title={en ? "Mark all read" : "全部已读"}>
          <CheckCheck size={14} />
        </button>
      </header>
      <div class="inbox-scroll">
        {#if inboxItems.length === 0}
          <div class="empty">{en ? "No notifications" : "暂无系统通知"}</div>
        {:else}
          {#each inboxItems.slice(0, 6) as msg (msg.id)}
            <article class={["msg-item", { unread: !msg.isRead }]}>
              <div class="msg-top">
                <strong>{msg.title}</strong>
                <span class={`sev ${msg.severity}`}>{msg.severity}</span>
              </div>
              <p>{msg.body}</p>
            </article>
          {/each}
        {/if}
      </div>
    </div>

    <!-- Date & Calendar + Focus Card -->
    <div class="flyout-card acrylic">
      <header class="card-head date-head">
        <button type="button" class="today-btn" onclick={() => { viewOffsetMonths = 0; onopencalendar(); }}>
          <strong class="big-time tabular-nums">{clock.time}</strong>
          <span class="tabular-nums">{clock.date}</span>
        </button>
        <button type="button" class="mini-btn" onclick={() => (calendarExpanded = !calendarExpanded)}>
          {#if calendarExpanded}<ChevronDown size={16} />{:else}<ChevronUp size={16} />{/if}
        </button>
      </header>

      {#if calendarExpanded}
        <div class="cal-body tabular-nums">
          <div class="cal-nav">
            <strong>{monthView.label}</strong>
            <div class="cal-arrows">
              <button type="button" class="mini-btn" onclick={() => (viewOffsetMonths -= 1)}>‹</button>
              <button type="button" class="mini-btn" onclick={() => (viewOffsetMonths = 0)}>•</button>
              <button type="button" class="mini-btn" onclick={() => (viewOffsetMonths += 1)}>›</button>
            </div>
          </div>
          <div class="cal-grid">
            {#each weekdays as wd (wd)}
              <span class="wd">{wd}</span>
            {/each}
            {#each monthView.cells as c (c.key)}
              <span class={["day-cell", { muted: !c.inMonth, today: c.isToday }]}>
                {c.day}
                {#if c.hasEvent}<i class="ev-dot"></i>{/if}
              </span>
            {/each}
          </div>
        </div>
      {/if}

      <footer class="focus-bar tabular-nums">
        {#if focusRemainingSec > 0}
          <span class="timer-text">{en ? "Focus" : "专注剩余"} <b>{focusText}</b></span>
          <button type="button" class="button" onclick={() => onfocuschange(focusMinutes, 0)}>
            <Square size={12} />
            {en ? "Stop" : "结束专注"}
          </button>
        {:else}
          <div class="step-ctrl">
            <button type="button" class="mini-btn" disabled={focusMinutes <= 5} onclick={() => onfocuschange(focusMinutes - 5, 0)}>
              <Minus size={13} />
            </button>
            <span><b>{focusMinutes}</b> {en ? "min" : "分钟"}</span>
            <button type="button" class="mini-btn" disabled={focusMinutes >= 240} onclick={() => onfocuschange(focusMinutes + 5, 0)}>
              <Plus size={13} />
            </button>
          </div>
          <button
            type="button"
            class="button primary"
            onclick={() => onfocuschange(focusMinutes, Date.now() + focusMinutes * 60000)}
          >
            <Play size={12} />
            {en ? "Focus" : "开始专注"}
          </button>
        {/if}
      </footer>
    </div>
  </div>
{/if}

<style>
  .flyout-backdrop {
    position: fixed;
    inset: 0 0 48px 0;
    z-index: 9000;
  }

  .clock-panel {
    position: fixed;
    right: 12px;
    bottom: 58px;
    z-index: 9010;
    display: flex;
    flex-direction: column;
    gap: 12px;
    width: min(380px, calc(100vw - 24px));
    max-height: calc(100vh - 72px);
  }

  .flyout-card {
    display: flex;
    flex-direction: column;
    border: 1px solid var(--border-strong);
    border-radius: 12px;
    box-shadow: var(--shadow-elevated);
    overflow: hidden;
  }

  .card-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding: 10px 14px;
    border-bottom: 1px solid var(--border);
  }

  .date-head {
    padding: 12px 16px;
  }

  .head-title {
    display: flex;
    align-items: center;
    gap: 8px;
    font-size: 13px;
    color: var(--text-strong);
  }

  .dnd-pill {
    padding: 1px 6px;
    border-radius: 10px;
    background: var(--accent-soft);
    color: var(--accent);
    font-size: 10px;
    font-weight: 600;
  }

  .today-btn {
    display: flex;
    flex-direction: column;
    align-items: flex-start;
    gap: 2px;
    padding: 0;
    border: none;
    background: transparent;
    color: var(--text-muted);
    font-size: 12px;
    cursor: pointer;
  }

  .big-time {
    font-size: 20px;
    font-weight: 600;
    color: var(--text-strong);
  }

  .mini-btn {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 26px;
    height: 26px;
    padding: 0;
    border: none;
    border-radius: 5px;
    background: transparent;
    color: var(--text-muted);
    cursor: pointer;
  }

  .mini-btn:hover:not(:disabled) {
    background: var(--control-hover);
    color: var(--text-strong);
  }

  .inbox-scroll {
    max-height: 185px;
    overflow-y: auto;
    padding: 8px;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }

  .msg-item {
    padding: 8px 10px;
    border-radius: 6px;
    background: var(--surface-muted);
    border: 1px solid var(--border);
  }

  .msg-item.unread {
    border-left: 3px solid var(--accent);
  }

  .msg-top {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
    font-size: 12px;
  }

  .msg-item p {
    margin: 3px 0 0 0;
    font-size: 11px;
    color: var(--text-muted);
    display: -webkit-box;
    -webkit-line-clamp: 2;
    line-clamp: 2;
    -webkit-box-orient: vertical;
    overflow: hidden;
  }

  .sev {
    font-size: 10px;
    text-transform: uppercase;
    color: var(--text-subtle);
  }

  .sev.critical { color: var(--danger); }
  .sev.warning { color: var(--warning); }

  .empty {
    padding: 20px;
    text-align: center;
    color: var(--text-subtle);
    font-size: 12px;
  }

  .cal-body {
    padding: 10px 14px;
    background: color-mix(in srgb, var(--surface) 88%, transparent);
  }

  .cal-nav {
    display: flex;
    align-items: center;
    justify-content: space-between;
    margin-bottom: 8px;
    font-size: 13px;
  }

  .cal-arrows {
    display: flex;
    gap: 2px;
  }

  .cal-grid {
    display: grid;
    grid-template-columns: repeat(7, 1fr);
    gap: 3px;
    text-align: center;
  }

  .wd {
    font-size: 11px;
    color: var(--text-subtle);
    padding: 4px 0;
  }

  .day-cell {
    position: relative;
    display: flex;
    align-items: center;
    justify-content: center;
    height: 30px;
    border-radius: 50%;
    font-size: 12px;
  }

  .day-cell.muted {
    color: var(--text-subtle);
    opacity: 0.45;
  }

  .day-cell.today {
    background: var(--accent);
    color: var(--on-accent);
    font-weight: 600;
  }

  .ev-dot {
    position: absolute;
    bottom: 2px;
    width: 4px;
    height: 4px;
    border-radius: 50%;
    background: var(--accent);
  }

  .day-cell.today .ev-dot {
    background: var(--on-accent);
  }

  .focus-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    height: 48px;
    padding: 0 14px;
    border-top: 1px solid var(--border);
    background: var(--surface-muted);
    font-size: 12px;
  }

  .step-ctrl {
    display: flex;
    align-items: center;
    gap: 8px;
  }

  .timer-text b {
    color: var(--accent);
  }
</style>
