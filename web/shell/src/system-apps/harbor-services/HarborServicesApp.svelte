<script lang="ts">
  import { untrack } from "svelte";
  import { hostApi, type HostServiceEntry, type HostActionResultDto } from "../../core/hostApi";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, FormModal, type DataGridColumn } from "@harbor/ui";
  import { RefreshCw } from "@lucide/svelte";
  import { t } from "../../i18n/messages";

  let { onOpenServiceLogs }: { onOpenServiceLogs?: (unitName: string) => void } = $props();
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

  let services = $state.raw<HostServiceEntry[]>([]);
  let search = $state("");
  let stateFilter = $state("");
  let connected = $state<boolean>();
  let unit = $state("");
  let logText = $state("");
  let logError = $state("");
  let reading = $state(false);
  let logRequest = 0;
  const states = ["active", "inactive", "failed"] as const;
  const filters = $derived([
    ["", en ? "All" : "全部"], ...states.map(key => [key, t(`svc.${key}`)]),
    ["enabled", en ? "Enabled" : "已启用"],
  ]);
  function matches(row: HostServiceEntry, filter: string) {
    return !filter || (filter === "enabled" ? ["enabled", "enabled-runtime"].includes(row.enabledState) : row.activeState === filter);
  }
  const query = $derived(search.trim().toLowerCase());
  const results = $derived(services.filter(row => !query || [row.unit, row.description].some(value => value.toLowerCase().includes(query))));
  const rows = $derived(results.filter(row => matches(row, stateFilter)));
  const detail = $derived(services.find(row => row.unit === unit));
  const actionsList = ["start", "stop", "restart", "enable", "disable"] as const;
  const columns = $derived<DataGridColumn<HostServiceEntry>[]>([
    { key: "unit", title: t("svc.col.unit"), width: "205px" },
    { key: "activeState", title: t("svc.col.active"), width: "104px", render: row => {
      const match = states.find(value => value === row.activeState);
      return match ? t(`svc.${match}`) : row.activeState;
    } },
    { key: "subState", title: t("svc.col.sub"), width: "105px" },
    { key: "enabledState", title: t("svc.col.enabled"), width: "115px" },
    { key: "description", title: t("svc.col.desc") },
  ]);

  let request = 0;
  let timer: ReturnType<typeof setTimeout>;

  function refresh(delay = 0) {
    clearTimeout(timer);
    const id = ++request;
    loading = true;
    error = "";
    if (delay) timer = setTimeout(() => load(id), delay);
    else void load(id);
  }

  $effect(() => {
    untrack(() => refresh());
    return () => {
      clearTimeout(timer);
      request++;
    };
  });

  async function load(id: number) {
    try {
      const result = await hostApi.listServices();
      if (request !== id) return;
      services = result.items;
      connected = result.agentConnected;
    } catch (cause) {
      if (request !== id) return;
      services = [];
      connected = undefined;
      error = message(cause);
    } finally {
      if (request === id) loading = false;
    }
  }

  async function control(target: string, action: typeof actionsList[number]) {
    if (busy) return;
    busy = true;
    notice = "";
    try {
      showResult(await hostApi.controlService(target, action));
      refresh();
    } catch (cause) {
      failed = true;
      notice = message(cause);
    } finally {
      busy = false;
    }
  }

  async function logs(target: string) {
    const id = ++logRequest;
    unit = target;
    reading = true;
    logText = logError = "";
    try {
      const result = await hostApi.getServiceLogs(target);
      if (logRequest === id) logText = result.lines.join("\n");
    } catch (cause) {
      if (logRequest === id) logError = message(cause);
    } finally {
      if (logRequest === id) reading = false;
    }
  }
</script>

<div class="app">
  <div class="content" inert={!!unit} {@attach cellTitles}>
    <div class="bar">
      <input type="search" aria-label={t("svc.search")} placeholder={t("svc.search")} bind:value={search} />
      {#each filters as [key, label]}
        <button class={["chip", { active: stateFilter === key }]} aria-pressed={stateFilter === key}
          onclick={() => stateFilter = key}>{label} · {results.filter(row => matches(row, key)).length}</button>
      {/each}
    </div>
    <div class="bar">
      <span class={["badge", { offline: connected === false }]}>HostAgent · {connected === undefined ? "—" : connected ? (en ? "Online" : "在线") : (en ? "Offline" : "离线")}</span>
      <small title={t("svc.sudoHint")}>{t("svc.sudoHint")}</small>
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
    <DataGrid {rows} {columns} {loading} {emptyText} rowKey={row => row.unit}
      actionsTitle={t("common.actions")} actionsWidth="108px">
      {#snippet actions(row)}
        <button data-details class="table-row-action" onclick={() => logs(row.unit)}>{en ? "Details" : "详情"}</button>
      {/snippet}
    </DataGrid>
  </div>
  <FormModal open={!!unit} title={unit}
    onclose={() => unit = ""} onconfirm={() => { if (!reading) void logs(unit); }}
    cancelLabel={en ? "Close" : "关闭"} confirmLabel={t("common.refresh")}>
    {#if detail}
      <strong>{detail.description}</strong>
      <dl>
        <dt>{en ? "Load state" : "加载状态"}</dt><dd>{detail.loadState}</dd>
        <dt>{t("svc.col.active")}</dt><dd>{detail.activeState} · {detail.subState}</dd>
        <dt>{t("svc.col.enabled")}</dt><dd>{detail.enabledState}</dd>
      </dl>
      <div class="bar">
        {#each actionsList as action}
          <button type="button" class="button" disabled={busy || loading || !connected}
            onclick={() => { void control(unit, action); unit = ""; }}>{t(`svc.${action}`)}</button>
        {/each}
      </div>
    {/if}
    <div class="heading">
      <strong>{t("svc.logsTitle")}</strong>
      {#if onOpenServiceLogs}
        <button type="button" class="button primary" onclick={() => { onOpenServiceLogs?.(unit); unit = ""; }}>
          {en ? "Open System Logs" : "在系统日志中打开"} ↗
        </button>
      {/if}
    </div>
    {#if logError}<p role="alert">{logError}</p>{/if}
    <pre>{reading ? "…" : logText || emptyText}</pre>
  </FormModal>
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

  .chip { border: 1px solid var(--border); border-radius: 18px; background: var(--surface); padding: 5px 12px; color: inherit; cursor: pointer; }
  .chip:hover { background: var(--control-hover); }
  .chip.active { color: var(--on-accent); background: var(--accent); border-color: var(--accent); }
  dl { display: grid; grid-template-columns: auto 1fr; gap: 10px 18px; padding: 14px; background: var(--surface); border: 1px solid var(--border); border-radius: 8px; }
  dt { color: var(--text-muted); }
  dd { margin: 0; }

  .heading { display: flex; justify-content: space-between; margin: 16px 0 8px; align-items: center; }
  small { flex: 1 1 200px; color: var(--text-muted); }
  .badge { padding: 3px 8px; border-radius: 12px; background: var(--success-soft); color: var(--success); }
  .offline { background: var(--warning-soft); color: var(--warning); }
  .content :global(.harbor-grid) { min-width: 770px; }
  pre { background: #16191e; color: #edf2f7; padding: 12px; margin: 0; border-radius: 5px; font: 12px/1.6 var(--font-mono); overflow: auto; max-height: 240px; }
  .content :global(tr:has(button[data-details])) { cursor: pointer; }
  .content :global(td:has(button[data-details])) { position: sticky; right: 0; background: var(--surface); }
  .content :global(th:last-child) { right: 0; }
</style>
