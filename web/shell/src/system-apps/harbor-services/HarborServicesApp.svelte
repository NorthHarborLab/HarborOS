<script lang="ts">
  import { untrack } from "svelte";
  import { hostApi, type HostServiceEntry, type HostActionResultDto } from "../../core/hostApi";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, FormModal, type DataGridColumn } from "@harbor/ui";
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

  let rows = $state.raw<HostServiceEntry[]>([]);
  let search = $state("");
  let stateFilter = $state("");
  let connected = $state<boolean>();
  let unit = $state("");
  let logText = $state("");
  let logError = $state("");
  let reading = $state(false);
  let logRequest = 0;
  const states = ["active", "inactive", "failed"] as const;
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
      const result = await hostApi.listServices(search.trim(), stateFilter);
      if (request !== id) return;
      rows = result.items;
      connected = result.agentConnected;
    } catch (cause) {
      if (request !== id) return;
      rows = [];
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
      <input type="search" aria-label={t("svc.search")} placeholder={t("svc.search")} bind:value={search} oninput={() => refresh(250)} />
      <select aria-label={t("svc.col.active")} value={stateFilter}
        onchange={event => { stateFilter = event.currentTarget.value; refresh(); }}>
        <option value="">{t("svc.allStates")}</option>
        {#each states as value}<option {value}>{t(`svc.${value}`)}</option>{/each}
      </select>
      <span class={["badge", { offline: connected === false }]}>HostAgent · {connected === undefined ? "—" : connected ? (en ? "Online" : "在线") : (en ? "Offline" : "离线")}</span>
      <small title={t("svc.sudoHint")}>{t("svc.sudoHint")}</small>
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
    <DataGrid {rows} {columns} {loading} {emptyText} rowKey={row => row.unit}
      actionsTitle={t("common.actions")} actionsWidth={en ? "345px" : "275px"}>
      {#snippet actions(row)}
        {#each actionsList as action}
          <button class="table-row-action" disabled={busy || loading || !connected}
            onclick={() => control(row.unit, action)}>{t(`svc.${action}`)}</button>
        {/each}
        <button class="table-row-action" onclick={() => logs(row.unit)}>{t("svc.logs")}</button>
      {/snippet}
    </DataGrid>
  </div>
  <FormModal open={!!unit} title={t("svc.logsTitle") + " · " + unit}
    onclose={() => unit = ""} onconfirm={() => { if (!reading) void logs(unit); }}
    cancelLabel={en ? "Close" : "关闭"} confirmLabel={t("common.refresh")}>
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

  select { width: auto; }
  small { flex: 1 1 200px; color: var(--text-muted); }
  .badge { padding: 3px 8px; border-radius: 12px; background: var(--success-soft); color: var(--success); }
  .offline { background: var(--warning-soft); color: var(--warning); }
  .content :global(.harbor-grid) { min-width: 1080px; }
  pre { background: #16191e; color: #edf2f7; padding: 12px; margin: 0; border-radius: 5px; font: 12px/1.6 var(--font-mono); overflow: auto; max-height: 50vh; }
</style>
