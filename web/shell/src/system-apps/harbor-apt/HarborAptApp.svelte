<script lang="ts">
  import { untrack } from "svelte";
  import { formatDesktopDateTime, type HarborLaunchIntent } from "@harbor/app-sdk";
  import { hostApi, type HostActionResultDto, type HostAptPackageEntry, type HostAptSourceEntry, type AptOperationLogDto } from "../../core/hostApi";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, FormModal, type DataGridColumn } from "@harbor/ui";
  import { RefreshCw } from "@lucide/svelte";
  import { t } from "../../i18n/messages";

  let { initialIntent, intentSequence = 0 }: {
    initialIntent?: HarborLaunchIntent;
    intentSequence?: number;
  } = $props();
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
    output = result.output;
    notice = (result.ok ? (en ? "Completed" : "操作完成") :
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

  const tabs = ["packages", "search", "sources", "history"] as const;
  const labels = $derived(en
    ? ["Installed / Upgradable", "Search packages", "Sources", "History"]
    : ["已安装/可升级", "搜索软件包", "软件源", "操作记录"]);
  const filters = ["installed", "upgradable"] as const;
  let tab = $state<typeof tabs[number]>("packages");
  let filter = $state<typeof filters[number]>("installed");
  let search = $state("");
  let packages = $state.raw<HostAptPackageEntry[]>([]);
  let sources = $state.raw<(HostAptSourceEntry & { index: number })[]>([]);
  let history = $state.raw<AptOperationLogDto[]>([]);
  let mode = $state<"install" | "remove" | "upgrade" | "update" | "inspect" | null>(null);
  let name = $state("");
  let output = $state("");
  let expanded = $state(false);
  let command = $state("");
  let inspectedPath = $state("");
  let inspection = $state("");
  let inspecting = $state(false);
  let inspectError = $state("");
  let pendingFile = $state.raw<HarborLaunchIntent>();

  $effect(() => {
    void intentSequence;
    pendingFile = initialIntent?.kind === "open-file" ? initialIntent : undefined;
  });

  $effect(() => {
    const file = pendingFile;
    if (!file?.path || !/\.(deb|list)$/i.test(file.path) || (mode && mode !== "inspect")) return;
    pendingFile = undefined;
    const path = file.path;
    untrack(() => void inspect(path, file.params?.relativePath ?? path, file.contentPreview));
  });

  let inspectionId = 0;
  async function inspect(displayPath: string, path: string, preview?: string) {
    const id = ++inspectionId;
    mode = "inspect";
    inspectedPath = displayPath;
    inspection = inspectError = "";
    inspecting = true;
    try {
      if (/\.list$/i.test(path)) {
        const text = preview ?? (await hostApi.readFileText(path)).content;
        if (id === inspectionId) inspection = text;
      } else {
        const slash = path.lastIndexOf("/");
        const directory = await hostApi.listFiles(slash < 0 ? "" : path.slice(0, slash));
        const file = directory.items.find(entry => entry.name === path.slice(slash + 1));
        if (id !== inspectionId) return;
        if (!file || file.isDirectory) throw new Error(en ? "Package file unavailable" : "软件包文件不可用");
        inspection = [file.name, file.sizeBytes.toLocaleString(harborEnv.locale) + " B",
          formatDesktopDateTime(file.modifiedAtMs, harborEnv.locale, harborEnv.timeZoneId), preview].filter(Boolean).join("\n");
      }
    } catch (cause) {
      if (id === inspectionId) inspectError = message(cause);
    } finally {
      if (id === inspectionId) inspecting = false;
    }
  }

  const valid = $derived(/^[a-z0-9][a-z0-9+.-]{1,63}$/.test(name));
  const outputTitle = $derived(en ? "Console output" : "控制台输出");
  const title = $derived(mode === "inspect" ? (en ? "File inspection" : "文件检查") : mode === "update" ? t("apt.updateIndex") : mode === "upgrade" ? t("apt.upgradeAll")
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
    { key: "status", title: t("res.col.state"), render: row => row.exitCode === 0 ? (en ? "Succeeded" : "成功") : (en ? "Failed" : "失败") },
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
      if (tab === "packages" || tab === "search") {
        packages = [];
        if (tab === "search" && !search.trim()) return;
        const result = await hostApi.listAptPackages(tab === "search" ? "installed" : filter, search.trim(), 500);
        if (id === request) packages = result.items;
      } else if (tab === "sources") {
        sources = [];
        const result = await hostApi.listAptSources();
        if (id === request) sources = result.items.map((row: HostAptSourceEntry, index: number) => ({ ...row, index }));
      } else {
        history = [];
        const result = await hostApi.listAptHistory();
        if (id === request) {
          history = result.items;
          if (!command && history.length) showLog(history[0]);
        }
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
    notice = output = "";
    failed = false;
    expanded = true;
    command = ["apt-get", action, target].filter(Boolean).join(" ");
    mode = null;
    try {
      showResult(await hostApi.runAptAction(action, target));
      refresh();
    } catch (cause) {
      failed = true;
      output = notice = message(cause);
    } finally {
      busy = false;
    }
  }

  function showLog(row: AptOperationLogDto) {
    output = row.outputText;
    command = [row.action, row.packageName, "·", row.exitCode].join(" ");
  }

  function confirmAction() {
    if (mode === "upgrade" || mode === "update") void run(mode);
    else if (mode === "remove" || (mode === "install" && valid)) void run(mode, name);
    else if (mode === "inspect") mode = null;
  }
</script>

<div class="app">
  <div class="content" inert={!!mode} {@attach cellTitles}>
    <div class="bar">
      {#each tabs as item, index}
        <button class={["tab", { active: tab === item }]} aria-pressed={tab === item}
          onclick={() => { tab = item; search = ""; refresh(); }}>{labels[index]}</button>
      {/each}
      {#if tab === "packages"}
        <div class="segment">
          {#each filters as item}
            <button class={["button", { primary: filter === item }]} aria-pressed={filter === item}
              onclick={() => { filter = item; refresh(); }}>{t(`apt.filter.${item}`)}</button>
          {/each}
        </div>
      {/if}
      {#if tab === "packages" || tab === "search"}
        <input type="search" aria-label={t("apt.search")} placeholder={t("apt.search")} bind:value={search} oninput={() => refresh(250)} />
      {/if}
      <button class="button" disabled={loading || busy} onclick={() => refresh()}><RefreshCw size={14} />{t("common.refresh")}</button>
    </div>
    {#if tab === "packages" || tab === "search"}
      <div class="bar">
        {#if tab === "search"}
          <small>{en ? "Search installed names and descriptions. Install other packages by exact name." : "搜索已安装软件包的名称和描述。其他软件包可按完整名称安装。"}</small>
        {/if}
        <button class="button" disabled={busy} onclick={() => mode = "update"}>{t("apt.updateIndex")}</button>
        <button class="button" disabled={busy} onclick={() => mode = "upgrade"}>{t("apt.upgradeAll")}</button>
        <button class="button primary" disabled={busy} onclick={() => { name = tab === "search" ? search.trim() : ""; mode = "install"; }}>{t("apt.installPkg")}</button>
        {#if packages.length === 500}<small>{en ? "First 500 results · refine your search" : "仅显示前 500 条，请缩小搜索范围"}</small>{/if}
      </div>
    {/if}
    {#if error || notice || busy}
      <div class="banner" role="status">
        <div>
          {#if busy}{en ? "Working…" : "正在执行…"}{/if}
          {#if notice}<span class={["result", { failed }]}>{notice}</span>{/if}
          {#if error}<div role="alert">{error}</div>{/if}
        </div>
        {#if error || notice}
          <button class="table-row-action" onclick={() => { error = ""; notice = ""; }}>{en ? "Dismiss" : "关闭"}</button>
        {/if}
      </div>
    {/if}
    {#if tab === "packages" || tab === "search"}
      <DataGrid rows={packages} columns={packageColumns} {loading} {emptyText} rowKey={row => row.name + ":" + row.architecture}
        actionsTitle={t("common.actions")} actionsWidth="164px">
        {#snippet actions(row)}
          {#if row.upgradable}
            <!-- A named install upgrades this package. The upgrade action applies to the whole host. -->
            <button class="table-row-action" disabled={busy || loading} onclick={() => { name = row.name; mode = "install"; }}>{t("apt.upgrade")}</button>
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
          <button class="table-row-action" disabled={busy} onclick={() => {
            showLog(row);
            expanded = true;
          }}>{outputTitle}</button>
        {/snippet}
      </DataGrid>
    {/if}
    <section>
      <button class="drawer" aria-expanded={expanded} onclick={() => expanded = !expanded}>
        <strong>›_ &nbsp; {outputTitle}</strong>
        <code>{command}</code><span>{expanded ? "⌄" : "⌃"}</span>
      </button>
      {#if expanded}
        <pre>{busy ? (en ? "Running… Output will appear on completion." : "执行中…完成后显示输出。") : output || emptyText}</pre>
      {/if}
    </section>
  </div>
  <FormModal open={!!mode} {title} maximizable={mode === "inspect"} onclose={() => mode = null} onconfirm={confirmAction}
    cancelLabel={t("common.cancel")} confirmLabel={mode === "install" ? t("apt.install") : mode === "remove" ? t("apt.remove") : t("common.confirm")}>
    {#if mode === "install"}
      <label>{t("apt.pkgName")}<input required maxlength="64" bind:value={name} autocomplete="off" pattern={"[a-z0-9][a-z0-9+.\\-]{1,63}"} /></label>
      {#if name && !valid}<p role="alert">{en ? "Use 2–64 lowercase letters, digits, +, . or -. Start with a letter or digit." : "请输入 2–64 位小写字母、数字、+、. 或 -，以字母或数字开头。"}</p>{/if}
    {:else if mode === "remove"}
      {en ? `Remove package “${name}”?` : `确认卸载软件包“${name}”？`}
    {:else if mode === "upgrade"}
      {en ? "Upgrade all eligible packages on this host?" : "确认升级此主机上的所有可升级软件包？"}
    {:else if mode === "update"}
      {en ? "Refresh package indexes from configured sources?" : "确认从已配置的软件源更新软件包索引？"}
    {:else}
      <p>{inspectedPath}</p>
      {#if inspectError}<p role="alert">{inspectError}</p>{/if}
      <pre>{inspecting ? "…" : inspection}</pre>
    {/if}
  </FormModal>
</div>

<style>
  section { flex: none; border: 1px solid var(--border); border-radius: 8px; overflow: hidden; }
  .drawer { width: 100%; display: flex; gap: 14px; align-items: center; background: var(--surface-muted); color: var(--text); border: none; padding: 10px 14px; cursor: pointer; }
  .drawer code { flex: 1; text-align: left; color: var(--text-muted); overflow-wrap: anywhere; }
  section pre { max-height: 32vh; overflow: auto; user-select: text; }
  p { overflow-wrap: anywhere; }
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
