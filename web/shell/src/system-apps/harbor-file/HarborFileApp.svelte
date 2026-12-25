<script lang="ts">
  import { untrack } from "svelte";
  import { formatDesktopDateTime, type HarborLaunchIntent } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { AppIcon, DataGrid, FormModal, Switch, fluentEnter, type DataGridColumn } from "@harbor/ui";
  import {
    Archive,
    ArrowUp,
    Database,
    Download,
    ExternalLink,
    FileCode2,
    FilePlus,
    FileText,
    Folder,
    FolderOpen,
    FolderPlus,
    HardDrive,
    LayoutGrid,
    List,
    Pencil,
    RefreshCw,
    Search,
    Trash2,
    Upload,
  } from "@lucide/svelte";
  import type { DesktopCatalogItemDto } from "../../core/api";
  import { matchFileHandlers, type MatchedFileHandler } from "../../core/desktop/fileHandlers";
  import {
    hostApi,
    type FileEntryDto,
    type StorageBucketDto,
    type StorageBucketInput,
  } from "../../core/hostApi";
  import { t } from "../../i18n/messages";

  interface Props {
    catalog?: readonly DesktopCatalogItemDto[];
    onLaunchIntent?: (appId: string, intent: HarborLaunchIntent) => void;
  }

  let { catalog = [], onLaunchIntent }: Props = $props();

  const en = $derived(harborEnv.locale === "en-US");
  let activeTab = $state<"workspace" | "buckets">("workspace");
  let viewMode = $state<"list" | "grid">("list");
  let currentPath = $state("");
  let rootPath = $state("");
  let searchQuery = $state("");
  let dragOver = $state(false);
  let entries = $state.raw<FileEntryDto[]>([]);
  let buckets = $state.raw<StorageBucketDto[]>([]);
  let busy = $state(false);
  let error = $state("");
  let selectedPath = $state<string | null>(null);

  // Context menu state
  let ctxMenu = $state<{ x: number; y: number; entry: FileEntryDto } | null>(null);
  let ctxEl = $state<HTMLElement | null>(null);
  let ctxPos = $state<{ left: number; top: number }>({ left: 0, top: 0 });

  // Workspace modals
  let folderModalOpen = $state(false);
  let newFolderName = $state("");

  let renameModalOpen = $state(false);
  let renameSource = $state("");
  let renameTarget = $state("");

  let propsModalEntry = $state<FileEntryDto | null>(null);

  let editorOpen = $state(false);
  let editorPath = $state("");
  let editorContent = $state("");
  let editorIsNew = $state(false);

  let uploadInputEl: HTMLInputElement | undefined = $state();

  // Bucket modal
  let bucketModalOpen = $state(false);
  let editingBucketId = $state<string | null>(null);
  let bName = $state("");
  let bProvider = $state("s3");
  let bEndpoint = $state("https://s3.amazonaws.com");
  let bBucketName = $state("");
  let bRegion = $state("auto");
  let bAccessKey = $state("");
  let bSecretRef = $state("");
  let bPrefix = $state("");
  let bEnabled = $state(true);

  const breadcrumbs = $derived.by(() => {
    const parts = currentPath ? currentPath.split("/").filter(Boolean) : [];
    const out: Array<{ label: string; path: string }> = [{ label: en ? "Workspace" : "工作空间", path: "" }];
    let acc = "";
    for (const part of parts) {
      acc = acc ? `${acc}/${part}` : part;
      out.push({ label: part, path: acc });
    }
    return out;
  });

  const filteredEntries = $derived.by(() => {
    const q = searchQuery.trim().toLowerCase();
    if (!q) return entries;
    return entries.filter((e) => e.name.toLowerCase().includes(q));
  });

  const matchedCtxHandlers = $derived<MatchedFileHandler[]>(
    ctxMenu ? matchFileHandlers(catalog, ctxMenu.entry.name, ctxMenu.entry.isDirectory) : [],
  );

  $effect(() => {
    if (!ctxMenu) return;
    const rawX = ctxMenu.x;
    const rawY = ctxMenu.y;
    const el = ctxEl;
    if (!el) {
      ctxPos = { left: rawX, top: rawY };
      return;
    }
    const r = el.getBoundingClientRect();
    const w = r.width || 220;
    const h = r.height || 260;
    ctxPos = {
      left: rawX + w > window.innerWidth - 8 ? Math.max(8, window.innerWidth - w - 8) : Math.max(8, rawX),
      top: rawY + h > window.innerHeight - 54 ? Math.max(8, window.innerHeight - h - 54) : Math.max(8, rawY),
    };
  });

  function formatBytes(bytes: number): string {
    if (bytes <= 0) return "0 B";
    const units = ["B", "KB", "MB", "GB", "TB"];
    const idx = Math.min(units.length - 1, Math.floor(Math.log(bytes) / Math.log(1024)));
    const val = bytes / 1024 ** idx;
    return `${val >= 10 || idx === 0 ? val.toFixed(0) : val.toFixed(1)} ${units[idx]}`;
  }

  const textExtensions = new Set([
    "", ".txt", ".md", ".json", ".jsonc", ".yaml", ".yml", ".toml", ".ini", ".conf",
    ".cfg", ".env", ".sh", ".sql", ".xml", ".html", ".css", ".js", ".ts", ".svelte",
    ".cs", ".py", ".go", ".rs", ".log", ".csv",
  ]);

  function isEditableText(row: FileEntryDto): boolean {
    return !row.isDirectory && row.sizeBytes <= 4 * 1024 * 1024 && textExtensions.has(row.extension.toLowerCase());
  }

  function fullHostPath(rel: string): string {
    const cleanRoot = rootPath.replace(/\/+$/, "");
    const cleanRel = rel.replace(/^\/+/, "");
    return cleanRel ? `${cleanRoot}/${cleanRel}` : cleanRoot;
  }

  const bucketColumns = $derived<DataGridColumn<StorageBucketDto>[]>([
    { key: "name", title: t("files.bucket.name") },
    { key: "provider", title: t("files.bucket.provider"), width: "90px", render: (row) => row.provider.toUpperCase() },
    { key: "bucketName", title: t("files.bucket.bucketName"), width: "150px" },
    { key: "endpoint", title: t("files.bucket.endpoint") },
    { key: "enabled", title: en ? "State" : "状态", width: "92px", render: (row) => (row.enabled ? t("common.enabled") : t("common.disabled")) },
  ]);

  $effect(() => {
    untrack(() => {
      void loadFiles("");
      void loadBuckets();
    });
  });

  async function runGuarded(work: () => Promise<void>) {
    if (busy) return;
    busy = true;
    error = "";
    try {
      await work();
    } catch (err) {
      error = err instanceof Error ? err.message : en ? "Operation failed" : "操作失败";
    } finally {
      busy = false;
    }
  }

  async function loadFiles(targetPath = currentPath) {
    await runGuarded(async () => {
      const res = await hostApi.listFiles(targetPath);
      currentPath = res.currentPath;
      rootPath = res.rootPath;
      entries = res.items;
    });
  }

  async function loadBuckets() {
    try {
      const res = await hostApi.listBuckets();
      buckets = res.items;
    } catch (err) {
      error = err instanceof Error ? err.message : "";
    }
  }

  function goUp() {
    if (!currentPath) return;
    const idx = currentPath.lastIndexOf("/");
    void loadFiles(idx < 0 ? "" : currentPath.slice(0, idx));
  }

  function joinRel(name: string): string {
    const trimmed = name.trim().replace(/^\/+|\/+$/g, "");
    return currentPath ? `${currentPath}/${trimmed}` : trimmed;
  }

  function openEntry(entry: FileEntryDto) {
    if (entry.isDirectory) {
      void loadFiles(entry.relativePath);
    } else if (isEditableText(entry)) {
      void openEditor(entry);
    } else {
      propsModalEntry = entry;
    }
  }

  async function openWithHandler(entry: FileEntryDto, match: MatchedFileHandler) {
    ctxMenu = null;
    if (!onLaunchIntent) return;
    const absPath = fullHostPath(entry.relativePath);
    let contentPreview: string | undefined;
    if (!entry.isDirectory && isEditableText(entry) && entry.sizeBytes <= 65536) {
      try {
        const fileRes = await hostApi.readFileText(entry.relativePath);
        contentPreview = fileRes.content;
      } catch {
        contentPreview = undefined;
      }
    }
    onLaunchIntent(match.appId, {
      kind: entry.isDirectory ? "open-directory" : match.handler.id === "sideload-hpkg" ? "sideload-hpkg" : "open-file",
      actionId: match.handler.id,
      path: absPath,
      isDirectory: entry.isDirectory,
      contentPreview,
      params: { relativePath: entry.relativePath, name: entry.name },
    });
  }

  async function submitNewFolder() {
    if (!newFolderName.trim()) return;
    await runGuarded(async () => {
      await hostApi.createDirectory(joinRel(newFolderName));
      folderModalOpen = false;
      newFolderName = "";
      const res = await hostApi.listFiles(currentPath);
      entries = res.items;
    });
  }

  function openNewFile() {
    editorIsNew = true;
    editorPath = joinRel(en ? "untitled.txt" : "新建文本.txt");
    editorContent = "";
    editorOpen = true;
  }

  async function openEditor(row: FileEntryDto) {
    await runGuarded(async () => {
      const res = await hostApi.readFileText(row.relativePath);
      editorIsNew = false;
      editorPath = res.relativePath;
      editorContent = res.content;
      editorOpen = true;
    });
  }

  async function saveEditor() {
    if (!editorPath.trim()) return;
    await runGuarded(async () => {
      await hostApi.saveFileText(editorPath.trim(), editorContent);
      editorOpen = false;
      const res = await hostApi.listFiles(currentPath);
      entries = res.items;
    });
  }

  function openRename(row: FileEntryDto) {
    renameSource = row.relativePath;
    renameTarget = row.name;
    renameModalOpen = true;
  }

  async function submitRename() {
    if (!renameTarget.trim() || renameTarget.trim() === renameSource.split("/").pop()) {
      renameModalOpen = false;
      return;
    }
    await runGuarded(async () => {
      await hostApi.renameFile(renameSource, renameTarget.trim());
      renameModalOpen = false;
      const res = await hostApi.listFiles(currentPath);
      entries = res.items;
    });
  }

  async function removeEntry(row: FileEntryDto) {
    await runGuarded(async () => {
      await hostApi.deleteFileEntry(row.relativePath);
      const res = await hostApi.listFiles(currentPath);
      entries = res.items;
    });
  }

  async function zipEntry(row: FileEntryDto) {
    await runGuarded(async () => {
      await hostApi.zipEntry(row.relativePath, `${row.relativePath}.zip`);
      const res = await hostApi.listFiles(currentPath);
      entries = res.items;
    });
  }

  async function unzipEntry(row: FileEntryDto) {
    await runGuarded(async () => {
      const outDir = row.relativePath.replace(/\.zip$/i, "") || `${row.relativePath}_unzipped`;
      await hostApi.unzipArchive(row.relativePath, outDir);
      const res = await hostApi.listFiles(currentPath);
      entries = res.items;
    });
  }

  async function uploadFiles(fileList: FileList | null) {
    if (!fileList || fileList.length === 0) return;
    await runGuarded(async () => {
      for (const file of Array.from(fileList)) {
        const buffer = new Uint8Array(await file.arrayBuffer());
        let binary = "";
        for (let i = 0; i < buffer.length; i += 0x8000) {
          binary += String.fromCharCode(...buffer.subarray(i, i + 0x8000));
        }
        await hostApi.uploadFileBase64(currentPath, file.name, btoa(binary));
      }
      if (uploadInputEl) uploadInputEl.value = "";
      const res = await hostApi.listFiles(currentPath);
      entries = res.items;
    });
  }

  function downloadEntry(row: FileEntryDto) {
    const a = document.createElement("a");
    a.href = hostApi.downloadUrl(row.relativePath);
    a.download = row.name;
    document.body.appendChild(a);
    a.click();
    a.remove();
  }

  function openBucketCreate() {
    editingBucketId = null;
    bName = ""; bProvider = "s3"; bEndpoint = "https://s3.amazonaws.com"; bBucketName = "";
    bRegion = "auto"; bAccessKey = ""; bSecretRef = ""; bPrefix = ""; bEnabled = true;
    bucketModalOpen = true;
  }

  function openBucketEdit(row: StorageBucketDto) {
    editingBucketId = row.id;
    bName = row.name; bProvider = row.provider; bEndpoint = row.endpoint; bBucketName = row.bucketName;
    bRegion = row.region; bAccessKey = row.accessKeyId; bSecretRef = row.secretKeyRef ?? ""; bPrefix = row.prefix; bEnabled = row.enabled;
    bucketModalOpen = true;
  }

  async function submitBucket() {
    const payload: StorageBucketInput = {
      name: bName.trim(),
      provider: bProvider.trim().toLowerCase(),
      endpoint: bEndpoint.trim(),
      bucketName: bBucketName.trim(),
      region: bRegion.trim() || "auto",
      accessKeyId: bAccessKey.trim(),
      secretKeyRef: bSecretRef.trim() || null,
      prefix: bPrefix.trim(),
      enabled: bEnabled,
    };
    await runGuarded(async () => {
      if (editingBucketId) await hostApi.updateBucket(editingBucketId, payload);
      else await hostApi.createBucket(payload);
      bucketModalOpen = false;
      await loadBuckets();
    });
  }

  async function removeBucket(row: StorageBucketDto) {
    await runGuarded(async () => {
      await hostApi.deleteBucket(row.id);
      await loadBuckets();
    });
  }
</script>

<div class="file-shell">
  <!-- Left Explorer Sidebar -->
  <aside class="file-sidebar">
    <div class="sb-section">
      <span class="sb-label">{en ? "Locations" : "位置"}</span>
      <button
        type="button"
        class={["sb-item", { active: activeTab === "workspace" && currentPath === "" }]}
        onclick={() => { activeTab = "workspace"; void loadFiles(""); }}
      >
        <HardDrive size={15} />
        <span>{en ? "Workspace Root" : "工作空间根目录"}</span>
      </button>
      <button
        type="button"
        class={["sb-item", { active: activeTab === "buckets" }]}
        onclick={() => { activeTab = "buckets"; void loadBuckets(); }}
      >
        <Database size={15} />
        <span>{t("files.tab.buckets")}</span>
      </button>
    </div>

    {#if activeTab === "workspace"}
      <div class="sb-section">
        <span class="sb-label">{en ? "Folders Here" : "当前子目录"}</span>
        {#each entries.filter((e) => e.isDirectory).slice(0, 14) as dir (dir.relativePath)}
          <button
            type="button"
            class="sb-item"
            onclick={() => void loadFiles(dir.relativePath)}
          >
            <Folder size={14} />
            <span class="ellipsis">{dir.name}</span>
          </button>
        {:else}
          <span class="sb-empty">{en ? "No subfolders" : "无子目录"}</span>
        {/each}
      </div>
    {:else if buckets.length > 0}
      <div class="sb-section">
        <span class="sb-label">{en ? "Configured Buckets" : "已配置存储桶"}</span>
        {#each buckets.slice(0, 10) as b (b.id)}
          <button type="button" class="sb-item" onclick={() => openBucketEdit(b)}>
            <Database size={14} />
            <span class="ellipsis">{b.name}</span>
          </button>
        {/each}
      </div>
    {/if}

    <div class="sb-footer">
      <span class="sb-hint">
        {en ? "Right-click any file or folder for app Open With actions." : "右键文件或文件夹可调用已注册应用的打开方式。"}
      </span>
    </div>
  </aside>

  <!-- Main Pane -->
  <section
    class={["file-main", { "drag-over": dragOver }]}
    ondragover={(e) => {
      if (activeTab === "workspace") {
        e.preventDefault();
        dragOver = true;
      }
    }}
    ondragleave={() => (dragOver = false)}
    ondrop={(e) => {
      e.preventDefault();
      dragOver = false;
      if (activeTab === "workspace") void uploadFiles(e.dataTransfer?.files ?? null);
    }}
    aria-label="Harbor File workspace"
  >
    {#if activeTab === "workspace"}
      <header class="toolbar">
        <button type="button" class="button icon-btn" disabled={!currentPath || busy} onclick={goUp} title={en ? "Up" : "上一级"}>
          <ArrowUp size={14} />
        </button>

        <nav class="breadcrumbs" aria-label="Breadcrumb">
          {#each breadcrumbs as crumb, idx (crumb.path)}
            {#if idx > 0}<span class="bc-sep">/</span>{/if}
            <button type="button" class="bc-btn" onclick={() => void loadFiles(crumb.path)}>
              {crumb.label}
            </button>
          {/each}
        </nav>

        <label class="search-wrap">
          <Search size={13} />
          <input type="search" bind:value={searchQuery} placeholder={en ? "Filter…" : "筛选…"} />
        </label>

        <div class="view-toggle">
          <button type="button" class={["vt-btn", { active: viewMode === "list" }]} onclick={() => (viewMode = "list")} title={en ? "List" : "列表"}>
            <List size={14} />
          </button>
          <button type="button" class={["vt-btn", { active: viewMode === "grid" }]} onclick={() => (viewMode = "grid")} title={en ? "Grid" : "网格"}>
            <LayoutGrid size={14} />
          </button>
        </div>

        <button type="button" class="button" onclick={() => { newFolderName = ""; folderModalOpen = true; }}>
          <FolderPlus size={14} />{en ? "Folder" : "新建文件夹"}
        </button>
        <button type="button" class="button" onclick={openNewFile}>
          <FilePlus size={14} />{en ? "File" : "新建文件"}
        </button>
        <button type="button" class="button primary" onclick={() => uploadInputEl?.click()}>
          <Upload size={14} />{en ? "Upload" : "上传"}
        </button>
        <button type="button" class="button icon-btn" disabled={busy} onclick={() => void loadFiles(currentPath)} title={en ? "Refresh" : "刷新"}>
          <RefreshCw size={14} />
        </button>
        <input bind:this={uploadInputEl} type="file" multiple class="hidden-input" onchange={(e) => void uploadFiles((e.currentTarget as HTMLInputElement).files)} />
      </header>

      {#if error}<div class="err-bar" role="alert">{error}</div>{/if}

      {#if viewMode === "list"}
        <div class="list-wrap">
          <table class="explorer-table tabular-nums">
            <thead>
              <tr>
                <th>{t("files.col.name")}</th>
                <th style="width: 108px;">{t("files.col.type")}</th>
                <th style="width: 102px; text-align: right;">{t("files.col.size")}</th>
                <th style="width: 176px;">{t("files.col.modified")}</th>
              </tr>
            </thead>
            <tbody>
              {#each filteredEntries as row (row.relativePath)}
                <tr
                  class={{ selected: selectedPath === row.relativePath }}
                  onclick={() => (selectedPath = row.relativePath)}
                  ondblclick={() => openEntry(row)}
                  oncontextmenu={(e) => {
                    e.preventDefault();
                    selectedPath = row.relativePath;
                    ctxMenu = { x: e.clientX, y: e.clientY, entry: row };
                  }}
                >
                  <td class="name-cell">
                    {#if row.isDirectory}
                      <Folder size={16} class="ico-dir" />
                    {:else if isEditableText(row)}
                      <FileCode2 size={16} class="ico-code" />
                    {:else}
                      <FileText size={16} class="ico-file" />
                    {/if}
                    <span>{row.name}</span>
                  </td>
                  <td class="muted">{row.isDirectory ? t("files.type.dir") : row.extension || t("files.type.file")}</td>
                  <td class="muted" style="text-align: right;">{row.isDirectory ? "—" : formatBytes(row.sizeBytes)}</td>
                  <td class="muted">{formatDesktopDateTime(row.modifiedAtMs, harborEnv.locale, harborEnv.timeZoneId)}</td>
                </tr>
              {:else}
                <tr>
                  <td colspan="4" class="empty-cell">
                    {busy ? (en ? "Loading…" : "正在加载…") : (en ? "Empty directory (drop files here to upload)" : "目录为空（可拖拽文件到此处上传）")}
                  </td>
                </tr>
              {/each}
            </tbody>
          </table>
        </div>
      {:else}
        <div class="grid-wrap">
          {#each filteredEntries as row (row.relativePath)}
            <button
              type="button"
              class={["grid-card", { selected: selectedPath === row.relativePath }]}
              onclick={() => (selectedPath = row.relativePath)}
              ondblclick={() => openEntry(row)}
              oncontextmenu={(e) => {
                e.preventDefault();
                selectedPath = row.relativePath;
                ctxMenu = { x: e.clientX, y: e.clientY, entry: row };
              }}
            >
              <div class="gc-icon">
                {#if row.isDirectory}
                  <Folder size={30} />
                {:else if isEditableText(row)}
                  <FileCode2 size={28} />
                {:else}
                  <FileText size={28} />
                {/if}
              </div>
              <span class="gc-name">{row.name}</span>
            </button>
          {/each}
        </div>
      {/if}

      <footer class="status-strip tabular-nums">
        <span>{filteredEntries.length} {en ? "items" : "项"}</span>
        <span class="mono">{fullHostPath(currentPath)}</span>
      </footer>
    {:else}
      <header class="toolbar">
        <strong class="pane-title">{t("files.tab.buckets")}</strong>
        <button type="button" class="button primary" onclick={openBucketCreate}>{en ? "Add Bucket" : "新建存储桶"}</button>
        <button type="button" class="button icon-btn" onclick={() => void loadBuckets()}><RefreshCw size={14} /></button>
      </header>
      {#if error}<div class="err-bar" role="alert">{error}</div>{/if}
      <div class="bucket-grid-wrap">
        <DataGrid rows={buckets} columns={bucketColumns} rowKey={(r) => r.id} actionsTitle={t("common.actions")} actionsWidth="140px">
          {#snippet actions(row)}
            <button class="table-row-action" onclick={() => openBucketEdit(row)}>{t("common.edit")}</button>
            <button class="table-row-action danger" onclick={() => void removeBucket(row)}>{t("common.delete")}</button>
          {/snippet}
        </DataGrid>
      </div>
    {/if}
  </section>

  <!-- Right-Click Context Menu with Dynamic App File/Folder Handlers -->
  {#if ctxMenu}
    <!-- svelte-ignore a11y_click_events_have_key_events -->
    <div class="ctx-back" role="presentation" onclick={() => (ctxMenu = null)} oncontextmenu={(e) => { e.preventDefault(); ctxMenu = null; }}></div>
    <div
      bind:this={ctxEl}
      class="lf-ctx acrylic"
      role="menu"
      style={`left: ${ctxPos.left}px; top: ${ctxPos.top}px;`}
      {@attach fluentEnter({ y: 4, scale: 0.97, duration: 0.14 })}
    >
      <button type="button" role="menuitem" class="ctx-btn" onclick={() => { const t = ctxMenu!.entry; ctxMenu = null; openEntry(t); }}>
        <FolderOpen size={14} />
        <span>{ctxMenu.entry.isDirectory ? (en ? "Open folder" : "打开文件夹") : (en ? "Open / Edit" : "打开 / 编辑")}</span>
      </button>

      {#if matchedCtxHandlers.length > 0}
        <div class="ctx-sep"></div>
        <span class="ctx-label">{en ? "Open With (Registered Apps)" : "打开方式（已注册软件）"}</span>
        {#each matchedCtxHandlers as match (`${match.appId}:${match.handler.id}`)}
          <button type="button" role="menuitem" class="ctx-btn handler" onclick={() => void openWithHandler(ctxMenu!.entry, match)}>
            <AppIcon icon={match.handler.icon || match.appIcon} size={14} />
            <span>{match.handler.name}</span>
            <ExternalLink size={11} class="ext-ico" />
          </button>
        {/each}
      {/if}

      <div class="ctx-sep"></div>
      <button type="button" role="menuitem" class="ctx-btn" onclick={() => { const t = ctxMenu!.entry; ctxMenu = null; openRename(t); }}>
        <Pencil size={14} /><span>{en ? "Rename / Move" : "重命名 / 移动"}</span>
      </button>
      {#if !ctxMenu.entry.isDirectory}
        <button type="button" role="menuitem" class="ctx-btn" onclick={() => { const t = ctxMenu!.entry; ctxMenu = null; downloadEntry(t); }}>
          <Download size={14} /><span>{en ? "Download" : "下载"}</span>
        </button>
      {/if}
      <button type="button" role="menuitem" class="ctx-btn" onclick={() => { const t = ctxMenu!.entry; ctxMenu = null; void zipEntry(t); }}>
        <Archive size={14} /><span>{en ? "Compress (.zip)" : "压缩为 ZIP"}</span>
      </button>
      {#if !ctxMenu.entry.isDirectory && ctxMenu.entry.extension.toLowerCase() === ".zip"}
        <button type="button" role="menuitem" class="ctx-btn" onclick={() => { const t = ctxMenu!.entry; ctxMenu = null; void unzipEntry(t); }}>
          <Archive size={14} /><span>{en ? "Extract here" : "解压到当前目录"}</span>
        </button>
      {/if}
      <div class="ctx-sep"></div>
      <button type="button" role="menuitem" class="ctx-btn" onclick={() => { const t = ctxMenu!.entry; ctxMenu = null; propsModalEntry = t; }}>
        <FileText size={14} /><span>{en ? "Properties" : "属性"}</span>
      </button>
      <button type="button" role="menuitem" class="ctx-btn danger" onclick={() => { const t = ctxMenu!.entry; ctxMenu = null; void removeEntry(t); }}>
        <Trash2 size={14} /><span>{en ? "Delete" : "删除"}</span>
      </button>
    </div>
  {/if}

  <!-- Modals -->
  <FormModal open={folderModalOpen} title={en ? "New Folder" : "新建文件夹"} maximizable={false} onclose={() => (folderModalOpen = false)} onconfirm={submitNewFolder}>
    <label class="field"><span>{en ? "Folder Name" : "文件夹名称"}</span><input type="text" bind:value={newFolderName} /></label>
  </FormModal>

  <FormModal open={renameModalOpen} title={en ? "Rename" : "重命名"} maximizable={false} onclose={() => (renameModalOpen = false)} onconfirm={submitRename}>
    <label class="field"><span>{en ? "New Name" : "新名称"}</span><input type="text" bind:value={renameTarget} /></label>
  </FormModal>

  <FormModal open={editorOpen} title={editorIsNew ? (en ? "New File" : "新建文件") : editorPath} confirmLabel={t("common.save")} onclose={() => (editorOpen = false)} onconfirm={saveEditor}>
    <div class="editor-box">
      {#if editorIsNew}
        <label class="field"><span>{en ? "Relative Path" : "相对路径"}</span><input type="text" bind:value={editorPath} /></label>
      {/if}
      <textarea class="code-area" bind:value={editorContent} rows="14"></textarea>
    </div>
  </FormModal>

  <FormModal open={propsModalEntry !== null} title={en ? "Properties" : "属性"} maximizable={false} confirmLabel={en ? "Close" : "关闭"} cancelLabel="" onclose={() => (propsModalEntry = null)} onconfirm={() => (propsModalEntry = null)}>
    {#if propsModalEntry}
      <dl class="props-dl tabular-nums">
        <dt>{en ? "Name" : "名称"}</dt><dd>{propsModalEntry.name}</dd>
        <dt>{en ? "Path" : "完整路径"}</dt><dd class="mono">{fullHostPath(propsModalEntry.relativePath)}</dd>
        <dt>{en ? "Type" : "类型"}</dt><dd>{propsModalEntry.isDirectory ? t("files.type.dir") : propsModalEntry.extension || t("files.type.file")}</dd>
        <dt>{en ? "Size" : "大小"}</dt><dd>{propsModalEntry.isDirectory ? "—" : `${formatBytes(propsModalEntry.sizeBytes)} (${propsModalEntry.sizeBytes} B)`}</dd>
        <dt>{en ? "Modified" : "修改时间"}</dt><dd>{formatDesktopDateTime(propsModalEntry.modifiedAtMs, harborEnv.locale, harborEnv.timeZoneId)}</dd>
      </dl>
    {/if}
  </FormModal>

  <FormModal open={bucketModalOpen} title={editingBucketId ? (en ? "Edit Bucket" : "编辑存储桶") : (en ? "Add Bucket" : "新建存储桶")} onclose={() => (bucketModalOpen = false)} onconfirm={submitBucket}>
    <div class="two-col">
      <label class="field"><span>{t("files.bucket.name")}</span><input type="text" bind:value={bName} /></label>
      <label class="field"><span>{t("files.bucket.provider")}</span><select bind:value={bProvider}><option value="s3">S3</option><option value="r2">Cloudflare R2</option><option value="minio">MinIO</option><option value="oss">Aliyun OSS</option></select></label>
      <label class="field"><span>{t("files.bucket.bucketName")}</span><input type="text" bind:value={bBucketName} /></label>
      <label class="field"><span>Region</span><input type="text" bind:value={bRegion} /></label>
      <label class="field span-2"><span>{t("files.bucket.endpoint")}</span><input type="url" bind:value={bEndpoint} /></label>
      <label class="field"><span>Access Key ID</span><input type="text" bind:value={bAccessKey} /></label>
      <label class="field"><span>Secret Key Ref</span><input type="text" bind:value={bSecretRef} placeholder="vault:kv:s3-secret" /></label>
      <label class="field span-2"><span>Prefix</span><input type="text" bind:value={bPrefix} /></label>
      <div class="span-2"><Switch bind:checked={bEnabled} label={t("common.enabled")} /></div>
    </div>
  </FormModal>
</div>

<style>
  .file-shell {
    position: relative;
    display: grid;
    grid-template-columns: 204px minmax(0, 1fr);
    height: 100%;
    background: var(--canvas);
  }

  .file-sidebar {
    display: flex;
    flex-direction: column;
    gap: 14px;
    padding: 12px 10px;
    background: var(--surface-muted);
    border-right: 1px solid var(--border);
    overflow-y: auto;
  }

  .sb-section {
    display: flex;
    flex-direction: column;
    gap: 3px;
  }

  .sb-label {
    padding: 0 8px 4px;
    font-size: 11px;
    font-weight: 600;
    color: var(--text-subtle);
    text-transform: uppercase;
  }

  .sb-item {
    display: flex;
    align-items: center;
    gap: 8px;
    height: 30px;
    padding: 0 8px;
    border: none;
    border-radius: 5px;
    background: transparent;
    color: var(--text);
    font-size: 12px;
    text-align: left;
    cursor: pointer;
  }

  .sb-item:hover { background: var(--control-hover); }
  .sb-item.active { background: var(--accent-soft); color: var(--accent); font-weight: 500; }
  .sb-empty { padding: 4px 8px; font-size: 11px; color: var(--text-subtle); }
  .ellipsis { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }

  .sb-footer {
    margin-top: auto;
    padding: 8px;
    border-radius: 6px;
    background: var(--surface-subtle);
  }

  .sb-hint {
    font-size: 11px;
    line-height: 15px;
    color: var(--text-muted);
  }

  .file-main {
    display: flex;
    flex-direction: column;
    min-width: 0;
    min-height: 0;
    background: var(--surface);
  }

  .file-main.drag-over {
    outline: 2px dashed var(--accent);
    outline-offset: -4px;
  }

  .toolbar {
    display: flex;
    align-items: center;
    gap: 6px;
    padding: 8px 12px;
    border-bottom: 1px solid var(--border);
    background: var(--surface-elevated);
    flex-wrap: wrap;
  }

  .pane-title { margin-right: auto; font-size: 14px; color: var(--text-strong); }
  .icon-btn { width: 32px; padding: 0; }
  .hidden-input { display: none; }

  .breadcrumbs {
    display: flex;
    align-items: center;
    gap: 2px;
    flex: 1;
    min-width: 140px;
    padding: 3px 8px;
    border: 1px solid var(--border);
    border-radius: 5px;
    background: var(--control);
    overflow-x: auto;
  }

  .bc-btn {
    border: none;
    background: transparent;
    color: var(--text);
    font-size: 12px;
    padding: 2px 4px;
    border-radius: 3px;
    cursor: pointer;
    white-space: nowrap;
  }

  .bc-btn:hover { background: var(--control-hover); color: var(--accent); }
  .bc-sep { color: var(--text-subtle); font-size: 12px; }

  .search-wrap {
    display: flex;
    align-items: center;
    gap: 5px;
    width: 140px;
    padding: 0 8px;
    border: 1px solid var(--border-strong);
    border-radius: 4px;
    background: var(--control);
    color: var(--text-subtle);
  }

  .search-wrap input { min-height: 28px; border: none; background: transparent; padding: 2px 0; box-shadow: none; font-size: 12px; }

  .view-toggle { display: flex; border: 1px solid var(--border-strong); border-radius: 4px; overflow: hidden; }
  .vt-btn { display: inline-flex; align-items: center; justify-content: center; width: 28px; height: 30px; border: none; background: var(--control); color: var(--text-muted); cursor: pointer; }
  .vt-btn.active { background: var(--accent-soft); color: var(--accent); }

  .err-bar { padding: 8px 12px; background: var(--danger-soft); color: var(--danger); font-size: 12px; border-bottom: 1px solid var(--border); }

  .list-wrap { flex: 1; overflow: auto; }
  .explorer-table { width: 100%; border-collapse: collapse; font-size: 13px; }
  .explorer-table thead { position: sticky; top: 0; background: var(--surface-muted); z-index: 1; }
  .explorer-table th { padding: 8px 12px; text-align: left; font-size: 12px; font-weight: 600; color: var(--text-muted); border-bottom: 1px solid var(--border); }
  .explorer-table td { padding: 7px 12px; border-bottom: 1px solid var(--border); user-select: none; }
  .explorer-table tbody tr:hover { background: var(--control-hover); }
  .explorer-table tbody tr.selected { background: var(--accent-soft); }
  .name-cell { display: flex; align-items: center; gap: 8px; }
  .name-cell :global(.ico-dir) { color: #e5a93b; flex: none; }
  .name-cell :global(.ico-code) { color: var(--accent); flex: none; }
  .name-cell :global(.ico-file) { color: var(--text-muted); flex: none; }
  .muted { color: var(--text-muted); font-size: 12px; }
  .empty-cell { padding: 48px !important; text-align: center; color: var(--text-subtle); }

  .grid-wrap {
    flex: 1;
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(104px, 1fr));
    align-content: start;
    gap: 8px;
    padding: 14px;
    overflow: auto;
  }

  .grid-card {
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 6px;
    padding: 10px 6px;
    border: 1px solid transparent;
    border-radius: 8px;
    background: transparent;
    cursor: default;
  }

  .grid-card:hover { background: var(--control-hover); border-color: var(--border); }
  .grid-card.selected { background: var(--accent-soft); border-color: var(--accent); }
  .gc-icon { color: var(--accent); }
  .gc-name { font-size: 12px; text-align: center; word-break: break-word; max-width: 100%; display: -webkit-box; -webkit-line-clamp: 2; line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; }

  .bucket-grid-wrap { flex: 1; min-height: 0; padding: 10px; }

  .status-strip {
    display: flex;
    align-items: center;
    justify-content: space-between;
    height: 26px;
    padding: 0 12px;
    border-top: 1px solid var(--border);
    background: var(--surface-muted);
    font-size: 11px;
    color: var(--text-subtle);
  }

  .mono { font-family: var(--font-mono); }

  .ctx-back { position: fixed; inset: 0; z-index: 12000; }
  .lf-ctx {
    position: fixed;
    z-index: 12010;
    min-width: 224px;
    padding: 5px;
    border: 1px solid var(--border-strong);
    border-radius: 8px;
    box-shadow: var(--shadow-elevated);
    display: flex;
    flex-direction: column;
    gap: 2px;
  }

  .ctx-label {
    padding: 4px 10px 2px;
    font-size: 10px;
    font-weight: 600;
    color: var(--text-subtle);
    text-transform: uppercase;
  }

  .ctx-btn {
    display: flex;
    align-items: center;
    gap: 9px;
    width: 100%;
    height: 30px;
    padding: 0 10px;
    border: none;
    border-radius: 5px;
    background: transparent;
    color: var(--text);
    font-size: 12px;
    text-align: left;
    cursor: pointer;
    white-space: nowrap;
  }

  .ctx-btn:hover { background: var(--control-hover); }
  .ctx-btn.handler { color: var(--accent); font-weight: 500; }
  .ctx-btn.danger { color: var(--danger); }
  .ctx-btn :global(.ext-ico) { margin-left: auto; opacity: 0.65; }
  .ctx-sep { height: 1px; margin: 3px 8px; background: var(--border); }

  .field { display: grid; gap: 5px; font-size: 12px; }
  .editor-box { display: grid; gap: 10px; min-width: min(640px, 80vw); }
  .code-area { font-family: var(--font-mono); font-size: 12px; line-height: 1.5; min-height: 280px; resize: vertical; }
  .props-dl { display: grid; grid-template-columns: 110px minmax(0, 1fr); gap: 8px 12px; margin: 0; font-size: 13px; }
  .props-dl dt { color: var(--text-muted); }
  .props-dl dd { margin: 0; overflow-wrap: anywhere; }
  .two-col { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; min-width: min(520px, 80vw); }
  .span-2 { grid-column: 1 / -1; }
</style>
