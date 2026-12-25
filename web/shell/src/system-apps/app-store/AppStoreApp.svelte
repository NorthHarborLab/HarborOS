<script lang="ts">
  import { onMount } from "svelte";
  import { copyTextSafe, formatDesktopDateTime } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { AppIcon, DataGrid, FormModal, Switch, type DataGridColumn } from "@harbor/ui";
  import { FileUp, Plus, RefreshCw, ShieldCheck } from "@lucide/svelte";
  import {
    appStoreApi, type AppStoreOverviewResponse, type InstalledAppDto,
    type HostAptDependencyStatusDto, type HpkgPreflightResponse,
    type StoreCatalogPackageDto, type TrustedPublisherDto,
  } from "../../core/appStoreApi";
  import { t } from "../../i18n/messages";

  interface Props {
    onCatalogChanged?: () => void;
    onLaunchApp?: (appId: string) => void;
  }
  let { onCatalogChanged, onLaunchApp }: Props = $props();

  const en = $derived(harborEnv.locale === "en-US");
  const tabs = ["catalog", "installed", "upload", "publishers"] as const;
  type Dialog =
    | { kind: "install"; pkg: StoreCatalogPackageDto }
    | { kind: "permissions" | "uninstall"; app: InstalledAppDto }
    | { kind: "addPublisher" }
    | { kind: "removePublisher"; publisher: TrustedPublisherDto };

  let tab = $state<typeof tabs[number]>("catalog");
  let overview = $state.raw<AppStoreOverviewResponse>({ installed: [], catalog: [], publishers: [] });
  let busy = $state(false);
  let error = $state("");
  let copied = $state(false);
  let dialog = $state.raw<Dialog | null>(null);
  let approved = $state<string[]>([]);
  let enabled = $state(true);
  let publisherName = $state("");
  let pem = $state("");
  let file = $state<File | null>(null);
  let uploadCaps = $state<string[]>([]);
  let preflight = $state.raw<HpkgPreflightResponse | null>(null);
  let base64 = "";
  let autoInstallApt = $state(true);
  let uploadAutoInstallApt = $state(true);
  let aptLog = $state("");

  function requirement(dep: HostAptDependencyStatusDto) {
    return dep.minVersion ? `${dep.package} >= ${dep.minVersion}` : dep.package;
  }

  function aptStatus(dep: HostAptDependencyStatusDto) {
    return t(dep.satisfied ? "store.apt.satisfied" : dep.installed ? "store.apt.outdated" : "store.apt.missing");
  }

  function showInstallLog(app: InstalledAppDto) {
    if (app.aptInstallLog?.trim()) aptLog = app.aptInstallLog;
  }

  const destructive = $derived(dialog?.kind === "removePublisher" || dialog?.kind === "uninstall");
  const title = $derived(!dialog ? ""
    : dialog.kind === "install" ? installLabel(dialog.pkg)
    : dialog.kind === "removePublisher" ? (en ? "Remove trusted publisher" : "移除受信任发布者")
    : t(`store.${dialog.kind}`));
  const caps = $derived(dialog?.kind === "install" ? dialog.pkg.capabilities
    : dialog?.kind === "permissions" ? dialog.app.requestedCapabilities : []);

  function date(ms: number) {
    return formatDesktopDateTime(ms, harborEnv.locale, harborEnv.timeZoneId);
  }

  const appColumns = $derived<DataGridColumn<InstalledAppDto>[]>([
    { key: "name", title: en ? "App & version" : "软件与版本",
      render: row => `${row.name} v${row.activeVersion}${row.enabled ? "" : " · " + t("common.disabled")}` },
    { key: "runtimeState", title: en ? "Runtime" : "运行状态", width: "182px",
      render: row => row.runtimeState === "running"
        ? `${t("store.state.running")} (PID ${row.pid ?? "-"})` : t(`store.state.${row.runtimeState}`) },
    { key: "grantedCapabilities", title: en ? "Granted" : "已授权", width: "88px", align: "center",
      render: row => `${row.grantedCapabilities.length}/${row.requestedCapabilities.length}` },
    { key: "publisherName", title: en ? "Publisher" : "发布者",
      render: row => `${row.publisherName} [${row.publisherKeyId.slice(0, 8)}]` },
    { key: "updatedAtMs", title: en ? "Updated" : "更新时间", width: "198px", render: row => date(row.updatedAtMs) },
  ]);
  const publisherColumns = $derived<DataGridColumn<TrustedPublisherDto>[]>([
    { key: "name", title: t("store.pubName"), width: "174px" },
    { key: "keyId", title: t("store.pubKeyId") },
    { key: "createdAtMs", title: en ? "Added" : "添加时间", width: "198px", render: row => date(row.createdAtMs) },
  ]);

  onMount(() => { void perform(refresh); });

  async function perform(action: () => Promise<void>) {
    if (busy) return;
    busy = true;
    error = "";
    copied = false;
    try {
      await action();
    } catch (cause) {
      error = cause instanceof Error ? cause.message : (en ? "Operation failed" : "操作失败");
    } finally {
      busy = false;
    }
  }

  async function refresh() {
    overview = await appStoreApi.getOverview();
  }

  function resetDialog() {
    error = "";
    if (dialog?.kind === "install") {
      autoInstallApt = true;
      approved = [...dialog.pkg.capabilities];
    } else if (dialog?.kind === "permissions") {
      enabled = dialog.app.enabled;
      approved = [...dialog.app.grantedCapabilities];
    } else if (dialog?.kind === "addPublisher") {
      publisherName = "";
      pem = "";
    }
  }

  function show(next: Dialog | null) {
    dialog = next;
    copied = false;
    resetDialog();
  }

  function installLabel(pkg: StoreCatalogPackageDto) {
    return t(pkg.installedVersion ? "store.reinstall" : "store.install");
  }

  async function confirmDialog() {
    const current = dialog;
    if (!current) return;
    switch (current.kind) {
      case "install":
        showInstallLog(await appStoreApi.installFromCatalog(current.pkg.packageFileName, approved, autoInstallApt));
        break;
      case "permissions":
        await appStoreApi.updateInstalledApp(current.app.appId, enabled, approved);
        break;
      case "uninstall":
        await appStoreApi.uninstallApp(current.app.appId);
        break;
      case "addPublisher":
        if (!publisherName.trim() || !pem.trim()) {
          error = en ? "Enter a name and a public key." : "请填写发布者名称和公钥。";
          return;
        }
        await appStoreApi.trustPublisher(publisherName.trim(), pem.trim());
        break;
      case "removePublisher":
        await appStoreApi.removePublisher(current.publisher.keyId);
        break;
    }
    show(null);
    if (current.kind !== "addPublisher" && current.kind !== "removePublisher") {
      onCatalogChanged?.();
    }
    await refresh();
  }

  function control(appId: string, action: "wake" | "stop" | "restart") {
    return perform(async () => {
      await appStoreApi.controlRuntime(appId, action);
      await refresh();
    });
  }

  async function copyKey(row: TrustedPublisherDto) {
    copied = await copyTextSafe(row.publicKeyPem);
    if (!copied) error = en ? "Could not copy the public key." : "复制公钥失败。";
  }

  function selectFile(input: HTMLInputElement) {
    const selected = input.files?.[0];
    if (!selected) return;
    input.value = "";
    file = selected.name.toLowerCase().endsWith(".hpkg") ? selected : null;
    preflight = null;
    base64 = "";
    uploadCaps = [];
    uploadAutoInstallApt = true;
    if (!file) {
      error = t("store.selectFile");
      return;
    }
    void perform(async () => {
      const encoded = await encodeFile(selected);
      const result = await appStoreApi.preflightUpload(encoded);
      base64 = encoded;
      preflight = result;
      uploadCaps = [...result.capabilities];
    });
  }

  async function encodeFile(file: File) {
    const bytes = new Uint8Array(await file.arrayBuffer());
    // 每段按 3 字节对齐，只有末段可能产生 Base64 填充。
    const chunk = 3 * 8192;
    const parts: string[] = [];
    for (let i = 0; i < bytes.length; i += chunk) {
      parts.push(btoa(String.fromCharCode(...bytes.subarray(i, i + chunk))));
    }
    return parts.join("");
  }

  async function upload() {
    if (!file || !preflight) return;
    showInstallLog(await appStoreApi.installUploadBase64(file.name, base64, uploadCaps, uploadAutoInstallApt));
    file = null;
    preflight = null;
    base64 = "";
    uploadCaps = [];
    tab = "installed";
    onCatalogChanged?.();
    await refresh();
  }
</script>

{#snippet signature(trusted: boolean)}
  {#if trusted}
    <span class="badge trusted"><ShieldCheck size={14} />{en ? "Trusted signature" : "签名受信任"}</span>
  {:else}
    <span class="badge warning">{en ? "Untrusted signature" : "签名未受信任"}</span>
  {/if}
{/snippet}

{#snippet dependencies(deps: readonly HostAptDependencyStatusDto[])}
  <section class="apt">
    <strong>{t("store.apt.title")}</strong>
    {#each deps as dep}
      <div class="dependency">
        <code>{requirement(dep)}</code>
        <span class="muted">{en ? "Installed" : "当前版本"} {dep.installed ? dep.installedVersion ?? "—" : t("store.apt.missing")}</span>
        <span class={["badge", dep.satisfied ? "trusted" : "warning"]}>{aptStatus(dep)}</span>
      </div>
    {:else}
      <span class="muted">{t("store.apt.none")}</span>
    {/each}
  </section>
{/snippet}

<div class="store">
  <div class="content" inert={dialog !== null || !!aptLog}>
    <div class="toolbar">
      <div class="tabs">
        {#each tabs as key}
          <button class={["tab-btn", { active: tab === key }]} aria-pressed={tab === key}
            onclick={() => { tab = key; copied = false; error = ""; }}>{t(`store.tab.${key}`)}</button>
        {/each}
      </div>
      <button class="button" disabled={busy} onclick={() => perform(refresh)}>
        <RefreshCw size={14} />{t("common.refresh")}
      </button>
    </div>
    {#if error && !dialog}<div role="alert">{error}</div>{/if}

    {#if tab === "catalog"}
      <div class="catalog">
        {#each overview.catalog as pkg (pkg.packageFileName)}
          <article>
            <header>
              <span class="icon"><AppIcon icon={pkg.icon} size={28} /></span>
              <div><strong>{pkg.name}</strong><div class="muted">v{pkg.version}</div></div>
            </header>
            <div class="line">
              {@render signature(pkg.signatureTrusted)}
              <span class="badge">{pkg.hasBackend ? (en ? "Backend" : "含后端") : t("store.state.static")}</span>
            </div>
            <div class="muted">{t("store.pubKeyId")} <code>{pkg.publisherKeyId}</code></div>
            <p>{pkg.description}</p>
            <div class="line">
              {#each pkg.capabilities as cap}<code class="badge">{cap}</code>{/each}
              {#each pkg.aptDependencies as dep}
                <code class={["badge", dep.satisfied ? "trusted" : "warning"]}>apt: {requirement(dep)} ({dep.satisfied ? "✓" : aptStatus(dep)}{dep.installedVersion ? " " + dep.installedVersion : ""})</code>
              {/each}
            </div>
            <footer class="line">
              <button class="button primary" disabled={busy} onclick={() => show({ kind: "install", pkg })}>{installLabel(pkg)}</button>
              {#if pkg.installedVersion && onLaunchApp}
                <button class="button" onclick={() => onLaunchApp?.(pkg.appId)}>{t("store.open")}</button>
              {/if}
            </footer>
          </article>
        {:else}
          <p class="muted">{busy ? "…" : en ? "No packages in the repository" : "软件仓库暂无安装包"}</p>
        {/each}
      </div>
    {:else if tab === "installed"}
      <div class="installed">
        <DataGrid rows={overview.installed} columns={appColumns} rowKey={row => row.appId} rowHeight={60}
          loading={busy} emptyText={en ? "No installed apps" : "暂无已安装软件"}
          actionsTitle={t("common.actions")} actionsWidth="290px">
          {#snippet actions(row)}
            {#if row.enabled && onLaunchApp}
              <button class="table-row-action" onclick={() => onLaunchApp?.(row.appId)}>{t("store.open")}</button>
            {/if}
            {#if row.hasBackend && row.runtimeState === "stopped"}
              <button class="table-row-action" disabled={busy} onclick={() => control(row.appId, "wake")}>{t("store.wake")}</button>
            {:else if row.hasBackend && row.runtimeState === "running"}
              <button class="table-row-action" disabled={busy} onclick={() => control(row.appId, "stop")}>{t("store.stop")}</button>
              <button class="table-row-action" disabled={busy} onclick={() => control(row.appId, "restart")}>{t("store.restart")}</button>
            {/if}
            <button class="table-row-action" disabled={busy} onclick={() => show({ kind: "permissions", app: row })}>{t("store.permissions")}</button>
            <button class="table-row-action danger" disabled={busy} onclick={() => show({ kind: "uninstall", app: row })}>{t("store.uninstall")}</button>
          {/snippet}
        </DataGrid>
      </div>
    {:else if tab === "upload"}
      <div class="scroll">
        <article class="upload">
          <label class="drop">
            <FileUp size={30} />
            <strong>{file?.name ?? t("store.selectFile")}</strong>
            <span class="muted">{en ? "Drop a .hpkg here or click to browse" : "将 .hpkg 拖到此处，或点击选择文件"}</span>
            <input type="file" accept=".hpkg" disabled={busy} aria-label={t("store.selectFile")}
              onchange={event => selectFile(event.currentTarget)} />
          </label>
          {#if preflight}
            <header class="line">
              <strong>{preflight.name} v{preflight.version}</strong>
              {@render signature(preflight.signatureTrusted)}
            </header>
            <div>
              <div><code>{preflight.appId}</code></div>
              <div class="muted">{t("store.pubKeyId")} <code>{preflight.publisherKeyId}</code></div>
            </div>
            <fieldset disabled={busy}>
              <legend>{t("store.capabilitiesHint")}</legend>
              {#each preflight.capabilities as cap}
                <label class="line"><input type="checkbox" value={cap} bind:group={uploadCaps} />{cap}</label>
              {:else}
                <span class="muted">{t("store.noCapabilities")}</span>
              {/each}
            </fieldset>
            {@render dependencies(preflight.aptDependencies)}
            {#if preflight.aptDependencies.length > 0}
              <Switch bind:checked={uploadAutoInstallApt} label={t("store.apt.autoInstall")} disabled={busy} />
            {/if}
            <button class="button primary" disabled={busy} onclick={() => perform(upload)}>{t("store.install")}</button>
          {:else if busy && file}
            <p role="status">{en ? "Checking package…" : "正在检查软件包…"}</p>
          {/if}
        </article>
      </div>
    {:else}
      <div class="publishers">
        <DataGrid rows={overview.publishers} columns={publisherColumns} rowKey={row => row.keyId}
          loading={busy} emptyText={en ? "No trusted publishers" : "暂无受信任发布者"}
          actionsTitle={t("common.actions")} actionsWidth="230px">
          {#snippet toolbar()}
            <button class="button primary" disabled={busy} onclick={() => show({ kind: "addPublisher" })}>
              <Plus size={15} />{t("store.addPublisher")}
            </button>
            {#if copied}<span role="status">{en ? "Public key copied" : "公钥已复制"}</span>{/if}
          {/snippet}
          {#snippet actions(row)}
            <button class="table-row-action" disabled={busy} onclick={() => perform(() => copyKey(row))}>{t("store.copyPem")}</button>
            {#if row.isBuiltin}
              <span class="badge trusted">{en ? "Built-in" : "内置"}</span>
            {:else}
              <button class="table-row-action danger" disabled={busy}
                onclick={() => show({ kind: "removePublisher", publisher: row })}>{t("common.delete")}</button>
            {/if}
          {/snippet}
        </DataGrid>
      </div>
    {/if}
  </div>

  {#if dialog}
    <FormModal open={true} {title} maximizable={false} saving={busy}
      resetLabel={t("common.reset")} cancelLabel={t("common.cancel")}
      confirmLabel={dialog.kind === "removePublisher" ? t("common.delete")
        : dialog.kind === "permissions" ? t("common.save") : title}
      onclose={() => show(null)} onreset={destructive ? undefined : resetDialog} onconfirm={() => perform(confirmDialog)}>
      {#if error}<p role="alert">{error}</p>{/if}
      <fieldset disabled={busy}>
        {#if dialog.kind === "addPublisher"}
          <label>{t("store.pubName")}<input type="text" required bind:value={publisherName} /></label>
          <label>{t("store.pubPem")}<textarea required rows="7" spellcheck={false} bind:value={pem}></textarea></label>
        {:else if dialog.kind === "removePublisher"}
          <strong>{en ? `Stop trusting “${dialog.publisher.name}”?` : `确认取消信任“${dialog.publisher.name}”？`}</strong>
          <code>{dialog.publisher.keyId}</code>
        {:else if dialog.kind === "uninstall"}
          <strong>{en ? `Uninstall “${dialog.app.name}”?` : `确认卸载“${dialog.app.name}”？`}</strong>
          <code>{dialog.app.appId} · v{dialog.app.activeVersion}</code>
        {:else}
          {#if dialog.kind === "install"}
            <strong>{dialog.pkg.name} v{dialog.pkg.version}</strong>
          {:else}
            <strong>{dialog.app.name} v{dialog.app.activeVersion}</strong>
            <Switch bind:checked={enabled} label={t("common.enabled")} disabled={busy} />
          {/if}
          <p>{t("store.capabilitiesHint")}</p>
          {#each caps as cap}
            <label class="line"><input type="checkbox" value={cap} bind:group={approved} />{cap}</label>
          {:else}
            <span class="muted">{t("store.noCapabilities")}</span>
          {/each}
          {#if dialog.kind === "install"}
            {@render dependencies(dialog.pkg.aptDependencies)}
            {#if dialog.pkg.aptDependencies.some(dep => !dep.satisfied)}
              <Switch bind:checked={autoInstallApt} label={t("store.apt.autoInstall")} disabled={busy} />
            {/if}
          {:else}
            {@render dependencies(dialog.app.aptDependencies)}
          {/if}
        {/if}
      </fieldset>
    </FormModal>
  {:else if aptLog}
    <div class="log">
      <FormModal open={true} title={t("store.apt.logTitle")} maximizable={false}
        cancelLabel={t("common.cancel")} confirmLabel={en ? "Close" : "关闭"}
        onclose={() => aptLog = ""} onconfirm={() => aptLog = ""}>
        <pre>{aptLog}</pre>
      </FormModal>
    </div>
  {/if}
</div>

<style>
  .store, .content { height: 100%; min-height: 0; }
  .store { position: relative; font-size: 13px; overflow-wrap: anywhere; }
  .content { display: flex; flex-direction: column; gap: 10px; }
  .toolbar, .tabs, header, .line { display: flex; align-items: center; gap: 8px; }
  .toolbar { justify-content: space-between; flex: none; }
  .tabs { overflow-x: auto; gap: 3px; padding: 3px; }
  .tab-btn {
    position: relative;
    padding: 8px 12px;
    white-space: nowrap;
    background: transparent;
    border: 0;
    border-radius: 5px;
    color: var(--text-muted);
    cursor: pointer;
  }
  .tab-btn:hover { background: var(--control-hover); }
  .active { color: var(--text-strong); background: var(--accent-soft); }
  .active::after {
    content: "";
    position: absolute;
    bottom: 0;
    left: calc(50% - 10px);
    width: 20px;
    height: 3px;
    border-radius: 2px;
    background: var(--accent);
  }
  .installed, .publishers, .scroll, .catalog { flex: 1; min-height: 0; }
  .installed :global(.harbor-grid) { min-width: 1150px; }
  .installed :global(.table-row-actions) { display: flex; flex-wrap: wrap; gap: 5px 12px; }
  .publishers :global(.harbor-grid) { min-width: 1150px; }
  .publishers :global(td:nth-child(2)), code, textarea { font-family: var(--font-mono); }
  .catalog, .scroll { overflow: auto; padding: 4px; }
  .catalog {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(min(300px, 100%), 1fr));
    align-content: start;
    gap: 12px;
  }
  article {
    display: flex;
    flex-direction: column;
    gap: 12px;
    padding: 16px;
    background: var(--surface);
    border: 1px solid var(--border);
    border-radius: 8px;
    box-shadow: var(--shadow-soft);
  }
  strong { color: var(--text-strong); font-size: 15px; }
  .muted { color: var(--text-muted); font-size: 12px; }
  p { margin: 0; line-height: 1.5; }
  .line { flex-wrap: wrap; }
  .badge, .icon { display: inline-flex; align-items: center; justify-content: center; }
  .icon { flex: none; width: 46px; height: 46px; color: var(--accent); background: var(--accent-soft); border-radius: 9px; }
  .badge { gap: 4px; padding: 3px 7px; border-radius: 5px; background: var(--surface-subtle); font-size: 12px; }
  .trusted { background: var(--success-soft); color: var(--success); }
  .warning { background: var(--warning-soft); color: var(--warning); }
  footer { margin-top: auto; border-top: 1px solid var(--border); padding-top: 12px; }
  .upload { max-width: 620px; margin: auto; gap: 18px; }
  .apt { display: grid; gap: 10px; border-top: 1px solid var(--border); padding-top: 12px; }
  .dependency { display: flex; align-items: center; flex-wrap: wrap; gap: 6px 10px; }
  .dependency code { flex: 1 1 140px; }
  .store :global(.harbor-switch .switch-label) { white-space: normal; }
  .store .log :global(.modal-panel) { max-width: 760px; }
  .log :global(.footer-right button[type="button"]) { display: none; }
  pre {
    margin: 0;
    padding: 12px;
    background: var(--surface-subtle);
    border-radius: 6px;
    font: 12px/1.6 var(--font-mono);
    white-space: pre-wrap;
    user-select: text;
  }
  .drop {
    position: relative;
    justify-items: center;
    text-align: center;
    padding: 28px 12px;
    border: 1px dashed var(--accent-border);
    border-radius: 6px;
    color: var(--accent);
    background: var(--accent-subtle);
  }
  .drop:hover, .drop:focus-within { background: var(--accent-soft); border-color: var(--accent); }
  .drop input { position: absolute; inset: 0; width: 100%; height: 100%; opacity: 0; cursor: pointer; }
  fieldset, label { display: grid; gap: 8px; min-width: 0; }
  fieldset { gap: 12px; padding: 0; border: 0; margin: 0; }
  legend { margin-bottom: 12px; }
  [role=alert] { padding: 8px; color: var(--danger); background: var(--danger-soft); }
  [role=status] { color: var(--success); }
  .store :global(.modal-backdrop) { position: absolute; padding: 12px; }
  .store :global(.modal-panel) { max-width: 520px; max-height: 100%; }
</style>
