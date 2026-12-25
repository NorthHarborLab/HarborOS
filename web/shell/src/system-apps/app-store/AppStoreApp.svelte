<script lang="ts">
  import { untrack } from "svelte";
  import { copyTextSafe, formatDesktopDateTime, type HarborLaunchIntent } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { AppIcon, DataGrid, FormModal, Switch, type DataGridColumn } from "@harbor/ui";
  import {
    ArrowLeft,
    CheckCircle2,
    Copy,
    Database,
    Download,
    FileCode2,
    FileUp,
    Globe,
    HardDrive,
    LayoutGrid,
    Package,
    PackageOpen,
    Play,
    Plus,
    RefreshCw,
    RotateCw,
    Search,
    ShieldCheck,
    Square,
    Trash2,
    TriangleAlert,
  } from "@lucide/svelte";
  import {
    appStoreApi,
    type AppStoreOverviewResponse,
    type HostAptDependencyStatusDto,
    type HpkgPreflightResponse,
    type InstalledAppDto,
    type PackageSourceDto,
    type StoreCatalogPackageDto,
    type TrustedPublisherDto,
  } from "../../core/appStoreApi";

  interface Props {
    onCatalogChanged?: () => void;
    onAppUninstalled?: (appId: string) => void;
    onLaunchApp?: (appId: string) => void;
    initialIntent?: HarborLaunchIntent;
    intentSequence?: number;
  }

  let { onCatalogChanged, onAppUninstalled, onLaunchApp, initialIntent, intentSequence = 0 }: Props = $props();
  const en = $derived(harborEnv.locale === "en-US");

  type Section = "store" | "installed" | "sources" | "sideload" | "publishers";
  let section = $state<Section>("store");
  let overview = $state.raw<AppStoreOverviewResponse>({
    installed: [],
    catalog: [],
    publishers: [],
    sources: [],
  });
  let busy = $state(false);
  let error = $state("");
  let notice = $state("");
  let aptLog = $state("");

  // Store filters & details
  let search = $state("");
  let sourceFilter = $state("all");
  let detailPkg = $state.raw<StoreCatalogPackageDto | null>(null);
  let installCaps = $state<string[]>([]);
  let autoInstallApt = $state(true);

  // Installed modals
  let capApp = $state.raw<InstalledAppDto | null>(null);
  let capEnabled = $state(true);
  let capGrants = $state<string[]>([]);
  let uninstallTarget = $state.raw<InstalledAppDto | null>(null);

  // Sources modal & index preview
  let sourceModalOpen = $state(false);
  let editingSourceId = $state<string | null>(null);
  let srcName = $state("");
  let srcKind = $state<"local" | "http">("http");
  let srcUrl = $state("");
  let srcEnabled = $state(true);
  let indexPreviewJson = $state("");
  let indexPreviewOpen = $state(false);

  // Sideload upload
  let uploadFile = $state<File | null>(null);
  let uploadBase64 = "";
  let uploadPreflight = $state.raw<HpkgPreflightResponse | null>(null);
  let uploadCaps = $state<string[]>([]);
  let uploadAutoApt = $state(true);
  let fileInputEl: HTMLInputElement | undefined = $state();

  // Publishers
  let pubModalOpen = $state(false);
  let pubName = $state("");
  let pubPem = $state("");
  let pubToDelete = $state.raw<TrustedPublisherDto | null>(null);

  const filteredCatalog = $derived.by(() => {
    const q = search.trim().toLowerCase();
    return overview.catalog.filter((pkg) => {
      if (sourceFilter !== "all" && pkg.sourceId !== sourceFilter) return false;
      if (!q) return true;
      return (
        pkg.name.toLowerCase().includes(q) ||
        pkg.appId.toLowerCase().includes(q) ||
        pkg.description.toLowerCase().includes(q)
      );
    });
  });

  const installedColumns = $derived<DataGridColumn<InstalledAppDto>[]>([
    {
      key: "name",
      title: en ? "Application" : "软件名称",
      render: (r) => `${r.name} v${r.activeVersion}${r.enabled ? "" : (en ? " (disabled)" : "（已停用）")}`,
    },
    {
      key: "runtimeState",
      title: en ? "Runtime" : "后端状态",
      width: "160px",
      render: (r) =>
        r.runtimeState === "running"
          ? `${en ? "Running" : "运行中"} (PID ${r.pid ?? "-"})`
          : r.runtimeState === "stopped"
            ? (en ? "Idle / Stopped" : "按需休眠")
            : (en ? "Static Web" : "纯前端"),
    },
    {
      key: "grantedCapabilities",
      title: en ? "Caps" : "能力授权",
      width: "84px",
      align: "center",
      render: (r) => `${r.grantedCapabilities.length}/${r.requestedCapabilities.length}`,
    },
    {
      key: "publisherName",
      title: en ? "Publisher" : "发布者",
      render: (r) => `${r.publisherName} [${r.publisherKeyId.slice(0, 8)}]`,
    },
  ]);

  const sourceColumns = $derived<DataGridColumn<PackageSourceDto>[]>([
    { key: "name", title: en ? "Source Name" : "软件源名称", width: "170px" },
    {
      key: "kind",
      title: en ? "Type" : "类型",
      width: "80px",
      render: (r) => (r.kind === "local" ? (en ? "Local" : "本地") : "HTTP"),
    },
    { key: "url", title: en ? "URL / Path" : "源地址" },
    {
      key: "packageCount",
      title: en ? "Pkgs" : "包数",
      width: "70px",
      align: "right",
    },
    {
      key: "enabled",
      title: en ? "State" : "状态",
      width: "84px",
      render: (r) =>
        r.lastError
          ? (en ? "Error" : "异常")
          : r.enabled
            ? (en ? "Enabled" : "启用")
            : (en ? "Disabled" : "停用"),
    },
  ]);

  const pubColumns = $derived<DataGridColumn<TrustedPublisherDto>[]>([
    { key: "name", title: en ? "Publisher" : "发布者名称", width: "180px" },
    { key: "keyId", title: en ? "Key ID" : "公钥指纹" },
    {
      key: "createdAtMs",
      title: en ? "Added" : "添加时间",
      width: "172px",
      render: (r) => formatDesktopDateTime(r.createdAtMs, harborEnv.locale, harborEnv.timeZoneId),
    },
  ]);

  async function perform(action: () => Promise<void>, okText = "") {
    if (busy) return;
    busy = true;
    error = "";
    notice = "";
    try {
      await action();
      if (okText) notice = okText;
    } catch (err) {
      error = err instanceof Error ? err.message : (en ? "Operation failed" : "操作失败");
    } finally {
      busy = false;
    }
  }

  async function refresh() {
    overview = await appStoreApi.getOverview();
  }

  $effect(() => {
    untrack(() => void perform(refresh));
  });

  let lastIntentSeq = 0;
  $effect(() => {
    if (initialIntent && intentSequence !== lastIntentSeq) {
      lastIntentSeq = intentSequence;
      if (initialIntent.kind === "sideload-hpkg") {
        section = "sideload";
      }
    }
  });

  function openDetail(pkg: StoreCatalogPackageDto) {
    detailPkg = pkg;
    installCaps = [...pkg.capabilities];
    autoInstallApt = true;
  }

  async function installPackage(pkg: StoreCatalogPackageDto) {
    await perform(async () => {
      const installed = await appStoreApi.installFromSource(
        pkg.sourceId,
        pkg.appId,
        pkg.version,
        installCaps,
        autoInstallApt,
      );
      if (installed.aptInstallLog?.trim()) {
        aptLog = installed.aptInstallLog;
      }
      detailPkg = null;
      await refresh();
      onCatalogChanged?.();
    }, en ? `Installed ${pkg.name} v${pkg.version}.` : `已安装 ${pkg.name} v${pkg.version}。`);
  }

  function openCapEditor(app: InstalledAppDto) {
    capApp = app;
    capEnabled = app.enabled;
    capGrants = [...app.grantedCapabilities];
  }

  async function saveCaps() {
    if (!capApp) return;
    const target = capApp;
    await perform(async () => {
      await appStoreApi.updateInstalledApp(target.appId, capEnabled, capGrants);
      capApp = null;
      await refresh();
      onCatalogChanged?.();
    }, en ? "App settings updated." : "软件状态与能力授权已更新。");
  }

  async function confirmUninstall() {
    if (!uninstallTarget) return;
    const appId = uninstallTarget.appId;
    const name = uninstallTarget.name;
    await perform(async () => {
      await appStoreApi.uninstallApp(appId);
      uninstallTarget = null;
      await refresh();
      onAppUninstalled?.(appId);
      onCatalogChanged?.();
    }, en ? `Uninstalled ${name}. Widgets and file associations removed.` : `已卸载 ${name}，相关小组件与文件关联已自动反注册。`);
  }

  function openSourceModal(src?: PackageSourceDto) {
    editingSourceId = src?.id ?? null;
    srcName = src?.name ?? "";
    srcKind = src?.kind ?? "http";
    srcUrl = src?.url ?? "https://";
    srcEnabled = src?.enabled ?? true;
    sourceModalOpen = true;
  }

  async function saveSource() {
    const payload = {
      name: srcName.trim(),
      kind: srcKind,
      url: srcUrl.trim(),
      enabled: srcEnabled,
    };
    if (!payload.name || !payload.url) return;
    await perform(async () => {
      if (editingSourceId) {
        await appStoreApi.updateSource(editingSourceId, payload);
      } else {
        await appStoreApi.createSource(payload);
      }
      sourceModalOpen = false;
      await refresh();
    }, en ? "Package source saved." : "软件源已保存。");
  }

  async function previewLocalRepo() {
    await perform(async () => {
      const idx = await appStoreApi.getLocalRepoIndex();
      indexPreviewJson = JSON.stringify(idx, null, 2);
      indexPreviewOpen = true;
    });
  }

  async function encodeFile(file: File): Promise<string> {
    const bytes = new Uint8Array(await file.arrayBuffer());
    const chunk = 3 * 8192;
    let out = "";
    for (let i = 0; i < bytes.length; i += chunk) {
      let binary = "";
      const slice = bytes.subarray(i, i + chunk);
      for (let j = 0; j < slice.length; j++) {
        binary += String.fromCharCode(slice[j]!);
      }
      out += btoa(binary);
    }
    return out;
  }

  function handleSelectUpload(files: FileList | null) {
    const f = files?.[0];
    if (!f) return;
    uploadFile = f;
    uploadPreflight = null;
    uploadBase64 = "";
    uploadCaps = [];
    void perform(async () => {
      const enc = await encodeFile(f);
      const res = await appStoreApi.preflightUpload(enc);
      uploadBase64 = enc;
      uploadPreflight = res;
      uploadCaps = [...res.capabilities];
    });
  }

  async function installUpload() {
    if (!uploadFile || !uploadBase64 || !uploadPreflight) return;
    await perform(async () => {
      const app = await appStoreApi.installUploadBase64(uploadFile!.name, uploadBase64, uploadCaps, uploadAutoApt);
      if (app.aptInstallLog?.trim()) aptLog = app.aptInstallLog;
      uploadFile = null;
      uploadPreflight = null;
      uploadBase64 = "";
      await refresh();
      onCatalogChanged?.();
      section = "installed";
    }, en ? "Uploaded package installed." : "本地 .hpkg 安装成功。");
  }

  function depTone(dep: HostAptDependencyStatusDto): string {
    return dep.satisfied ? "ok" : dep.installed ? "warn" : "bad";
  }

  function fmtSize(bytes?: number): string {
    if (!bytes) return "—";
    if (bytes < 1024) return `${bytes} B`;
    if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KiB`;
    return `${(bytes / (1024 * 1024)).toFixed(2)} MiB`;
  }
</script>

<div class="store-shell">
  <aside class="store-nav">
    <div class="store-brand">
      <Package size={20} />
      <div>
        <strong>Harbor Store</strong>
        <span>{en ? ".hpkg Package Center" : ".hpkg 软件中心"}</span>
      </div>
    </div>

    <button type="button" class={["nav-btn", { active: section === "store" }]} onclick={() => { section = "store"; detailPkg = null; }}>
      <LayoutGrid size={16} /><span>{en ? "Repository" : "软件仓库"}</span>
      <b class="count tabular-nums">{overview.catalog.length}</b>
    </button>
    <button type="button" class={["nav-btn", { active: section === "installed" }]} onclick={() => (section = "installed")}>
      <HardDrive size={16} /><span>{en ? "Installed" : "已安装与进程"}</span>
      <b class="count tabular-nums">{overview.installed.length}</b>
    </button>
    <button type="button" class={["nav-btn", { active: section === "sources" }]} onclick={() => (section = "sources")}>
      <Globe size={16} /><span>{en ? "Package Sources" : "软件源管理"}</span>
      <b class="count tabular-nums">{overview.sources.length}</b>
    </button>
    <button type="button" class={["nav-btn", { active: section === "sideload" }]} onclick={() => (section = "sideload")}>
      <FileUp size={16} /><span>{en ? "Sideload .hpkg" : "本地安装"}</span>
    </button>
    <button type="button" class={["nav-btn", { active: section === "publishers" }]} onclick={() => (section = "publishers")}>
      <ShieldCheck size={16} /><span>{en ? "Publishers" : "信任公钥"}</span>
    </button>
  </aside>

  <main class="store-main">
    {#if error}<div class="banner err" role="alert">{error}</div>{/if}
    {#if notice}<div class="banner ok" role="status">{notice}</div>{/if}
    {#if aptLog}
      <details class="apt-log" open>
        <summary>{en ? "APT Dependency Install Log" : "APT 系统依赖安装日志"}</summary>
        <pre>{aptLog}</pre>
      </details>
    {/if}

    {#if section === "store"}
      {#if detailPkg}
        <section class="detail-pane">
          <header class="detail-head">
            <button type="button" class="button icon-btn" onclick={() => (detailPkg = null)} aria-label="Back">
              <ArrowLeft size={16} />
            </button>
            <div class="detail-icon"><AppIcon icon={detailPkg.icon} size={28} /></div>
            <div class="detail-title">
              <h2>{detailPkg.name}</h2>
              <p class="mono">{detailPkg.appId} · v{detailPkg.version} · {detailPkg.sourceName}</p>
            </div>
            <div class="detail-actions">
              {#if detailPkg.installedVersion && onLaunchApp}
                <button type="button" class="button" onclick={() => onLaunchApp?.(detailPkg!.appId)}>
                  <Play size={14} />{en ? "Open" : "打开"}
                </button>
              {/if}
              <button
                type="button"
                class="button primary"
                disabled={busy || !detailPkg.signatureTrusted}
                onclick={() => void installPackage(detailPkg!)}
              >
                <Download size={14} />
                {detailPkg.installedVersion ? (en ? "Reinstall / Update" : "更新 / 重装") : (en ? "Install Package" : "安装软件包")}
              </button>
            </div>
          </header>

          <p class="detail-desc">{detailPkg.description || (en ? "No description provided." : "暂无应用说明。")}</p>

          <div class="fact-grid tabular-nums">
            <div><span>{en ? "Trust" : "签名状态"}</span><strong class={detailPkg.signatureTrusted ? "ok" : "bad"}>{detailPkg.signatureTrusted ? (en ? "Trusted Publisher" : "受信任签名") : (en ? "Untrusted Key" : "未受信任公钥")}</strong></div>
            <div><span>{en ? "Architecture" : "架构形态"}</span><strong>{detailPkg.hasBackend ? (en ? "Full-Stack (Web + UDS Backend)" : "全栈独立包（前端 + 按需后端）") : (en ? "Static Sandbox" : "纯前端沙箱")}</strong></div>
            <div><span>{en ? "Archive Size" : "包体积"}</span><strong>{fmtSize(detailPkg.sizeBytes)}</strong></div>
            <div><span>{en ? "Publisher Key" : "公钥指纹"}</span><strong class="mono">{detailPkg.publisherKeyId}</strong></div>
          </div>

          {#if !detailPkg.signatureTrusted}
            <div class="banner err">
              <TriangleAlert size={14} />
              {en ? "Trust this publisher's ECDSA P-256 public key in the Publishers tab before installing." : "安装前需在「信任公钥」页添加并信任该发布者的 ECDSA P-256 公钥。"}
            </div>
          {/if}

          <div class="two-pane">
            <section class="sub-card">
              <h3>{en ? "Host APT Dependencies" : "宿主机 APT 系统依赖检查"}</h3>
              {#if detailPkg.aptDependencies.length === 0}
                <p class="muted">{en ? "No system APT dependencies declared." : "该软件包未声明额外宿主机 APT 依赖。"}</p>
              {:else}
                <div class="dep-list">
                  {#each detailPkg.aptDependencies as dep (dep.package)}
                    <div class="dep-row">
                      <code class="mono">{dep.minVersion ? `${dep.package} >= ${dep.minVersion}` : dep.package}</code>
                      <span class="dep-ver">{dep.installedVersion ?? (en ? "not installed" : "未安装")}</span>
                      <span class={`badge ${depTone(dep)}`}>
                        {dep.satisfied ? (en ? "OK" : "已满足") : dep.installed ? (en ? "Outdated" : "版本偏低") : (en ? "Missing" : "缺失")}
                      </span>
                    </div>
                  {/each}
                </div>
                <Switch
                  bind:checked={autoInstallApt}
                  label={en ? "Auto-install/upgrade missing APT packages during install" : "安装时自动通过 APT 补齐缺失或低版本系统依赖"}
                />
              {/if}
            </section>

            <section class="sub-card">
              <h3>{en ? "Requested OS Capabilities" : "申请的系统 SDK 能力授权"}</h3>
              {#if detailPkg.capabilities.length === 0}
                <p class="muted">{en ? "No privileged OS capabilities requested." : "纯沙箱运行，未申请额外系统能力。"}</p>
              {:else}
                <div class="cap-checks">
                  {#each detailPkg.capabilities as cap (cap)}
                    <label class="cap-item">
                      <input type="checkbox" value={cap} bind:group={installCaps} />
                      <code class="mono">{cap}</code>
                    </label>
                  {/each}
                </div>
              {/if}
            </section>
          </div>

          {#if (detailPkg.widgets?.length ?? 0) > 0 || (detailPkg.fileHandlers?.length ?? 0) > 0}
            <div class="two-pane">
              <section class="sub-card">
                <h3><LayoutGrid size={14} /> {en ? "Registered Desktop Widgets" : "注册的桌面小组件"}</h3>
                {#each detailPkg.widgets ?? [] as w (w.id)}
                  <div class="ext-row"><strong>{w.name}</strong><span class="mono">{w.defaultSize.columns}×{w.defaultSize.rows}</span></div>
                {:else}
                  <p class="muted">{en ? "None" : "无"}</p>
                {/each}
              </section>
              <section class="sub-card">
                <h3><FileCode2 size={14} /> {en ? "File & Folder Context Menu" : "注册的文件 / 文件夹右键关联"}</h3>
                {#each detailPkg.fileHandlers ?? [] as fh (fh.id)}
                  <div class="ext-row">
                    <strong>{fh.name}</strong>
                    <span class="mono">{fh.supportsDirectories ? "DIR " : ""}{(fh.extensions ?? []).join(", ")}</span>
                  </div>
                {:else}
                  <p class="muted">{en ? "None" : "无"}</p>
                {/each}
              </section>
            </div>
          {/if}
        </section>
      {:else}
        <header class="toolbar">
          <label class="search-box">
            <Search size={15} />
            <input type="search" bind:value={search} placeholder={en ? "Search packages or IDs…" : "搜索软件包名称或标识…"} />
          </label>
          <select class="src-select" bind:value={sourceFilter}>
            <option value="all">{en ? "All Sources" : "全部软件源"}</option>
            {#each overview.sources as s (s.id)}
              <option value={s.id}>{s.name}</option>
            {/each}
          </select>
          <button type="button" class="button" disabled={busy} onclick={() => void perform(refresh)}>
            <RefreshCw size={14} />{en ? "Refresh" : "刷新"}
          </button>
        </header>

        <div class="pkg-grid">
          {#each filteredCatalog as pkg (`${pkg.sourceId}:${pkg.appId}:${pkg.version}`)}
            <button type="button" class="pkg-card" onclick={() => openDetail(pkg)}>
              <div class="pkg-top">
                <div class="pkg-ico"><AppIcon icon={pkg.icon} size={24} /></div>
                <div class="pkg-meta">
                  <strong>{pkg.name}</strong>
                  <span class="mono">v{pkg.version} · {pkg.sourceName}</span>
                </div>
                {#if pkg.installedVersion}
                  <span class="badge ok"><CheckCircle2 size={11} />{en ? "Installed" : "已安装"}</span>
                {/if}
              </div>
              <p class="pkg-desc">{pkg.description}</p>
              <div class="pkg-tags">
                {#if pkg.signatureTrusted}
                  <span class="tag ok">{en ? "Verified" : "已验签"}</span>
                {:else}
                  <span class="tag bad">{en ? "Untrusted" : "未信任"}</span>
                {/if}
                {#if pkg.hasBackend}<span class="tag">{en ? "Full-Stack" : "含后端"}</span>{/if}
                {#if (pkg.widgets?.length ?? 0) > 0}<span class="tag">{pkg.widgets!.length} {en ? "Widget" : "小组件"}</span>{/if}
                {#if (pkg.fileHandlers?.length ?? 0) > 0}<span class="tag">{en ? "File Assoc" : "文件关联"}</span>{/if}
                {#if pkg.aptDependencies.length > 0}<span class="tag">APT ({pkg.aptDependencies.length})</span>{/if}
              </div>
            </button>
          {:else}
            <div class="empty-state">
              <PackageOpen size={38} />
              <strong>{en ? "No packages found" : "暂无匹配软件包"}</strong>
              <span>{en ? "Add or refresh a local / HTTP JSON package source." : "可在「软件源管理」中刷新本地源或添加 HTTP JSON 软件源。"}</span>
            </div>
          {/each}
        </div>
      {/if}
    {:else if section === "installed"}
      <header class="toolbar">
        <strong class="pane-title">{en ? "Installed Packages & Process Supervisor" : "已安装软件包与进程监管"}</strong>
        <button type="button" class="button" disabled={busy} onclick={() => void perform(refresh)}>
          <RefreshCw size={14} />{en ? "Refresh" : "刷新"}
        </button>
      </header>
      <div class="grid-wrap">
        <DataGrid rows={[...overview.installed]} columns={installedColumns} rowKey={(r) => r.appId} actionsTitle={en ? "Actions" : "操作"} actionsWidth="260px">
          {#snippet actions(row)}
            {#if onLaunchApp}
              <button class="table-row-action" onclick={() => onLaunchApp?.(row.appId)}>{en ? "Open" : "打开"}</button>
            {/if}
            {#if row.hasBackend}
              {#if row.runtimeState === "running"}
                <button class="table-row-action" onclick={() => void perform(async () => { await appStoreApi.controlRuntime(row.appId, "restart"); await refresh(); })}>
                  <RotateCw size={11} /> {en ? "Restart" : "重启"}
                </button>
                <button class="table-row-action" onclick={() => void perform(async () => { await appStoreApi.controlRuntime(row.appId, "stop"); await refresh(); })}>
                  <Square size={11} /> {en ? "Stop" : "休眠"}
                </button>
              {:else}
                <button class="table-row-action" onclick={() => void perform(async () => { await appStoreApi.controlRuntime(row.appId, "wake"); await refresh(); })}>
                  <Play size={11} /> {en ? "Wake" : "唤醒"}
                </button>
              {/if}
            {/if}
            <button class="table-row-action" onclick={() => openCapEditor(row)}>{en ? "Caps" : "授权"}</button>
            <button class="table-row-action danger" onclick={() => (uninstallTarget = row)}>{en ? "Uninstall" : "卸载"}</button>
          {/snippet}
        </DataGrid>
      </div>
    {:else if section === "sources"}
      <header class="toolbar">
        <strong class="pane-title">{en ? "Package Repository Sources (Local & HTTP JSON)" : "包源管理（本地目录与 HTTP GET JSON 软件源）"}</strong>
        <button type="button" class="button" onclick={() => void previewLocalRepo()}>
          <Database size={14} />{en ? "Preview Local index.json" : "查看本地 index.json"}
        </button>
        <button type="button" class="button primary" onclick={() => openSourceModal()}>
          <Plus size={14} />{en ? "Add Source" : "添加软件源"}
        </button>
      </header>
      <p class="hint-strip">
        {en
          ? "Local test repo API: GET /api/system/apps/local-repo/index.json — remote HTTP sources fetch JSON matching HarborRepositoryIndexDto."
          : "本地测试源索引地址：GET /api/system/apps/local-repo/index.json；远程源通过 HTTP GET 拉取标准 JSON 包源索引并校验 SHA-256 与签名。"}
      </p>
      <div class="grid-wrap">
        <DataGrid rows={[...overview.sources]} columns={sourceColumns} rowKey={(r) => r.id} actionsTitle={en ? "Actions" : "操作"} actionsWidth="210px">
          {#snippet actions(row)}
            <button class="table-row-action" onclick={() => void perform(async () => { await appStoreApi.refreshSource(row.id); await refresh(); }, en ? `Synced ${row.name}.` : `已刷新 ${row.name}。`)}>
              {en ? "Refresh" : "同步"}
            </button>
            <button class="table-row-action" onclick={() => openSourceModal(row)}>{en ? "Edit" : "编辑"}</button>
            {#if !row.isBuiltin}
              <button class="table-row-action danger" onclick={() => void perform(async () => { await appStoreApi.deleteSource(row.id); await refresh(); }, en ? "Source removed." : "已移除软件源。")}>
                {en ? "Delete" : "删除"}
              </button>
            {/if}
          {/snippet}
        </DataGrid>
      </div>
    {:else if section === "sideload"}
      <section class="card sideload-card">
        <h2>{en ? "Install Local .hpkg Archive" : "上传并安装本地 .hpkg 软件包"}</h2>
        <p class="muted">{en ? "Select a signed .hpkg file to verify signature, inspect widgets/file handlers, and check host APT dependencies before installing." : "选择已签名的 .hpkg 安装包，系统将自动完成签名校验、APT 依赖版本预检与能力审查。"}</p>
        <div class="upload-zone">
          <FileUp size={28} />
          <strong>{uploadFile ? uploadFile.name : (en ? "Choose a .hpkg package file" : "请选择 .hpkg 安装包文件")}</strong>
          <button type="button" class="button primary" onclick={() => fileInputEl?.click()}>
            {en ? "Select File" : "选择文件"}
          </button>
          <input bind:this={fileInputEl} type="file" accept=".hpkg" class="hidden" onchange={(e) => handleSelectUpload((e.currentTarget as HTMLInputElement).files)} />
        </div>

        {#if uploadPreflight}
          <div class="sub-card">
            <h3>{uploadPreflight.name} <span class="mono">v{uploadPreflight.version}</span></h3>
            <p class="muted">{uploadPreflight.description}</p>
            <div class="cap-checks">
              {#each uploadPreflight.capabilities as cap (cap)}
                <label class="cap-item"><input type="checkbox" value={cap} bind:group={uploadCaps} /><code class="mono">{cap}</code></label>
              {/each}
            </div>
            {#if uploadPreflight.aptDependencies.length > 0}
              <Switch bind:checked={uploadAutoApt} label={en ? "Auto-install missing APT dependencies" : "缺失时自动通过 APT 补齐依赖"} />
            {/if}
            <button type="button" class="button primary" disabled={busy || !uploadPreflight.signatureTrusted} onclick={() => void installUpload()}>
              <Download size={14} />{en ? "Confirm Install" : "确认安装"}
            </button>
          </div>
        {/if}
      </section>
    {:else}
      <header class="toolbar">
        <strong class="pane-title">{en ? "Trusted ECDSA P-256 Publishers" : "受信任的 .hpkg 发布者公钥"}</strong>
        <button type="button" class="button primary" onclick={() => { pubName = ""; pubPem = ""; pubModalOpen = true; }}>
          <Plus size={14} />{en ? "Trust Publisher" : "添加公钥"}
        </button>
      </header>
      <div class="grid-wrap">
        <DataGrid rows={[...overview.publishers]} columns={pubColumns} rowKey={(r) => r.keyId} actionsTitle={en ? "Actions" : "操作"} actionsWidth="150px">
          {#snippet actions(row)}
            <button class="table-row-action" onclick={() => void copyTextSafe(row.publicKeyPem)}>
              <Copy size={11} /> {en ? "Copy PEM" : "复制"}
            </button>
            {#if !row.isBuiltin}
              <button class="table-row-action danger" onclick={() => (pubToDelete = row)}>
                <Trash2 size={11} /> {en ? "Remove" : "移除"}
              </button>
            {/if}
          {/snippet}
        </DataGrid>
      </div>
    {/if}
  </main>

  <!-- Modals -->
  <FormModal open={sourceModalOpen} title={editingSourceId ? (en ? "Edit Package Source" : "编辑软件源") : (en ? "Add Package Source" : "添加软件源")} maximizable={false} onclose={() => (sourceModalOpen = false)} onconfirm={saveSource}>
    <div class="form-stack">
      <label class="field"><span>{en ? "Source Name" : "名称"}</span><input type="text" bind:value={srcName} placeholder="My Harbor Repo" /></label>
      <label class="field">
        <span>{en ? "Source Type" : "类型"}</span>
        <select bind:value={srcKind}>
          <option value="http">{en ? "Remote HTTP/HTTPS JSON Index" : "远程 HTTP/HTTPS JSON 包源"}</option>
          <option value="local">{en ? "Local Directory" : "本地目录"}</option>
        </select>
      </label>
      <label class="field"><span>{en ? "Index URL / Directory Path" : "索引 URL 或本地目录路径"}</span><input type="text" bind:value={srcUrl} placeholder="http://127.0.0.1:9000/index.json" /></label>
      <Switch bind:checked={srcEnabled} label={en ? "Enabled" : "启用该软件源"} />
    </div>
  </FormModal>

  <FormModal open={indexPreviewOpen} title={en ? "Local Repository index.json" : "本地包源 index.json 预览"} confirmLabel={en ? "Close" : "关闭"} cancelLabel="" onclose={() => (indexPreviewOpen = false)} onconfirm={() => (indexPreviewOpen = false)}>
    <pre class="json-pre">{indexPreviewJson}</pre>
  </FormModal>

  <FormModal open={capApp !== null} title={capApp ? `${capApp.name}` : ""} maximizable={false} onclose={() => (capApp = null)} onconfirm={saveCaps}>
    {#if capApp}
      <div class="form-stack">
        <Switch bind:checked={capEnabled} label={en ? "Enable application" : "启用此软件"} />
        <div class="cap-checks">
          {#each capApp.requestedCapabilities as cap (cap)}
            <label class="cap-item"><input type="checkbox" value={cap} bind:group={capGrants} /><code class="mono">{cap}</code></label>
          {/each}
        </div>
      </div>
    {/if}
  </FormModal>

  <FormModal open={uninstallTarget !== null} title={en ? "Uninstall Package" : "卸载软件包"} confirmLabel={en ? "Uninstall" : "确认卸载"} maximizable={false} onclose={() => (uninstallTarget = null)} onconfirm={confirmUninstall}>
    {#if uninstallTarget}
      <p>{en ? `Uninstall "${uninstallTarget.name}"? Its desktop widgets, file handlers, and cached app data will be unregistered and removed.` : `确认卸载「${uninstallTarget.name}」吗？其注册的桌面小组件、文件右键关联与缓存数据将一并反注册清理。`}</p>
    {/if}
  </FormModal>

  <FormModal open={pubModalOpen} title={en ? "Trust Publisher Key" : "添加受信任发布者公钥"} maximizable={false} onclose={() => (pubModalOpen = false)} onconfirm={async () => { await perform(async () => { await appStoreApi.trustPublisher(pubName.trim(), pubPem.trim()); pubModalOpen = false; await refresh(); }, en ? "Publisher trusted." : "发布者公钥已信任。"); }}>
    <div class="form-stack">
      <label class="field"><span>{en ? "Publisher Name" : "发布者名称"}</span><input type="text" bind:value={pubName} /></label>
      <label class="field"><span>{en ? "ECDSA P-256 Public Key (PEM)" : "ECDSA P-256 公钥 PEM"}</span><textarea rows="6" bind:value={pubPem}></textarea></label>
    </div>
  </FormModal>

  <FormModal open={pubToDelete !== null} title={en ? "Remove Publisher" : "移除发布者公钥"} confirmLabel={en ? "Remove" : "确认移除"} maximizable={false} onclose={() => (pubToDelete = null)} onconfirm={async () => { const id = pubToDelete!.keyId; await perform(async () => { await appStoreApi.removePublisher(id); pubToDelete = null; await refresh(); }); }}>
    <p>{en ? "Remove this trusted publisher key?" : "确定移除该受信任发布者公钥？"}</p>
  </FormModal>
</div>

<style>
  .store-shell { display: grid; grid-template-columns: 206px minmax(0, 1fr); height: 100%; background: var(--canvas); }
  .store-nav { display: flex; flex-direction: column; gap: 4px; padding: 14px 10px; background: var(--surface-muted); border-right: 1px solid var(--border); }
  .store-brand { display: flex; align-items: center; gap: 10px; padding: 4px 8px 14px; margin-bottom: 6px; border-bottom: 1px solid var(--border); color: var(--accent); }
  .store-brand div { display: grid; }
  .store-brand strong { font-size: 14px; color: var(--text-strong); }
  .store-brand span { font-size: 11px; color: var(--text-subtle); }
  .nav-btn { display: flex; align-items: center; gap: 9px; height: 34px; padding: 0 10px; border: none; border-radius: 6px; background: transparent; color: var(--text); font-size: 13px; text-align: left; cursor: pointer; }
  .nav-btn:hover { background: var(--control-hover); }
  .nav-btn.active { background: var(--accent-soft); color: var(--accent); font-weight: 500; }
  .count { margin-left: auto; font-size: 11px; padding: 1px 6px; border-radius: 10px; background: var(--surface-subtle); color: var(--text-muted); }

  .store-main { display: flex; flex-direction: column; min-width: 0; min-height: 0; padding: 14px 18px; gap: 12px; overflow: hidden; }
  .toolbar { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
  .pane-title { margin-right: auto; font-size: 15px; color: var(--text-strong); }
  .search-box { display: flex; align-items: center; gap: 8px; flex: 1; min-width: 180px; padding: 0 10px; background: var(--control); border: 1px solid var(--border-strong); border-radius: 5px; color: var(--text-muted); }
  .search-box input { border: none; background: transparent; box-shadow: none; }
  .src-select { width: auto; min-width: 150px; }
  .banner { display: flex; align-items: center; gap: 6px; padding: 8px 12px; border-radius: 6px; font-size: 12px; }
  .banner.err { background: var(--danger-soft); color: var(--danger); }
  .banner.ok { background: var(--success-soft); color: var(--success); }
  .apt-log { background: var(--surface-muted); border: 1px solid var(--border); border-radius: 6px; padding: 8px 12px; font-size: 12px; }
  .apt-log pre { max-height: 120px; overflow: auto; font-family: var(--font-mono); font-size: 11px; margin: 6px 0 0; }
  .hint-strip { margin: 0; padding: 7px 10px; border-radius: 6px; background: var(--surface-subtle); font-size: 12px; color: var(--text-muted); }

  .pkg-grid { flex: 1; display: grid; grid-template-columns: repeat(auto-fill, minmax(260px, 1fr)); align-content: start; gap: 12px; overflow-y: auto; }
  .pkg-card { display: flex; flex-direction: column; gap: 10px; padding: 14px; text-align: left; background: var(--surface); border: 1px solid var(--border); border-radius: 10px; box-shadow: var(--shadow-soft); cursor: pointer; transition: border-color 120ms ease; }
  .pkg-card:hover { border-color: var(--accent); }
  .pkg-top { display: flex; align-items: center; gap: 10px; }
  .pkg-ico { display: flex; align-items: center; justify-content: center; width: 44px; height: 44px; border-radius: 10px; background: var(--accent-soft); color: var(--accent); flex: none; }
  .pkg-meta { display: grid; flex: 1; min-width: 0; }
  .pkg-meta strong { font-size: 14px; color: var(--text-strong); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .pkg-meta span { font-size: 11px; color: var(--text-subtle); }
  .pkg-desc { margin: 0; font-size: 12px; color: var(--text-muted); line-height: 1.45; display: -webkit-box; -webkit-line-clamp: 2; line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; }
  .pkg-tags { display: flex; flex-wrap: wrap; gap: 5px; }
  .tag, .badge { display: inline-flex; align-items: center; gap: 3px; padding: 2px 7px; border-radius: 4px; font-size: 10px; font-weight: 600; background: var(--surface-subtle); color: var(--text-muted); }
  .tag.ok, .badge.ok { background: var(--success-soft); color: var(--success); }
  .tag.bad, .badge.bad { background: var(--danger-soft); color: var(--danger); }
  .badge.warn { background: var(--warning-soft); color: var(--warning); }

  .detail-pane { flex: 1; display: flex; flex-direction: column; gap: 14px; overflow-y: auto; }
  .detail-head { display: flex; align-items: center; gap: 12px; }
  .icon-btn { width: 32px; padding: 0; }
  .detail-icon { display: flex; align-items: center; justify-content: center; width: 52px; height: 52px; border-radius: 12px; background: var(--accent-soft); color: var(--accent); }
  .detail-title { flex: 1; min-width: 0; }
  .detail-title h2 { margin: 0; font-size: 18px; color: var(--text-strong); }
  .detail-title p { margin: 2px 0 0; font-size: 12px; color: var(--text-muted); }
  .detail-actions { display: flex; gap: 8px; }
  .detail-desc { margin: 0; padding: 12px 14px; border-radius: 8px; background: var(--surface); border: 1px solid var(--border); font-size: 13px; }
  .fact-grid { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 10px; }
  .fact-grid div { display: grid; gap: 3px; padding: 10px 12px; border-radius: 8px; background: var(--surface); border: 1px solid var(--border); font-size: 12px; }
  .fact-grid span { color: var(--text-subtle); font-size: 11px; }
  .fact-grid strong.ok { color: var(--success); }
  .fact-grid strong.bad { color: var(--danger); }
  .two-pane { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; }
  .sub-card { display: grid; gap: 10px; padding: 14px; border-radius: 8px; background: var(--surface); border: 1px solid var(--border); }
  .sub-card h3 { display: flex; align-items: center; gap: 6px; margin: 0; font-size: 13px; color: var(--text-strong); }
  .dep-list { display: grid; gap: 6px; }
  .dep-row, .ext-row { display: flex; align-items: center; gap: 8px; justify-content: space-between; font-size: 12px; padding: 6px 8px; border-radius: 5px; background: var(--surface-muted); }
  .dep-ver { color: var(--text-subtle); margin-left: auto; }
  .cap-checks { display: flex; flex-wrap: wrap; gap: 8px; }
  .cap-item { display: inline-flex; align-items: center; gap: 6px; padding: 6px 10px; border: 1px solid var(--border); border-radius: 5px; background: var(--surface-muted); font-size: 12px; cursor: pointer; }
  .grid-wrap { flex: 1; min-height: 0; }
  .card { display: grid; gap: 12px; padding: 18px; border-radius: 8px; background: var(--surface); border: 1px solid var(--border); }
  .upload-zone { display: flex; flex-direction: column; align-items: center; gap: 10px; padding: 36px; border: 2px dashed var(--border-strong); border-radius: 10px; color: var(--text-muted); }
  .hidden { display: none; }
  .empty-state { grid-column: 1 / -1; display: grid; place-items: center; gap: 8px; padding: 60px 16px; color: var(--text-subtle); text-align: center; }
  .muted { margin: 0; font-size: 12px; color: var(--text-muted); }
  .mono { font-family: var(--font-mono); }
  .form-stack { display: grid; gap: 12px; min-width: min(440px, 80vw); }
  .field { display: grid; gap: 5px; font-size: 12px; color: var(--text-muted); }
  .json-pre { max-height: 55vh; min-width: min(560px, 80vw); overflow: auto; padding: 12px; background: var(--surface-muted); border-radius: 6px; font-family: var(--font-mono); font-size: 11px; }
</style>
