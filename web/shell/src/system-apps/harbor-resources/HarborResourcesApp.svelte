<script lang="ts">
  import { untrack } from "svelte";
  import { hostApi, type HostActionResultDto, type HostProcessItemDto, type HostResourcesSnapshotDto } from "../../core/hostApi";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, FormModal, Switch, type DataGridColumn } from "@harbor/ui";
  import { RefreshCw } from "@lucide/svelte";
  import { t } from "../../i18n/messages";

  let {}: Record<string, never> = $props();
  const en = $derived(harborEnv.locale === "en-US");
  const emptyText = $derived(en ? "No matching records" : "暂无匹配记录");
  let loading = $state(false);
  let busy = $state(false);
  let error = $state("");
  let notice = $state("");
  let failed = $state(false);

  function message(cause: unknown) {
    return cause instanceof Error ? cause.message : (en ? "Operation failed" : "操作失败");
  }

  function showResult(result: HostActionResultDto) {
    failed = !result.ok;
    notice = result.output || (result.ok ? (en ? "Completed" : "操作完成") :
      (en ? "Exit code " : "退出码 ") + result.exitCode);
  }

  function cellTitles(node: HTMLElement) {
    function title(event: MouseEvent) {
      const cell = event.target;
      if (cell instanceof HTMLTableCellElement && cell.scrollWidth > cell.clientWidth) {
        cell.title = cell.innerText;
      }
    }
    node.addEventListener("mouseover", title);
    return () => node.removeEventListener("mouseover", title);
  }

  let snapshot = $state.raw<HostResourcesSnapshotDto>();
  let autoRefresh = $state(true);
  let processes = $state(true);
  let search = $state("");
  let target = $state.raw<HostProcessItemDto>();
  const query = $derived(search.trim().toLowerCase());
  const rows = $derived(snapshot?.processes.filter(row => !query ||
    [row.name, row.command, String(row.pid)].some(value => value.toLowerCase().includes(query))) ?? []);
  const columns = $derived<DataGridColumn<HostProcessItemDto>[]>([
    { key: "pid", title: t("res.col.pid"), width: "84px", numeric: true },
    { key: "name", title: t("res.col.proc"), width: "146px" },
    { key: "state", title: t("res.col.state"), width: "86px" },
    { key: "cpuPercent", title: t("res.col.cpu"), width: "92px", numeric: true, render: row => row.cpuPercent.toFixed(1) },
    { key: "rssBytes", title: t("res.col.rss"), width: "129px", numeric: true, render: row => bytes(row.rssBytes) },
    { key: "command", title: t("res.col.cmd") },
  ]);

  function bytes(value: number, rate = false) {
    const units = rate ? ["B/s", "KB/s", "MB/s", "GB/s"] : ["B", "KiB", "MiB", "GiB", "TiB"];
    const base = rate ? 1000 : 1024;
    let index = 0;
    while (value >= base && index < units.length - 1) {
      index++;
      value /= base;
    }
    return value.toLocaleString(harborEnv.locale, { maximumFractionDigits: 1 }) + " " + units[index];
  }

  function uptime(seconds: number) {
    const days = Math.floor(seconds / 86400);
    const hours = Math.floor(seconds / 3600) % 24;
    const minutes = Math.floor(seconds / 60) % 60;
    return en ? `${days}d ${hours}h ${minutes}m` : `${days}天 ${hours}小时 ${minutes}分`;
  }

  async function refresh() {
    if (loading || busy || target) return;
    loading = true;
    try {
      snapshot = await hostApi.getResources();
      error = "";
    } catch (cause) {
      error = message(cause);
    } finally {
      loading = false;
    }
  }

  $effect(() => { untrack(() => void refresh()); });
  $effect(() => {
    if (!autoRefresh) return;
    const timer = setInterval(() => void refresh(), 3000);
    return () => clearInterval(timer);
  });

  async function signal(row: HostProcessItemDto, kind: "SIGTERM" | "SIGKILL") {
    if (busy || loading || row.isProtected) return;
    target = undefined;
    busy = true;
    notice = "";
    try {
      showResult(await hostApi.signalProcess(row.pid, kind));
    } catch (cause) {
      failed = true;
      notice = message(cause);
    } finally {
      busy = false;
      void refresh();
    }
  }
</script>

<div class="app">
  <div class="content" inert={!!target} {@attach cellTitles}>
    {#if snapshot}
      <div class="metrics">
        <section>
          <div class="line"><strong>{t("res.cpu")}</strong><b>{snapshot.cpuPercent.toFixed(1)}%</b></div>
          {@render meter(snapshot.cpuPercent, 100)}
          <small title={t("res.load")}>{snapshot.logicalCores} {en ? "cores" : "核"} · {[snapshot.load1, snapshot.load5, snapshot.load15].map(n => n.toFixed(2)).join(" / ")}</small>
        </section>
        <section>{@render capacity(t("res.memory"), snapshot.memUsedBytes, snapshot.memTotalBytes)}</section>
        <section>{@render capacity(t("res.swap"), snapshot.swapUsedBytes, snapshot.swapTotalBytes)}</section>
        <section>
          <strong>{snapshot.hostname}</strong>
          <small>{snapshot.osDescription}</small>
          <small>{t("res.uptime")} · {uptime(snapshot.uptimeSeconds)}</small>
        </section>
      </div>
    {/if}
    <div class="bar">
      <button class={["tab", { active: processes }]} aria-pressed={processes} onclick={() => processes = true}>{t("res.tab.processes")}</button>
      <button class={["tab", { active: !processes }]} aria-pressed={!processes} onclick={() => processes = false}>{t("res.tab.mounts")}</button>
      {#if processes}
        <input type="search" aria-label={t("res.searchProc")} placeholder={t("res.searchProc")} bind:value={search} />
      {/if}
      <Switch bind:checked={autoRefresh} label={t("res.autoRefresh")} />
      <button class="button" disabled={loading || busy} onclick={() => refresh()}><RefreshCw size={14} />{t("common.refresh")}</button>
    </div>
    {#if error || notice || busy}
      <div class="banner" role="status">
        <div>
          {#if busy}{en ? "Working…" : "正在执行…"}{/if}
          {#if notice}<span class={{ failed }}>{notice}</span>{/if}
          {#if error}<div role="alert">{error}</div>{/if}
        </div>
        {#if error || notice}
          <button class="table-row-action" onclick={() => { error = ""; notice = ""; }}>{en ? "Dismiss" : "关闭"}</button>
        {/if}
      </div>
    {/if}
    {#if processes}
      <DataGrid {rows} {columns} {loading} {emptyText} rowKey={row => String(row.pid)} actionsTitle={t("common.actions")} actionsWidth="166px">
        {#snippet actions(row)}
          {#if row.isProtected}
            <span class="protected">{t("res.protected")}</span>
          {:else}
            <button class="table-row-action" disabled={busy || loading || !!error} onclick={() => signal(row, "SIGTERM")}>{t("res.term")}</button>
            <button class="table-row-action danger" disabled={busy || loading || !!error} onclick={() => target = row}>{t("res.kill")}</button>
          {/if}
        {/snippet}
      </DataGrid>
    {:else if snapshot}
      <div class="split">
        <section>
          <strong>{t("res.mountsTitle")}</strong>
          {#each snapshot.mounts as mount}
            <div class="item">{@render capacity(mount.mountPoint + " · " + mount.driveFormat, mount.usedBytes, mount.totalBytes)}</div>
          {:else}<small>{emptyText}</small>{/each}
        </section>
        <div class="stack">
          <section>
            <strong>{t("res.netTitle")}</strong>
            {#each snapshot.interfaces as nic}
              <div class="line item"><span>{nic.name}</span><small>Rx {bytes(nic.rxBytesPerSec, true)} · Tx {bytes(nic.txBytesPerSec, true)}</small></div>
            {:else}<small>{emptyText}</small>{/each}
          </section>
          <section>
            <strong>{t("res.thermalTitle")}</strong>
            {#each snapshot.sensors as sensor}
              <div class="line item"><span>{sensor.label || sensor.zone}</span><b>{sensor.celsius.toFixed(1)} °C</b></div>
            {:else}<small>{t("res.noSensors")}</small>{/each}
          </section>
        </div>
      </div>
    {/if}
  </div>
  <FormModal open={!!target} title={t("res.kill")} maximizable={false} onclose={() => target = undefined}
    onconfirm={() => { if (target) void signal(target, "SIGKILL"); }} cancelLabel={t("common.cancel")} confirmLabel={t("res.kill")}>
    {#if target}
      <strong>{target.name} · PID {target.pid}</strong>
      <p>{en ? "Send SIGKILL immediately? Unsaved work may be lost." : "确认立即发送 SIGKILL？未保存的工作可能会丢失。"}</p>
    {/if}
  </FormModal>

  {#snippet meter(used: number, total: number)}
    <div class="track"><div style:width={Math.max(0, Math.min(100, total ? used / total * 100 : 0)) + "%"}></div></div>
  {/snippet}
  {#snippet capacity(label: string, used: number, total: number)}
    <div class="line"><strong>{label}</strong><b>{total ? (used / total * 100).toFixed(1) + "%" : "—"}</b></div>
    {@render meter(used, total)}
    <small>{bytes(used)} / {bytes(total)}</small>
  {/snippet}
</div>

<style>
  .app { position: relative; height: 100%; color: var(--text-primary, var(--text)); font-variant-numeric: tabular-nums; }
  .content { display: flex; flex-direction: column; height: 100%; gap: 6px; overflow: auto; }
  .content :global(.harbor-grid-wrap) { flex: 1 0 120px; }
  .app :global(.modal-backdrop) { position: absolute; padding: 12px; }
  .app :global(.modal-panel) { max-height: 100%; max-width: 100%; }
  .bar, .banner { display: flex; align-items: center; flex-wrap: wrap; gap: 8px; padding: 5px 10px; min-height: 44px; flex: none;
    background: var(--surface-card, var(--surface-elevated)); border: 1px solid var(--border-subtle, var(--border)); border-radius: 6px; }
  .bar input { flex: 1 1 175px; min-width: 0; background: var(--surface-input, var(--control)); }
  .banner { flex-wrap: nowrap; justify-content: space-between; color: var(--success); }
  .banner > div { max-height: 90px; overflow: auto; white-space: pre-wrap; overflow-wrap: anywhere; }
  .failed, [role=alert] { color: var(--danger); }
  .tab { background: transparent; border: 0; border-radius: 4px; padding: 7px 10px; color: var(--text-secondary, var(--text-muted)); cursor: pointer; }
  .tab:hover { background: var(--control-hover); }
  .tab.active { color: var(--text-primary, var(--text)); background: var(--accent-subtle); box-shadow: inset 0 -2px var(--accent); }
  .content :global(.harbor-grid) { min-width: 940px; }
  .content :global(td:nth-child(6)) { font-family: var(--font-mono); }
  .metrics, .split, .stack { display: grid; gap: 8px; align-content: start; }
  .metrics { grid-template-columns: repeat(4, minmax(0, 1fr)); flex: none; }
  .split { grid-template-columns: repeat(auto-fit, minmax(min(310px, 100%), 1fr)); align-items: start; overflow: auto; min-height: 140px; }
  section { display: grid; gap: 6px; align-content: center; padding: 10px 12px; overflow-wrap: anywhere;
    background: var(--surface-card, var(--surface-elevated)); border: 1px solid var(--border-subtle, var(--border)); border-radius: 6px; }
  .line { display: flex; justify-content: space-between; gap: 6px; align-items: baseline; }
  .item { padding: 8px 0; border-top: 1px solid var(--border-subtle, var(--border)); }
  .item .track { margin: 6px 0; }
  .track { height: 4px; border-radius: 4px; overflow: hidden; background: var(--control-hover); }
  .track div { height: 100%; background: var(--accent); }
  small, .protected { color: var(--text-muted); font-size: 12px; }
  .protected { padding: 2px 8px; background: var(--surface-muted); border-radius: 12px; }
  b { color: var(--accent); white-space: nowrap; }
  .app { container-type: inline-size; }
  @container (max-width: 760px) { .metrics { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
</style>
