<script lang="ts">
  import { formatDesktopClock } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { desktopStorage } from "../../browserStorage/storageCoordinator.svelte";
  import { ExternalLink } from "@lucide/svelte";

  interface Props {
    onopenapp: (appId: string) => void;
  }

  interface ScheduleItem {
    id: string;
    title: string;
    date: string;
    time?: string | null;
  }

  let { onopenapp }: Props = $props();
  const en = $derived(harborEnv.locale === "en-US");
  let nowMs = $state(Date.now());

  $effect(() => {
    const timer = setInterval(() => (nowMs = Date.now()), 30000);
    return () => clearInterval(timer);
  });

  const clock = $derived(formatDesktopClock(nowMs, harborEnv.locale, harborEnv.timeZoneId));
  const todayKey = $derived.by(() => {
    const d = new Date(nowMs);
    return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
  });

  const upcoming = $derived.by(() => {
    const rows = desktopStorage.listByPrefix<ScheduleItem>("calendar", "schedule:");
    return rows
      .map((r) => r.value)
      .filter((s) => s && s.date >= todayKey)
      .sort((a, b) => `${a.date} ${a.time ?? ""}`.localeCompare(`${b.date} ${b.time ?? ""}`))
      .slice(0, 3);
  });
</script>

<div class="w-cal tabular-nums">
  <div class="date-head">
    <strong>{clock.time}</strong>
    <span>{clock.date}</span>
  </div>
  <div class="agenda">
    {#if upcoming.length === 0}
      <span class="empty">{en ? "No upcoming schedules" : "近期无日程"}</span>
    {:else}
      {#each upcoming as item (item.id)}
        <div class="agenda-row">
          <span class="a-dot"></span>
          <span class="a-title">{item.title}</span>
          <span class="a-date">{item.date.slice(5)}</span>
        </div>
      {/each}
    {/if}
  </div>
  <button type="button" class="open-btn" onclick={() => onopenapp("calendar")}>
    <ExternalLink size={11} />
    {en ? "Open Calendar" : "打开日历"}
  </button>
</div>

<style>
  .w-cal {
    display: flex;
    flex-direction: column;
    height: 100%;
    padding: 10px 12px;
    gap: 8px;
  }

  .date-head {
    display: flex;
    align-items: baseline;
    justify-content: space-between;
  }

  .date-head strong {
    font-size: 20px;
    font-weight: 600;
    color: var(--text-strong);
  }

  .date-head span {
    font-size: 11px;
    color: var(--text-muted);
  }

  .agenda {
    flex: 1;
    display: flex;
    flex-direction: column;
    gap: 5px;
    overflow: hidden;
  }

  .agenda-row {
    display: flex;
    align-items: center;
    gap: 6px;
    font-size: 12px;
  }

  .a-dot {
    width: 6px;
    height: 6px;
    border-radius: 50%;
    background: var(--accent);
    flex: none;
  }

  .a-title {
    flex: 1;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .a-date {
    font-size: 10px;
    color: var(--text-subtle);
  }

  .empty {
    font-size: 12px;
    color: var(--text-subtle);
  }

  .open-btn {
    display: inline-flex;
    align-items: center;
    gap: 4px;
    align-self: flex-end;
    padding: 0;
    border: none;
    background: transparent;
    color: var(--accent);
    font-size: 11px;
    cursor: pointer;
  }
</style>
