<script lang="ts">
  import { untrack } from "svelte";
  import { formatDesktopDateTime } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, FormModal, Switch, type DataGridColumn } from "@harbor/ui";
  import {
    ArrowUp,
    Database,
    FilePlus,
    Folder,
    FolderPlus,
    HardDrive,
    RefreshCw,
    Upload,
  } from "@lucide/svelte";
  import {
    hostApi,
    type FileEntryDto,
    type StorageBucketDto,
    type StorageBucketInput,
  } from "../../core/hostApi";
  import { t } from "../../i18n/messages";

  let {}: Record<string, never> = $props();

  const en = $derived(harborEnv.locale === "en-US");
  let activeTab = $state<"workspace" | "buckets">("workspace");
  let currentPath = $state("");
  let rootPath = $state("");
  let entries = $state.raw<FileEntryDto[]>([]);
  let buckets = $state.raw<StorageBucketDto[]>([]);
  let busy = $state(false);
  let error = $state("");

  // Workspace modals
  let folderModalOpen = $state(false);
  let newFolderName = $state("");

  let renameModalOpen = $state(false);
  let renameSource = $state("");
  let renameTarget = $state("");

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

  function formatBytes(bytes: number): string {
    if (bytes <= 0) return "0 B";
    const units = ["B", "KB", "MB", "GB", "TB"];
    const idx = Math.min(units.length - 1, Math.floor(Math.log(bytes) / Math.log(1024)));
    const val = bytes / 1024 ** idx;
    return `${val >= 10 || idx === 0 ? val.toFixed(0) : val.toFixed(1)} ${units[idx]}`;
  }

  const textExtensions = new Set([
    "",
    ".txt",
    ".md",
    ".json",
    ".jsonc",
    ".yaml",
    ".yml",
    ".toml",
    ".ini",
    ".conf",
    ".cfg",
    ".env",
    ".sh",
    ".sql",
    ".xml",
    ".html",
    ".css",
    ".js",
    ".ts",
    ".svelte",
    ".cs",
    ".py",
    ".go",
    ".rs",
    ".log",
    ".csv",
  ]);

  function isEditableText(row: FileEntryDto): boolean {
    return !row.isDirectory && row.sizeBytes <= 4 * 1024 * 1024 && textExtensions.has(row.extension);
  }

  const fileColumns = $derived<DataGridColumn<FileEntryDto>[]>([
    {
      key: "name",
      title: t("files.col.name"),
      render: (row) => (row.isDirectory ? `[DIR] ${row.name}` : row.name),
    },
    {
      key: "isDirectory",
      title: t("files.col.type"),
      width: "110px",
      render: (row) => (row.isDirectory ? t("files.type.dir") : row.extension || t("files.type.file")),
    },
    {
      key: "sizeBytes",
      title: t("files.col.size"),
      width: "105px",
      align: "right",
      render: (row) => (row.isDirectory ? "—" : formatBytes(row.sizeBytes)),
    },
    {
      key: "modifiedAtMs",
      title: t("files.col.modified"),
      width: "178px",
      render: (row) => formatDesktopDateTime(row.modifiedAtMs, harborEnv.locale, harborEnv.timeZoneId),
    },
  ]);

  const bucketColumns = $derived<DataGridColumn<StorageBucketDto>[]>([
    { key: "name", title: t("files.bucket.name") },
    {
      key: "provider",
      title: t("files.bucket.provider"),
      width: "90px",
      render: (row) => row.provider.toUpperCase(),
    },
    { key: "bucketName", title: t("files.bucket.bucketName"), width: "150px" },
    { key: "endpoint", title: t("files.bucket.endpoint") },
    {
      key: "enabled",
      title: en ? "State" : "状态",
      width: "92px",
      render: (row) => (row.enabled ? t("common.enabled") : t("common.disabled")),
    },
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
    const parent = idx < 0 ? "" : currentPath.slice(0, idx);
    void loadFiles(parent);
  }

  function joinRel(name: string): string {
    const trimmed = name.trim().replace(/^\/+|\/+$/g, "");
    return currentPath ? `${currentPath}/${trimmed}` : trimmed;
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

  function openNewTextEditor() {
    editorIsNew = true;
    editorPath = joinRel("notes.txt");
    editorContent = "";
    editorOpen = true;
  }

  async function openExistingTextEditor(row: FileEntryDto) {
    await runGuarded(async () => {
      const doc = await hostApi.readFileText(row.relativePath);
      editorIsNew = false;
      editorPath = doc.relativePath;
      editorContent = doc.content;
      editorOpen = true;
    });
  }

  async function submitEditorSave() {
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
    if (!renameTarget.trim()) return;
    await runGuarded(async () => {
      await hostApi.renameFile(renameSource, renameTarget.trim());
      renameModalOpen = false;
      const res = await hostApi.listFiles(currentPath);
      entries = res.items;
    });
  }

  async function handleFileUploadChange(ev: Event) {
    const input = ev.currentTarget as HTMLInputElement;
    const file = input.files?.[0];
    input.value = "";
    if (!file) return;
    const buffer = await file.arrayBuffer();
    const bytes = new Uint8Array(buffer);
    let binary = "";
    for (let i = 0; i < bytes.length; i += 1) {
      binary += String.fromCharCode(bytes[i]!);
    }
    const base64 = btoa(binary);
    await runGuarded(async () => {
      await hostApi.uploadFileBase64(currentPath, file.name, base64);
      const res = await hostApi.listFiles(currentPath);
      entries = res.items;
    });
  }

  async function handleZip(row: FileEntryDto) {
    await runGuarded(async () => {
      await hostApi.zipEntry(row.relativePath, `${row.relativePath}.zip`);
      const res = await hostApi.listFiles(currentPath);
      entries = res.items;
    });
  }

  async function handleUnzip(row: FileEntryDto) {
    const folderBase = row.name.replace(/\.zip$/i, "") || "extracted";
    await runGuarded(async () => {
      await hostApi.unzipArchive(row.relativePath, joinRel(folderBase));
      const res = await hostApi.listFiles(currentPath);
      entries = res.items;
    });
  }

  async function handleDeleteEntry(row: FileEntryDto) {
    await runGuarded(async () => {
      await hostApi.deleteFileEntry(row.relativePath);
      const res = await hostApi.listFiles(currentPath);
      entries = res.items;
    });
  }

  function openBucketForm(bucket?: StorageBucketDto) {
    editingBucketId = bucket?.id ?? null;
    bName = bucket?.name ?? "";
    bProvider = bucket?.provider ?? "s3";
    bEndpoint = bucket?.endpoint ?? "https://s3.amazonaws.com";
    bBucketName = bucket?.bucketName ?? "";
    bRegion = bucket?.region ?? "auto";
    bAccessKey = bucket?.accessKeyId ?? "";
    bSecretRef = bucket?.secretKeyRef ?? "";
    bPrefix = bucket?.prefix ?? "";
    bEnabled = bucket?.enabled ?? true;
    bucketModalOpen = true;
  }

  async function submitBucketForm() {
    const payload: StorageBucketInput = {
      name: bName.trim(),
      provider: bProvider,
      endpoint: bEndpoint.trim(),
      bucketName: bBucketName.trim(),
      region: bRegion.trim() || "auto",
      accessKeyId: bAccessKey.trim(),
      secretKeyRef: bSecretRef.trim() || null,
      prefix: bPrefix.trim(),
      enabled: bEnabled,
    };
    await runGuarded(async () => {
      if (editingBucketId) {
        await hostApi.updateBucket(editingBucketId, payload);
      } else {
        await hostApi.createBucket(payload);
      }
      bucketModalOpen = false;
      await loadBuckets();
    });
  }

  async function handleDeleteBucket(row: StorageBucketDto) {
    await runGuarded(async () => {
      await hostApi.deleteBucket(row.id);
      await loadBuckets();
    });
  }
</script>

<div class="app-layout">
  <div class="app-toolbar">
    <div class="tab-group">
      <button
        type="button"
        class={["tab-btn", { active: activeTab === "workspace" }]}
        onclick={() => (activeTab = "workspace")}
      >
        <HardDrive size={14} />
        <span>{t("files.tab.workspace")}</span>
      </button>
      <button
        type="button"
        class={["tab-btn", { active: activeTab === "buckets" }]}
        onclick={() => (activeTab = "buckets")}
      >
        <Database size={14} />
        <span>{t("files.tab.buckets")}</span>
      </button>
    </div>

    {#if activeTab === "workspace"}
      <div class="toolbar-actions">
        <button type="button" class="btn" disabled={!currentPath || busy} onclick={goUp}>
          <ArrowUp size={14} />
          <span>{t("files.up")}</span>
        </button>
        <button
          type="button"
          class="btn"
          disabled={busy}
          onclick={() => {
            newFolderName = "";
            folderModalOpen = true;
          }}
        >
          <FolderPlus size={14} />
          <span>{t("files.newFolder")}</span>
        </button>
        <button type="button" class="btn" disabled={busy} onclick={openNewTextEditor}>
          <FilePlus size={14} />
          <span>{t("files.newFile")}</span>
        </button>
        <button type="button" class="btn" disabled={busy} onclick={() => uploadInputEl?.click()}>
          <Upload size={14} />
          <span>{t("files.upload")}</span>
        </button>
        <input
          bind:this={uploadInputEl}
          type="file"
          class="hidden-file"
          onchange={handleFileUploadChange}
        />
        <button type="button" class="btn" disabled={busy} onclick={() => void loadFiles(currentPath)}>
          <RefreshCw size={14} />
          <span>{t("common.refresh")}</span>
        </button>
      </div>
    {:else}
      <div class="toolbar-actions">
        <button type="button" class="btn primary" onclick={() => openBucketForm()}>
          <span>{t("files.addBucket")}</span>
        </button>
        <button type="button" class="btn" disabled={busy} onclick={() => void loadBuckets()}>
          <RefreshCw size={14} />
          <span>{t("common.refresh")}</span>
        </button>
      </div>
    {/if}
  </div>

  {#if activeTab === "workspace"}
    <div class="path-bar">
      <Folder size={14} />
      <span class="mono-path">{rootPath || "/workspace"}{currentPath ? `/${currentPath}` : ""}</span>
    </div>
  {/if}

  {#if error}
    <div class="error-banner">{error}</div>
  {/if}

  <div class="grid-region">
    {#if activeTab === "workspace"}
      <DataGrid
        columns={fileColumns}
        rows={entries}
        rowKey={(r) => r.relativePath}
        actionsTitle={t("common.actions")}
        actionsWidth="250px"
        emptyText={en ? "Directory is empty" : "当前目录为空"}
      >
        {#snippet actions(row)}
          <div class="row-actions">
            {#if row.isDirectory}
              <button type="button" class="link-btn" onclick={() => void loadFiles(row.relativePath)}>
                {en ? "Open" : "打开"}
              </button>
            {:else}
              {#if isEditableText(row)}
                <button type="button" class="link-btn" onclick={() => void openExistingTextEditor(row)}>
                  {t("files.openEdit")}
                </button>
              {/if}
              <a class="link-btn" href={hostApi.downloadUrl(row.relativePath)} download={row.name}>
                {t("files.download")}
              </a>
            {/if}
            <button type="button" class="link-btn" onclick={() => openRename(row)}>
              {t("files.rename")}
            </button>
            {#if row.extension === ".zip" && !row.isDirectory}
              <button type="button" class="link-btn" onclick={() => void handleUnzip(row)}>
                {t("files.unzip")}
              </button>
            {:else}
              <button type="button" class="link-btn" onclick={() => void handleZip(row)}>
                {t("files.zip")}
              </button>
            {/if}
            <button type="button" class="link-btn danger" onclick={() => void handleDeleteEntry(row)}>
              {t("common.delete")}
            </button>
          </div>
        {/snippet}
      </DataGrid>
    {:else}
      <DataGrid
        columns={bucketColumns}
        rows={buckets}
        rowKey={(r) => r.id}
        actionsTitle={t("common.actions")}
        emptyText={en ? "No object storage buckets mounted" : "暂未挂载对象存储桶"}
      >
        {#snippet actions(row)}
          <div class="row-actions">
            <button type="button" class="link-btn" onclick={() => openBucketForm(row)}>
              {t("common.edit")}
            </button>
            <button type="button" class="link-btn danger" onclick={() => void handleDeleteBucket(row)}>
              {t("common.delete")}
            </button>
          </div>
        {/snippet}
      </DataGrid>
    {/if}
  </div>
</div>

<FormModal
  open={folderModalOpen}
  title={t("files.newFolder")}
  maximizable={false}
  saving={busy}
  confirmLabel={t("common.create")}
  cancelLabel={t("common.cancel")}
  resetLabel={t("common.reset")}
  onclose={() => (folderModalOpen = false)}
  onreset={() => (newFolderName = "")}
  onconfirm={() => void submitNewFolder()}
>
  <label class="field">
    <span>{t("files.folderName")}</span>
    <input class="input" bind:value={newFolderName} required placeholder="configs" />
  </label>
</FormModal>

<FormModal
  open={renameModalOpen}
  title={t("files.rename")}
  maximizable={false}
  saving={busy}
  confirmLabel={t("common.save")}
  cancelLabel={t("common.cancel")}
  resetLabel={t("common.reset")}
  onclose={() => (renameModalOpen = false)}
  onreset={() => (renameTarget = "")}
  onconfirm={() => void submitRename()}
>
  <label class="field">
    <span>{t("files.targetName")}</span>
    <input class="input" bind:value={renameTarget} required />
  </label>
</FormModal>

<FormModal
  open={editorOpen}
  title={t("files.editorTitle")}
  saving={busy}
  confirmLabel={t("common.save")}
  cancelLabel={t("common.cancel")}
  resetLabel={t("common.reset")}
  onclose={() => (editorOpen = false)}
  onreset={() => {
    if (editorIsNew) editorContent = "";
  }}
  onconfirm={() => void submitEditorSave()}
>
  <div class="editor-stack">
    <label class="field">
      <span>{t("files.fileName")}</span>
      <input class="input mono-input" bind:value={editorPath} readonly={!editorIsNew} required />
    </label>
    <textarea class="code-editor" bind:value={editorContent} rows={14}></textarea>
  </div>
</FormModal>

<FormModal
  open={bucketModalOpen}
  title={editingBucketId ? t("files.editBucket") : t("files.addBucket")}
  saving={busy}
  confirmLabel={t("common.save")}
  cancelLabel={t("common.cancel")}
  resetLabel={t("common.reset")}
  onclose={() => (bucketModalOpen = false)}
  onreset={() => openBucketForm()}
  onconfirm={() => void submitBucketForm()}
>
  <div class="two-col-form">
    <label class="field">
      <span>{t("files.bucket.name")}</span>
      <input class="input" bind:value={bName} required placeholder="prod-backups" />
    </label>
    <label class="field">
      <span>{t("files.bucket.provider")}</span>
      <select class="input" bind:value={bProvider}>
        <option value="s3">AWS S3</option>
        <option value="r2">Cloudflare R2</option>
        <option value="minio">MinIO / RustFS</option>
        <option value="oss">Aliyun OSS</option>
      </select>
    </label>
    <label class="field full-span">
      <span>{t("files.bucket.endpoint")}</span>
      <input class="input" bind:value={bEndpoint} required placeholder="https://s3.amazonaws.com" />
    </label>
    <label class="field">
      <span>{t("files.bucket.bucketName")}</span>
      <input class="input" bind:value={bBucketName} required placeholder="harbor-archive" />
    </label>
    <label class="field">
      <span>{t("files.bucket.region")}</span>
      <input class="input" bind:value={bRegion} required placeholder="auto" />
    </label>
    <label class="field">
      <span>{t("files.bucket.accessKey")}</span>
      <input class="input" bind:value={bAccessKey} required />
    </label>
    <label class="field">
      <span>{t("files.bucket.secretRef")}</span>
      <input class="input" bind:value={bSecretRef} placeholder="s3_secret_key" />
    </label>
    <label class="field">
      <span>{t("files.bucket.prefix")}</span>
      <input class="input" bind:value={bPrefix} placeholder="snapshots/" />
    </label>
    <div class="field switch-field">
      <Switch checked={bEnabled} onchange={(v) => (bEnabled = v)} label={t("common.enabled")} />
    </div>
  </div>
</FormModal>

<style>
  .app-layout {
    display: flex;
    flex-direction: column;
    height: 100%;
    min-height: 0;
    gap: 8px;
    padding: 10px 12px;
  }

  .app-toolbar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
    flex-wrap: wrap;
    min-height: 36px;
  }

  .tab-group,
  .toolbar-actions {
    display: flex;
    align-items: center;
    gap: 6px;
    flex-wrap: wrap;
  }

  .tab-btn {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    height: 30px;
    padding: 0 12px;
    border-radius: 6px;
    border: 1px solid var(--border-subtle);
    background: var(--surface-card);
    color: var(--text-secondary);
    font-size: 12.5px;
    cursor: pointer;
  }

  .tab-btn.active {
    background: var(--accent);
    color: var(--on-accent);
    border-color: var(--accent);
  }

  .btn {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    gap: 6px;
    height: 30px;
    padding: 0 12px;
    line-height: 1;
    border-radius: 6px;
    border: 1px solid var(--border-subtle);
    background: var(--surface-card);
    color: var(--text-primary);
    font-size: 12.5px;
    cursor: pointer;
  }

  .btn:hover:not(:disabled) {
    background: var(--control-hover);
  }

  .btn.primary {
    background: var(--accent);
    color: var(--on-accent);
    border-color: var(--accent);
  }

  .btn:disabled {
    opacity: 0.45;
    cursor: not-allowed;
  }

  .hidden-file {
    display: none;
  }

  .path-bar {
    display: flex;
    align-items: center;
    gap: 8px;
    padding: 6px 10px;
    border-radius: 6px;
    background: var(--surface-card);
    border: 1px solid var(--border-subtle);
    color: var(--text-secondary);
    font-size: 12px;
  }

  .mono-path {
    font-family: var(--font-mono);
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .error-banner {
    padding: 8px 10px;
    border-radius: 6px;
    background: color-mix(in srgb, var(--danger) 14%, transparent);
    border: 1px solid color-mix(in srgb, var(--danger) 40%, transparent);
    color: var(--danger);
    font-size: 12.5px;
  }

  .grid-region {
    flex: 1;
    min-height: 0;
  }

  .row-actions {
    display: inline-flex;
    align-items: center;
    gap: 10px;
  }

  .link-btn {
    border: none;
    background: transparent;
    padding: 0;
    color: var(--accent);
    font-size: 12.5px;
    text-decoration: none;
    cursor: pointer;
    white-space: nowrap;
  }

  .link-btn:hover {
    text-decoration: underline;
  }

  .link-btn.danger {
    color: var(--danger);
  }

  .field {
    display: flex;
    flex-direction: column;
    gap: 5px;
    font-size: 12.5px;
    color: var(--text-secondary);
  }

  .input {
    height: 32px;
    padding: 0 10px;
    border-radius: 6px;
    border: 1px solid var(--border-subtle);
    background: var(--surface-input, var(--surface-card));
    color: var(--text-primary);
    font-size: 13px;
  }

  .mono-input {
    font-family: var(--font-mono);
  }

  .editor-stack {
    display: flex;
    flex-direction: column;
    gap: 10px;
  }

  .code-editor {
    width: 100%;
    padding: 10px;
    border-radius: 6px;
    border: 1px solid var(--border-subtle);
    background: var(--surface-input, var(--surface-card));
    color: var(--text-primary);
    font-family: var(--font-mono);
    font-size: 12.5px;
    line-height: 1.5;
    resize: vertical;
  }

  .two-col-form {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 12px;
  }

  .full-span {
    grid-column: 1 / -1;
  }

  .switch-field {
    justify-content: flex-end;
    padding-bottom: 4px;
  }

  @media (max-width: 720px) {
    .two-col-form {
      grid-template-columns: 1fr;
    }
  }
</style>
