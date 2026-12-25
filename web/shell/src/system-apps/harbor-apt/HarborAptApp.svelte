<script lang="ts">
  import { untrack } from "svelte";
  import { formatDesktopDateTime } from "@harbor/app-sdk";
  import { hostApi, type HostActionResultDto, type HostAptPackageEntry, type HostAptSourceEntry, type AptOperationLogDto } from "../../core/hostApi";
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

  const tabs = ["packages", "sources", "history"] as const;
  const filters = ["installed", "upgradable"] as const;
  let tab = $state<typeof tabs[number]>("packages");
  let filter = $state<typeof filters[number]>("installed");
  let search = $state("");
  let packages = $state.raw<HostAptPackageEntry[]>([]);
  let sources = $state.raw<(HostAptSourceEntry & { index: number })[]>([]);
  let history = $state.raw<AptOperationLogDto[]>([]);
  let mode = $state<"install" | "remove" | "upgrade" | "output" | null>(null);
  let name = $state("");
  let output = $state("");
  const valid = $derived(/^[a-z0-9][a-z0-9+.-]{1,63}$/.test(name));
  const outputTitle = $derived(en ? "Console output" : "控制台输出");
  const title = $derived(mode === "output" ? outputTitle : mode === "upgrade" ? t("apt.upgradeAll")
    : mode === "remove" ? t("apt.remove") : t("apt.installPkg"));
  const packageColumns = $derived<DataGridColumn<HostAptPackageEntry>[]>([
    { key: "name", title: t("apt.col.name"), width: "176px" },
    { key: "version", title: t("apt.col.version"), width: "154px" },
    { key: "candidateVersion", title: t("apt.col.candidate"), width: "154px" },
    { key: "architecture", title: t("apt.col.arch"), width: "88px" },
    { key: "summary", title: t("apt.col.summary") },
  ]);
  const sourceColumns = $derived<DataGridColumn<HostAptSourceEntry>[]>([
    { key: "filePath", title: t("apt.col.sourceFile"), width: "35%" },
    { key: "entry", title: t("apt.col.sourceEntry") },
  ]);
  const historyColumns = $derived<DataGridColumn<AptOperationLogDto>[]>([
    { key: "createdAtMs", title: t("logs.col.time"), width: "194px",
      render: row => formatDesktopDateTime(row.createdAtMs, harborEnv.locale, harborEnv.timeZoneId) },
    { key: "action", title: en ? "Action" : "操作", render: row => ({
      install: t("apt.install"), update: t("apt.updateIndex"), remove: t("apt.remove"), upgrade: t("apt.upgrade"),
    } as Record<string, string>)[row.action] ?? row.action },
    { key: "packageName", title: t("apt.col.name") },
    { key: "actorUsername", title: en ? "User" : "操作人" },
    { key: "status", title: t("res.col.state") },
    { key: "durationMs", title: en ? "Duration (ms)" : "耗时 (ms)", numeric: true, width: "128px" },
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
      if (tab === "packages") {
        packages = [];
        const result = await hostApi.listAptPackages(filter, search.trim(), 500);
        if (id === request) packages = result.items;
      } else if (tab === "sources") {
        sources = [];
        const result = await hostApi.listAptSources();
        if (id === request) sources = result.items.map((row: HostAptSourceEntry, index: number) => ({ ...row, index }));
      } else {
        history = [];
        const result = await hostApi.listAptHistory();
        if (id === request) history = result.items;
      }
    } catch (cause) {
      if (request === id) error = message(cause);
    } finally {
      if (request === id) loading = false;
    }
  }

  async function run(action: Parameters<typeof hostApi.runAptAction>[0], target?: string) {
    if (busy) return;
    busy = true;
    notice = "";
    mode = null;
    try {
      showResult(await hostApi.runAptAction(action, target));
      refresh();
    } catch (cause) {
      failed = true;
      notice = message(cause);
    } finally {
      busy = false;
    }
  }

  function confirmAction() {
    if (mode === "upgrade") void run("upgrade");
    else if (mode === "remove" || (mode === "install" && valid)) void run(mode, name);
    else if (mode === "output") mode = null;
  }
</script>

<div class="app">
  <div class="content" inert={!!mode} {@attach cellTitles}>
    <div class="bar">
      {#each tabs as item}
        <button class={["tab", { active: tab === item }]} aria-pressed={tab === item}
          onclick={() => { tab = item; refresh(); }}>{t(`apt.tab.${item}`)}</button>
      {/each}
      {#if tab === "packages"}
        <div class="segment">
          {#each filters as item}
            <button class={["button", { primary: filter === item }]} aria-pressed={filter === item}
              onclick={() => { filter = item; refresh(); }}>{t(`apt.filter.${item}`)}</button>
          {/each}
        </div>
        <input type="search" aria-label={t("apt.search")} placeholder={t("apt.search")} bind:value={search} oninput={() => refresh(250)} />
      {/if}
      <button class="button" disabled={loading || busy} onclick={() => refresh()}><RefreshCw size={14} />{t("common.refresh")}</button>
    </div>
    {#if tab === "packages"}
      <div class="bar">
        <button class="button" disabled={busy} onclick={() => run("update")}>{t("apt.updateIndex")}</button>
        <button class="button" disabled={busy} onclick={() => mode = "upgrade"}>{t("apt.upgradeAll")}</button>
        <button class="button primary" disabled={busy} onclick={() => { name = ""; mode = "install"; }}>{t("apt.installPkg")}</button>
        {#if packages.length === 500}<small>{en ? "First 500 results · refine your search" : "仅显示前 500 条，请缩小搜索范围"}</small>{/if}
      </div>
    {/if}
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
    {#if tab === "packages"}
      <DataGrid rows={packages} columns={packageColumns} {loading} {emptyText} rowKey={row => row.name + ":" + row.architecture}
        actionsTitle={t("common.actions")} actionsWidth="164px">
        {#snippet actions(row)}
          {#if row.upgradable}
            <!-- A named install upgrades this package. The upgrade action applies to the whole host. -->
            <button class="table-row-action" disabled={busy || loading} onclick={() => run("install", row.name)}>{t("apt.upgrade")}</button>
          {/if}
          <button class="table-row-action danger" disabled={busy || loading} onclick={() => { name = row.name; mode = "remove"; }}>{t("apt.remove")}</button>
        {/snippet}
      </DataGrid>
    {:else if tab === "sources"}
      <DataGrid rows={sources} columns={sourceColumns} {loading} {emptyText} rowKey={row => String(row.index)} />
    {:else}
      <DataGrid rows={history} columns={historyColumns} {loading} {emptyText} rowKey={row => row.id}
        actionsTitle={t("common.actions")} actionsWidth="140px">
        {#snippet actions(row)}
          <button class="table-row-action" onclick={() => { output = row.outputText; mode = "output"; }}>{outputTitle}</button>
        {/snippet}
      </DataGrid>
    {/if}
  </div>
  <FormModal open={!!mode} {title} maximizable={mode === "output"} onclose={() => mode = null} onconfirm={confirmAction}
    cancelLabel={t("common.cancel")} confirmLabel={mode === "install" ? t("apt.install") : mode === "remove" ? t("apt.remove") : t("common.confirm")}>
    {#if mode === "install"}
      <label>{t("apt.pkgName")}<input required maxlength="64" bind:value={name} autocomplete="off" pattern={"[a-z0-9][a-z0-9+.\\-]{1,63}"} /></label>
      {#if name && !valid}<p role="alert">{en ? "Use 2–64 lowercase letters, digits, +, . or -. Start with a letter or digit." : "请输入 2–64 位小写字母、数字、+、. 或 -，以字母或数字开头。"}</p>{/if}
    {:else if mode === "remove"}
      {en ? `Remove package “${name}”?` : `确认卸载软件包“${name}”？`}
    {:else if mode === "upgrade"}
      {en ? "Upgrade all eligible packages on this host?" : "确认升级此主机上的所有可升级软件包？"}
    {:else}
      <pre>{output || emptyText}</pre>
    {/if}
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
  .segment { display: flex; }
  .segment button:first-child { border-radius: 4px 0 0 4px; }
  .segment button:last-child { border-radius: 0 4px 4px 0; }
  .content :global(.harbor-grid) { min-width: 960px; }
  label { display: grid; gap: 6px; }
  pre { margin: 0; padding: 12px; background: #16191e; color: #edf2f7; font: 12px/1.6 var(--font-mono); white-space: pre-wrap; overflow-wrap: anywhere; }
</style>
