<script lang="ts">
  import { untrack } from "svelte";
  import { hostApi, type HostActionResultDto, type HostProcessItemDto, type HostResourcesSnapshotDto } from "../../core/hostApi";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, FormModal, Switch, type DataGridColumn } from "@harbor/ui";
  import { Activity, ListTree, HardDrive, RefreshCw } from "@lucide/svelte";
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
    function openRow(event: MouseEvent) {
      if (!(event.target instanceof HTMLTableCellElement) || window.getSelection()?.toString()) return;
      event.target.closest("tr")?.querySelector<HTMLButtonElement>("button[data-details]")?.click();
    }
    node.addEventListener("click", openRow);
    node.addEventListener("mouseover", title);
    return () => {
      node.removeEventListener("click", openRow);
      node.removeEventListener("mouseover", title);
    };
  }

  let snapshot = $state.raw<HostResourcesSnapshotDto>();
  let autoRefresh = $state(true);
  const tabs = $derived([
    { label: en ? "Performance" : "性能概览", icon: Activity },
    { label: en ? "Processes" : "进程管理", icon: ListTree },
    { label: en ? "Storage" : "存储挂载", icon: HardDrive },
  ]);
  let view = $state(0);
  const sorts = { CPU: "cpuPercent", RAM: "rssBytes", PID: "pid" } as const;
  let sort = $state<keyof typeof sorts>("CPU");
  let detail = $state.raw<HostProcessItemDto>();
  let kind = $state<"SIGTERM" | "SIGKILL">("SIGTERM");
  type Sample = { cpu: number; memory: number; rx: number; tx: number };
  let history = $state.raw<Sample[]>([]);
  const latest = $derived(history.at(-1));
  const peak = $derived(Math.max(1, ...history.flatMap(point => [point.rx, point.tx])));

  function points(key: keyof Sample, scale: number) {
    return history.map((point, index) => {
      const x = (60 - history.length + index) * 10;
      const y = 100 - Math.min(100, Math.max(0, point[key] / scale * 100));
      return `${x},${y.toFixed(2)}`;
    }).join(" ");
  }
  let search = $state("");
  let target = $state.raw<HostProcessItemDto>();
  const query = $derived(search.trim().toLowerCase());
  const rows = $derived(snapshot?.processes.filter(row => !query ||
    [row.name, row.command, String(row.pid)].some(value => value.toLowerCase().includes(query))).sort((a, b) => sort === "PID" ? a.pid - b.pid : b[sorts[sort]] - a[sorts[sort]] || a.pid - b.pid) ?? []);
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
    if (loading || busy || target || detail) return;
    loading = true;
    try {
      const next = await hostApi.getResources();
      snapshot = next;
      history = [...history.slice(-59), {
        cpu: next.cpuPercent,
        memory: next.memTotalBytes ? next.memUsedBytes / next.memTotalBytes * 100 : 0,
        rx: next.interfaces.reduce((sum, nic) => sum + nic.rxBytesPerSec, 0),
        tx: next.interfaces.reduce((sum, nic) => sum + nic.txBytesPerSec, 0),
      }];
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
  <nav inert={!!target || !!detail}>
    {#each tabs as tab, index}
      <button class={["tab", { active: view === index }]} title={tab.label} aria-label={tab.label}
        aria-pressed={view === index} onclick={() => view = index}><tab.icon size={17} /><span>{tab.label}</span></button>
    {/each}
  </nav>
  <div class="content" inert={!!target || !!detail} {@attach cellTitles}>
    <div class="bar">
      <strong>{tabs[view].label}</strong>
      {#if snapshot}<small>{snapshot.hostname} · {snapshot.osDescription}</small>{/if}
      <Switch bind:checked={autoRefresh} label={t("res.autoRefresh")} />
      <button class="button" disabled={loading || busy} onclick={() => refresh()}><RefreshCw size={14} />{t("common.refresh")}</button>
    </div>
    {#if error || notice || busy}
      <div class="banner" role="status">
        <div>
          {#if busy}{en ? "Working…" : "正在执行…"}{/if}
          {#if notice}<span class={[{ failed }]}>{notice}</span>{/if}
          {#if error}<div role="alert">{error}</div>{/if}
        </div>
        {#if error || notice}
          <button class="table-row-action" onclick={() => { error = ""; notice = ""; }}>{en ? "Dismiss" : "关闭"}</button>
        {/if}
      </div>
    {/if}
    {#if view === 0 && snapshot && latest}
      <div class="metrics">
        <section><small>{t("res.load")}</small><strong>{[snapshot.load1, snapshot.load5, snapshot.load15].map(n => n.toFixed(2)).join(" / ")}</strong></section>
        <section><small>{t("res.uptime")}</small><strong>{uptime(snapshot.uptimeSeconds)}</strong></section>
        <section><small>{en ? "Logical cores" : "逻辑核心"}</small><strong>{snapshot.logicalCores}</strong></section>
        <section>{@render capacity(t("res.swap"), snapshot.swapUsedBytes, snapshot.swapTotalBytes)}</section>
      </div>
      <div class="charts">
        <section>
          <div class="line"><strong>{t("res.cpu")}</strong><b>{latest.cpu.toFixed(1)}%</b></div>
          {@render chart("cpu", 100, t("res.cpu"))}
          <small>{history.length} / 60 {en ? "samples" : "个采样点"}</small>
        </section>
        <section>
          <div class="line"><strong>{t("res.memory")}</strong><b>{latest.memory.toFixed(1)}%</b></div>
          {@render chart("memory", 100, t("res.memory"))}
          <small>{bytes(snapshot.memUsedBytes)} / {bytes(snapshot.memTotalBytes)}</small>
        </section>
        <section>
          <div class="line"><strong>{t("res.netTitle")}</strong><b>Rx ↓ {bytes(latest.rx, true)}</b><b class="tx">Tx ↑ {bytes(latest.tx, true)}</b></div>
          {@render chart("rx", peak, t("res.netTitle"))}
          <small>{en ? "Scale" : "量程"} · 0 – {bytes(peak, true)}</small>
        </section>
        <section>
          <strong>{t("res.thermalTitle")}</strong>
          {#each snapshot.sensors as sensor}
            <div class="line item"><span>{sensor.label || sensor.zone}</span><b>{sensor.celsius.toFixed(1)} °C</b></div>
          {:else}<small>{t("res.noSensors")}</small>{/each}
        </section>
      </div>
    {:else if view === 1}
      <div class="bar">
        <input type="search" aria-label={t("res.searchProc")} placeholder={t("res.searchProc")} bind:value={search} />
        {#each Object.keys(sorts) as key}
          <button class={["chip", { active: sort === key }]} aria-pressed={sort === key}
            onclick={() => sort = key as keyof typeof sorts}>{key} {key === "PID" ? "↑" : "↓"}</button>
        {/each}
        <small>{rows.length} / {snapshot?.processes.length ?? 0}</small>
      </div>
      <DataGrid {rows} {columns} {loading} {emptyText} rowKey={row => String(row.pid)} actionsTitle={t("common.actions")} actionsWidth="105px">
        {#snippet actions(row)}
          <button data-details class="table-row-action" onclick={() => detail = row}>{en ? "Details" : "详情"}</button>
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
        </div>
      </div>
    {/if}
  </div>
  {#if detail}
    <div class="drawer" role="dialog" aria-label={t("res.col.proc")} tabindex="-1"
      {@attach node => { node.focus(); }} onkeydown={event => { if (event.key === "Escape") detail = undefined; }}>
      <header><strong>{detail.name}</strong><button class="button" onclick={() => detail = undefined}>{en ? "Close" : "关闭"}</button></header>
      <dl>
        <dt>PID</dt><dd>{detail.pid}</dd>
        <dt>{t("res.col.state")}</dt><dd>{detail.state}</dd>
        <dt>CPU</dt><dd>{detail.cpuPercent.toFixed(1)}%</dd>
        <dt>{t("res.col.rss")}</dt><dd>{bytes(detail.rssBytes)}</dd>
      </dl>
      <strong>{t("res.col.cmd")}</strong>
      <pre>{detail.command}</pre>
      {#if detail.isProtected}
        <span class="protected">{t("res.protected")}</span>
      {:else}
        {#each ["SIGTERM", "SIGKILL"] as action}
          <button class={["button", { failed: action === "SIGKILL" }]} disabled={busy || loading || !!error}
            onclick={() => { kind = action === "SIGTERM" ? "SIGTERM" : "SIGKILL"; target = detail; detail = undefined; }}>
            {action === "SIGTERM" ? t("res.term") : t("res.kill")} · {action}
          </button>
        {/each}
      {/if}
    </div>
  {/if}
  <FormModal open={!!target} title={kind} maximizable={false} onclose={() => target = undefined}
    onconfirm={() => { if (target) void signal(target, kind); }} cancelLabel={t("common.cancel")} confirmLabel={kind === "SIGTERM" ? t("res.term") : t("res.kill")}>
    {#if target}
      <strong>{target.name} · PID {target.pid}</strong>
      <p>{kind === "SIGTERM" ? (en ? "Request a graceful shutdown with SIGTERM?" : "确认发送 SIGTERM 请求进程正常退出？") : en ? "Send SIGKILL immediately? Unsaved work may be lost." : "确认立即发送 SIGKILL？未保存的工作可能会丢失。"}</p>
    {/if}
  </FormModal>

  {#snippet chart(key: keyof Sample, scale: number, label: string)}
    <svg viewBox="0 0 590 100" preserveAspectRatio="none" role="img" aria-label={label}>
      <path d="M0 25H590 M0 50H590 M0 75H590 M0 99H590" stroke="var(--border)" />
      {#each (key === "rx" ? ["rx", "tx"] as const : [key]) as series}
        {@render trace(series, points(series, scale))}
      {/each}
    </svg>
  {/snippet}

  {#snippet trace(series: keyof Sample, line: string)}
    <g class={[{ tx: series === "tx" }]}>
      <polygon points={`${(60 - history.length) * 10},100 ${line} 590,100`} fill="currentColor" opacity=".14" />
      <polyline points={line} stroke="currentColor" stroke-width="2" vector-effect="non-scaling-stroke" fill="none" />
      <circle cx="590" cy={line.split(",").at(-1)} r="3" fill="currentColor" />
    </g>
  {/snippet}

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
  .tab.active { color: var(--text-primary, var(--text)); background: var(--accent-subtle); box-shadow: inset 3px 0 var(--accent); }
  .content :global(.harbor-grid) { min-width: 795px; }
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
  .app { container-type: inline-size; display: flex; gap: 12px; }
  nav { display: flex; flex-direction: column; gap: 5px; border-right: 1px solid var(--border); padding-right: 10px; }
  .tab { display: flex; align-items: center; gap: 9px; min-height: 38px; white-space: nowrap; }
  .content { min-width: 0; flex: 1; gap: 10px; }
  .bar:first-child small { flex: 1; }
  .metrics strong { font-size: 15px; }
  .charts { flex: none; display: grid; gap: 10px; grid-template-columns: repeat(auto-fit,minmax(min(320px,100%),1fr)); }
  .charts section { align-content: start; gap: 12px; padding: 15px; }
  .charts b { font-size: 16px; }
  .line { flex-wrap: wrap; }
  svg { width: 100%; height: 115px; overflow: visible; color: var(--accent); }
  .tx { color: var(--success); }
  pre { white-space: pre-wrap; font-family: var(--font-mono); }
  .drawer { position: absolute; inset: 0 0 0 auto; width: min(430px, 100%); box-sizing: border-box; z-index: 5;
    background: var(--surface-elevated); border-left: 1px solid var(--border); box-shadow: var(--shadow-elevated);
    padding: 18px; overflow: auto; overflow-wrap: anywhere; }
  .drawer header { display: flex; align-items: center; justify-content: space-between; gap: 10px; font-size: 16px; }
  dl { display: grid; grid-template-columns: auto 1fr; gap: 10px 18px; padding: 14px; background: var(--surface); border: 1px solid var(--border); border-radius: 8px; }
  dt { color: var(--text-muted); }
  dd { margin: 0; }
  .chip { border: 1px solid var(--border); border-radius: 18px; background: var(--surface); padding: 5px 12px; color: inherit; cursor: pointer; }
  .chip:hover { background: var(--control-hover); }
  .chip.active { color: var(--on-accent); background: var(--accent); border-color: var(--accent); }

  @container (max-width: 650px) { nav span { display: none; } }
  @container (max-width: 760px) { .metrics { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
  .content :global(tr:has(button[data-details])) { cursor: pointer; }
  .content :global(td:has(button[data-details])) { position: sticky; right: 0; background: var(--surface); }
  .content :global(th:last-child) { right: 0; }
</style>
