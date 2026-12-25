<script lang="ts">
  import { untrack } from "svelte";
  import { formatDesktopDateTime, type HarborLaunchIntent } from "@harbor/app-sdk";
  import { hostApi, type HostActionResultDto, type HostJournalEntry, type HostToolchainEntry } from "../../core/hostApi";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, Switch, FormModal, type DataGridColumn } from "@harbor/ui";
  import { RefreshCw } from "@lucide/svelte";
  import { t } from "../../i18n/messages";

  let { initialIntent, intentSequence }: { initialIntent?: HarborLaunchIntent; intentSequence?: number } = $props();
  const listId = $props.id();
  let units = $state.raw<string[]>([]);
  let lines = $state(200);
  let autoRefresh = $state(false);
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

  let journal = $state(true);
  let unit = $state("");
  let priority = $state("");
  let search = $state("");
  let vacuumOpen = $state(false);
  let selected = $state.raw<HostJournalEntry>();
  let maxSizeMb = $state(256);
  let entries = $state.raw<(HostJournalEntry & { index: number })[]>([]);
  let tools = $state.raw<HostToolchainEntry[]>([]);
  const priorities = $derived<Record<string, string>>({
    emerg: en ? "Emergency" : "紧急", alert: en ? "Alert" : "告警", crit: en ? "Critical" : "严重",
    err: en ? "Error" : "错误", warning: en ? "Warning" : "警告",
    notice: en ? "Notice" : "通知", info: en ? "Info" : "信息", debug: en ? "Debug" : "调试",
  });
  const columns = $derived<DataGridColumn<HostJournalEntry>[]>([
    { key: "timestampMs", title: t("logs.col.time"), width: "192px",
      render: row => formatDesktopDateTime(row.timestampMs, harborEnv.locale, harborEnv.timeZoneId) },
    { key: "unit", title: t("logs.col.unit"), width: "178px" },
    { key: "priority", title: t("logs.col.priority"), width: "99px", render: row => priorities[row.priority] ?? (row.priority || "—") },
    { key: "pid", title: t("res.col.pid"), width: "82px", numeric: true },
    { key: "message", title: t("logs.col.message") },
  ]);
  const categories = $derived<Record<string, string>>({
    vcs: en ? "Version control" : "版本控制", network: en ? "Network" : "网络", crypto: en ? "Cryptography" : "密码学",
    database: en ? "Database" : "数据库", package: en ? "Packages" : "软件包", security: en ? "Security" : "安全",
    archive: en ? "Archives" : "归档", storage: en ? "Storage" : "存储",
  });
  const toolColumns = $derived<DataGridColumn<HostToolchainEntry>[]>([
    { key: "name", title: t("logs.tool.name"), width: "145px" },
    { key: "category", title: t("logs.tool.category"), width: "144px", render: row => categories[row.category] ?? row.category },
    { key: "binaryPath", title: t("logs.tool.path") },
    { key: "version", title: t("logs.tool.version"), render: row => row.version || "—" },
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
    void hostApi.listServices().then(result => units = result.items.map(row => row.unit)).catch(() => {
      // Users without service access can still enter a unit manually.
    });
  });

  $effect(() => {
    void intentSequence;
    const name = initialIntent?.kind === "open-service-logs" && initialIntent.unitName;
    if (name) {
      entries = [];
      unit = name;
      journal = true;
      selected = undefined;
      vacuumOpen = false;
      search = priority = "";
    }
    untrack(() => refresh());
    return () => {
      clearTimeout(timer);
      request++;
    };
  });

  $effect(() => {
    if (!journal || !autoRefresh) return;
    const interval = setInterval(() => {
      if (!busy && !loading && !vacuumOpen && !selected) refresh();
    }, 5000);
    return () => clearInterval(interval);
  });

  async function load(id: number) {
    try {
      if (journal) {

        const result = await hostApi.querySystemLogs({ unit: unit.trim(), priority, lines, search: search.trim() });
        if (id === request) entries = result.entries.map((row: HostJournalEntry, index: number) => ({ ...row, index }));
      } else {

        const result = await hostApi.inspectToolchain();
        if (id === request) tools = result.items;
      }
    } catch (cause) {
      if (request === id) {
        if (journal) entries = [];
        error = message(cause);
      }
    } finally {
      if (request === id) loading = false;
    }
  }

  async function vacuum() {
    if (busy || !Number.isInteger(maxSizeMb) || maxSizeMb < 16 || maxSizeMb > 10240) return;
    busy = true;
    vacuumOpen = false;
    notice = "";
    try {
      showResult(await hostApi.vacuumJournal(maxSizeMb));
      refresh();
    } catch (cause) {
      failed = true;
      notice = message(cause);
    } finally {
      busy = false;
    }
  }
</script>

<div class="app">
  <div class="content" inert={vacuumOpen || !!selected} {@attach cellTitles}>
    <div class="bar">
      <button class={["tab", { active: journal }]} aria-pressed={journal} onclick={() => { journal = true; refresh(); }}>{en ? "Journald logs" : "Journald 日志"}</button>
      <button class={["tab", { active: !journal }]} aria-pressed={!journal} onclick={() => { journal = false; refresh(); }}>{en ? "Toolchain probes" : "工具链探测"}</button>
      {#if journal}
        <Switch bind:checked={autoRefresh} label={en ? "Auto-refresh (5s)" : "自动刷新 (5s)"} />
      {:else}
        <small>{tools.filter(tool => tool.installed).length} / {tools.length} {t("logs.tool.installed")}</small>
      {/if}
      <button class="button" disabled={loading || busy} onclick={() => refresh()}><RefreshCw size={14} />{t("common.refresh")}</button>
    </div>
    {#if journal}
      <div class="bar">
        <datalist id={listId}>{#each units as name}<option value={name}></option>{/each}</datalist>
        <input type="search" list={listId} aria-label={t("logs.col.unit")} placeholder={t("logs.unitPlaceholder")} bind:value={unit} oninput={() => refresh(300)} />
        <select aria-label={t("logs.col.priority")} value={priority} onchange={event => { priority = event.currentTarget.value; refresh(); }}>
          <option value="">{t("logs.allPriorities")}</option>
          {#each Object.entries(priorities) as [value, label]}<option {value}>{label}</option>{/each}
        </select>
        <input type="search" aria-label={t("logs.searchPlaceholder")} placeholder={t("logs.searchPlaceholder")} bind:value={search} oninput={() => refresh(250)} />
        <select aria-label={en ? "Tail limit" : "末尾行数"} value={lines} onchange={event => { lines = Number(event.currentTarget.value); refresh(); }}>
          {#each [10, 50, 100, 200, 500] as count}<option value={count}>{en ? `Last ${count}` : `最近 ${count} 行`}</option>{/each}
        </select>
        <button class="button" disabled={busy} onclick={() => { maxSizeMb = 256; vacuumOpen = true; }}>{t("logs.vacuum")}</button>
      </div>
    {/if}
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
    {#if journal}
      <DataGrid rows={entries} {columns} {emptyText} {loading} rowKey={row => String(row.index)}
        actionsTitle={t("common.actions")} actionsWidth="90px">
        {#snippet actions(row)}
          <button data-details class="table-row-action" onclick={() => selected = row}>{en ? "View" : "查看"}</button>
        {/snippet}
      </DataGrid>
    {:else}
      <DataGrid rows={tools} columns={toolColumns} {emptyText} {loading} rowKey={row => row.name}
        actionsTitle={t("logs.tool.status")} actionsWidth="122px">
        {#snippet actions(row)}
          <span class={["badge", { missing: !row.installed }]}>{t(row.installed ? "logs.tool.installed" : "logs.tool.missing")}</span>
        {/snippet}
      </DataGrid>
    {/if}
  </div>
  {#if selected}
    <div class="drawer" role="dialog" aria-label={t("logs.col.message")} tabindex="-1"
      {@attach node => { node.focus(); }} onkeydown={event => { if (event.key === "Escape") selected = undefined; }}>
      <header><strong>{en ? "Journal entry" : "日志详情"}</strong>
        <button class="button" onclick={() => selected = undefined}>{en ? "Close" : "关闭"}</button>
      </header>
      <dl>
        <dt>{t("logs.col.time")}</dt><dd>{formatDesktopDateTime(selected.timestampMs, harborEnv.locale, harborEnv.timeZoneId)}</dd>
        <dt>{t("logs.col.unit")}</dt><dd>{selected.unit}</dd>
        <dt>{t("logs.col.priority")}</dt><dd>{priorities[selected.priority] ?? (selected.priority || "—")}</dd>
        <dt>PID</dt><dd>{selected.pid || "—"}</dd>
      </dl>
      <strong>{t("logs.col.message")}</strong>
      <pre>{selected.message}</pre>
      <details><summary>{en ? "Raw fields" : "原始字段"}</summary>
        <pre>{JSON.stringify({ timestampMs: selected.timestampMs, unit: selected.unit, priority: selected.priority, pid: selected.pid, message: selected.message }, null, 2)}</pre>
      </details>
    </div>
  {/if}
  <FormModal open={vacuumOpen} title={t("logs.vacuum")} maximizable={false}
    onclose={() => vacuumOpen = false} onconfirm={vacuum} cancelLabel={t("common.cancel")} confirmLabel={t("logs.vacuum")}>
    <label>{t("logs.vacuumSize")} · 16–10240
      <input type="number" required min="16" max="10240" step="1" bind:value={maxSizeMb} />
    </label>
    <p>{en ? "Older archived logs may be permanently deleted." : "较早的归档日志可能会被永久删除。"}</p>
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
  .tab { background: transparent; border: 0; border-radius: 4px; padding: 7px 10px; color: var(--text-secondary, var(--text-muted)); cursor: pointer; }
  .tab:hover { background: var(--control-hover); }
  .tab.active { color: var(--text-primary, var(--text)); background: var(--accent-subtle); box-shadow: inset 0 -2px var(--accent); }
  select { width: auto; }
  .content :global(.harbor-grid) { min-width: 900px; }
  .content :global(td:nth-child(5)), pre { font-family: var(--font-mono); }
  pre { white-space: pre-wrap; overflow-wrap: anywhere; }
  .badge { padding: 2px 8px; border-radius: 12px; background: var(--success-soft); color: var(--success); }
  .missing { background: var(--warning-soft); color: var(--warning); }
  label { display: grid; gap: 6px; }
  p { color: var(--warning); }
  .drawer { position: absolute; inset: 0 0 0 auto; width: min(430px, 100%); box-sizing: border-box; z-index: 5;
    background: var(--surface-elevated); border-left: 1px solid var(--border); box-shadow: var(--shadow-elevated);
    padding: 18px; overflow: auto; overflow-wrap: anywhere; }
  .drawer header { display: flex; align-items: center; justify-content: space-between; gap: 10px; font-size: 16px; }
  dl { display: grid; grid-template-columns: auto 1fr; gap: 10px 18px; padding: 14px; background: var(--surface); border: 1px solid var(--border); border-radius: 8px; }
  dt { color: var(--text-muted); }
  dd { margin: 0; }

  .bar:first-child .button { margin-left: auto; }
  summary { color: var(--accent); cursor: pointer; }
  .content :global(tr:has(button[data-details])) { cursor: pointer; }
  .content :global(td:has(button[data-details])) { position: sticky; right: 0; background: var(--surface); }
  .content :global(th:last-child) { right: 0; }
</style>
