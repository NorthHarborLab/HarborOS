<script lang="ts">
  import { formatDesktopDateTime } from "@harbor/app-sdk";
  import { m2cApi, type BackupRecordDto, type BackupVerifyResultDto } from "../../core/m2cApi";
  import { onMount } from "svelte";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, FormModal, Switch, type DataGridColumn } from "@harbor/ui";
  import { Plus, RefreshCw } from "@lucide/svelte";
  import { t } from "../../i18n/messages";

  let {}: Record<string, never> = $props();
  const en = $derived(harborEnv.locale === "en-US");
  let busy = $state(false);
  let error = $state("");

  async function run(task: () => Promise<void>) {
    if (busy) return;
    busy = true;
    error = "";
    try {
      await task();
    } catch (cause) {
      error = cause instanceof Error ? cause.message : (en ? "Operation failed" : "操作失败");
    } finally {
      busy = false;
    }
  }

  onMount(() => { void run(refresh); });

  function showOverflow(event: Event) {
    const cell = event.target;
    if (cell instanceof HTMLTableCellElement) {
      cell.title = cell.scrollWidth > cell.clientWidth ? cell.innerText : "";
    }
  }

  let rows = $state.raw<BackupRecordDto[]>([]);
  let mode = $state<"create" | "verify" | "delete" | null>(null);
  let selected = $state.raw<BackupRecordDto>();
  let result = $state.raw<BackupVerifyResultDto | null>(null);
  let name = $state("");
  let includeDatabases = $state(true);
  let includeWorkspace = $state(true);
  let passphrase = $state("");

  let confirmation = $state("");
  let detail = $state.raw<BackupRecordDto>();
  const latest = $derived(rows.reduce((time, row) => Math.max(time, row.createdAtMs), 0));
  const total = $derived(rows.reduce((bytes, row) => bytes + row.sizeBytes, 0));
  const strength = $derived(passphrase.length < 10 || new Set(passphrase).size < 6 ? 1 :
    passphrase.length >= 16 && new Set(passphrase).size >= 10 ? 3 : 2);
  const strengthLabels = $derived(en ? ["", "Weak", "Moderate", "Strong"] : ["", "弱", "中", "强"]);
  const preflight = $derived(en ? "Verify & check restore readiness" : "校验与恢复预检");

  function size(bytes: number) {
    if (bytes < 1024) return bytes.toLocaleString(harborEnv.locale) + " B";
    if (bytes >= 1024 ** 3) return (bytes / 1024 ** 3).toLocaleString(harborEnv.locale, { maximumFractionDigits: 2 }) + " GiB";
    const mb = bytes >= 1024 ** 2;
    const value = bytes / (mb ? 1024 ** 2 : 1024);
    return value.toLocaleString(harborEnv.locale, { maximumFractionDigits: 2 }) + (mb ? " MiB" : " KiB");
  }

  const columns = $derived<DataGridColumn<BackupRecordDto>[]>([
    { key: "name", title: t("bak.name"), width: "146px" },
    { key: "fileName", title: t("bak.col.file") },
    { key: "scope", title: t("bak.col.scope"), width: "168px",
      render: r => [r.includeDatabases && "SQLite", r.includeWorkspace && (en ? "Workspace" : "工作区")].filter(Boolean).join(" + ") || "—" },
    { key: "sizeBytes", title: t("bak.col.size"), width: "108px", numeric: true, render: r => size(r.sizeBytes) },
    { key: "sha256Hex", title: t("bak.col.sha256"), width: "144px", render: r => r.sha256Hex.slice(0, 12) + "..." },
    { key: "createdBy", title: en ? "Created by" : "创建人", width: "110px" },
    { key: "createdAtMs", title: t("bak.col.time"), width: "194px",
      render: r => formatDesktopDateTime(r.createdAtMs, harborEnv.locale, harborEnv.timeZoneId) },
  ]);

  async function refresh() {
    detail = undefined;
    rows = (await m2cApi.listBackups()).items;
  }

  function reset() {
    error = "";
    name = "";
    includeDatabases = true;
    includeWorkspace = true;
    passphrase = confirmation = "";
    result = null;
  }

  function open(next: typeof mode, row?: BackupRecordDto) {
    reset();
    selected = row;
    mode = next;
    if (next === "verify" && !row?.customPassphrase) void run(submit);
  }

  async function submit() {
    try {
      if (mode === "verify" && selected) {
        if (result) open(null);
        else result = await m2cApi.verifyBackup(selected.id, passphrase || null);
        return;
      }
      if (mode === "delete" && selected) {
        await m2cApi.deleteBackup(selected.id);
      } else if (mode === "create") {
        if (!includeDatabases && !includeWorkspace) {
          error = en ? "Select at least one backup source." : "请至少选择一项备份内容。";
          return;
        }
        if (passphrase !== confirmation) {
          error = en ? "Passphrases do not match." : "两次输入的口令不一致。";
          return;
        }
        await m2cApi.createBackup({ name: name.trim(), includeDatabases, includeWorkspace, passphrase: passphrase || null });
      }
      open(null);
      await refresh();
    } finally {
      if (mode === "verify") passphrase = "";
    }
  }
</script>

<div class="app">
  <div class="content" inert={!!mode} onmouseover={showOverflow} onfocus={showOverflow} role="presentation">
    <div class="metrics">
      <div><span>{en ? "Archives" : "归档总数"}</span><strong>{rows.length.toLocaleString(harborEnv.locale)}</strong></div>
      <div><span>{en ? "Total size" : "总大小"}</span><strong>{size(total)}</strong></div>
      <div><span>{en ? "Latest backup" : "最近备份"}</span>
        <strong>{latest ? formatDesktopDateTime(latest, harborEnv.locale, harborEnv.timeZoneId) : "—"}</strong>
      </div>
    </div>
    <div class="toolbar">
      <button class="button primary" disabled={busy} onclick={() => open("create")}><Plus size={14}/>{t("bak.create")}</button>
      <button class="button" disabled={busy} onclick={() => run(refresh)}><RefreshCw size={14}/>{t("common.refresh")}</button>
    </div>
    {#if error && !mode}<div role="alert">{error}</div>{/if}
    <DataGrid {rows} {columns} rowKey={r => r.id} loading={busy} emptyText={en ? "No backups" : "暂无备份"}
      actionsTitle={t("common.actions")} actionsWidth={en ? "360px" : "244px"}>
      {#snippet actions(row)}
        <button class="table-row-action" disabled={busy} onclick={() => detail = row}>{en ? "Details" : "详情"}</button>
        <button class="table-row-action" title={preflight} disabled={busy} onclick={() => open("verify", row)}>{t("bak.verify")}</button>
        <a class="table-row-action" href={m2cApi.downloadBackupUrl(row.id)} download={row.fileName}>{en ? "Download" : "下载"}</a>
        <button class="table-row-action danger" disabled={busy} onclick={() => open("delete", row)}>{t("common.delete")}</button>
      {/snippet}
    </DataGrid>
    {#if detail}
      <aside>
        <header><strong>{detail.name}</strong>
          <button class="button" onclick={() => detail = undefined}>{en ? "Close" : "关闭"}</button>
        </header>
        <dl>
          <dt>{t("bak.col.file")}</dt><dd>{detail.fileName}</dd>
          <dt>{t("bak.col.time")}</dt><dd>{formatDesktopDateTime(detail.createdAtMs, harborEnv.locale, harborEnv.timeZoneId)} · {detail.createdBy}</dd>
          <dt>{t("bak.col.size")}</dt><dd>{size(detail.sizeBytes)}</dd>
          <dt>{t("bak.col.scope")}</dt><dd>{[detail.includeDatabases && "SQLite", detail.includeWorkspace && (en ? "Workspace" : "工作区")].filter(Boolean).join(" + ")}</dd>
          <dt>AES-256-GCM</dt><dd>{detail.customPassphrase ? (en ? "Custom passphrase" : "自定义口令") : (en ? "Host key" : "主机密钥")}</dd>
          <dt>SHA-256</dt><dd><code>{detail.sha256Hex}</code></dd>
        </dl>
        <button class="button primary" disabled={busy} onclick={() => open("verify", detail)}>{preflight}</button>
      </aside>
    {/if}
  </div>
  <FormModal open={mode === "create"} title={t("bak.create")} maximizable={false} saving={busy}
    resetLabel={t("common.reset")} cancelLabel={t("common.cancel")} confirmLabel={t("common.create")}
    onclose={() => open(null)} onreset={reset} onconfirm={() => run(submit)}>
    {#if error}<p role="alert">{error}</p>{/if}
    <fieldset disabled={busy}>
      <strong>.hbk · AES-256-GCM (AEAD)</strong>
      <label>{t("bak.name")}<input required bind:value={name}/></label>
      <Switch label={t("bak.includeDb")} bind:checked={includeDatabases}/>
      <Switch label={t("bak.includeWs")} bind:checked={includeWorkspace}/>
      <label>{t("bak.passphrase")}<input type="password" autocomplete="new-password" bind:value={passphrase} oninput={event => { if (!event.currentTarget.value) confirmation = ""; }}/></label>
      {#if passphrase}
        <div class="strength">
          <meter min="0" max="3" low="1.5" high="2.5" optimum="3" value={strength} aria-label={en ? "Passphrase strength" : "口令强度"}></meter>
          {strengthLabels[strength]}
        </div>
        <label>{en ? "Confirm passphrase" : "确认口令"}
          <input type="password" required autocomplete="new-password" bind:value={confirmation}/>
        </label>
        <small>{en ? "Keep this passphrase for recovery." : "请妥善保管此口令，恢复时需要使用。"}</small>
      {:else}
        <small>{en ? "Leave blank to encrypt with the host key." : "留空将使用主机密钥加密。"}</small>
      {/if}
    </fieldset>
  </FormModal>
  <FormModal open={mode === "verify"} title={preflight} maximizable={true} saving={busy}
    cancelLabel={t("common.cancel")} confirmLabel={result ? (en ? "Close" : "关闭") : t("bak.verify")}
    onclose={() => open(null)} onconfirm={() => run(submit)}>
    <strong>{selected?.fileName}</strong>
    <p>{en ? "Checks the archive hash, decryption and file list. No data will be overwritten." : "校验归档哈希、解密并检查文件清单，不会覆盖现有数据。"}</p>
    {#if error}<p role="alert">{error}</p>{/if}
    {#if result}
      <p role="status" class={["verification", { invalid: !result.valid }]}>
        {result.valid ? (en ? "Verification passed" : "校验通过") : (en ? "Verification failed" : "校验失败")}
      </p>
      {#if !result.valid && result.detail}<p>{result.detail}</p>{/if}
      <div>{t("bak.col.sha256")}</div>
      <code>{result.sha256Hex}</code>
      <h3>{en ? "Archive entries" : "归档条目"} ({result.entries.length.toLocaleString(harborEnv.locale)})</h3>
      <ul>{#each result.entries as entry}<li>{entry}</li>{/each}</ul>
    {:else if busy}
      <p role="status">{en ? "Verifying…" : "正在校验…"}</p>
    {:else if selected?.customPassphrase}
      <label>{en ? "Recovery passphrase" : "恢复口令"}
        <input type="password" required autocomplete="off" bind:value={passphrase}/>
      </label>
    {/if}
  </FormModal>
  <FormModal open={mode === "delete"} title={t("common.delete")} maximizable={false} saving={busy}
    cancelLabel={t("common.cancel")} confirmLabel={t("common.delete")} onclose={() => open(null)} onconfirm={() => run(submit)}>
    {#if error}<p role="alert">{error}</p>{/if}
    <strong>{en ? "Permanently delete this backup?" : "确认永久删除此备份？"}</strong>
    <p>{selected?.fileName}</p>
  </FormModal>
</div>

<style>
  .app { font-variant-numeric: tabular-nums; }
  .metrics { display: grid; grid-template-columns: 1fr 1fr 1.8fr; gap: 8px; }
  .metrics div { display: grid; align-content: start; gap: 6px; background: var(--surface); border: 1px solid var(--border); border-radius: 8px; padding: 12px; }
  .metrics strong { font-size: 18px; font-weight: 600; overflow-wrap: anywhere; }
  .metrics span, dt, small { font-size: 12px; color: var(--text-muted); }
  aside { position: absolute; inset: 0 0 0 auto; width: min(365px, 100%); padding: 18px; overflow: auto; overflow-wrap: anywhere;
    background: var(--surface-elevated); box-shadow: -6px 0 24px #0002; border: 1px solid var(--border); border-radius: 10px; z-index: 3; }
  header, .strength { display: flex; align-items: center; justify-content: space-between; gap: 10px; }
  meter { flex: 1; }
  dd { margin: 4px 0 16px; user-select: text; }
  .app { position: relative; height: 100%; min-height: 0; }
  .content { display: flex; flex-direction: column; gap: 8px; height: 100%; overflow: auto; }
  .toolbar { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; }
  .content :global(.harbor-grid-wrap) { flex: 1; min-height: 120px; }
  .app :global(.modal-backdrop) { position: absolute; padding: 12px; }
  .app :global(.modal-panel) { max-height: 100%; max-width: 100%; }
  fieldset { display: grid; gap: 14px; padding: 0; margin: 0; border: 0; min-width: 0; }
  label { display: grid; gap: 5px; min-width: 0; }
  [role=alert] { color: var(--danger); overflow-wrap: anywhere; }
  .content :global(.harbor-grid) { min-width: 1340px; }
  fieldset :global(.switch-label) { white-space: normal; }
  .app :global(.modal-body) { overflow-wrap: anywhere; }
  code, ul { user-select: text; font: 13px/1.6 ui-monospace, monospace; }
  [role=status] { color: var(--success); font-weight: 600; }
  p.invalid { color: var(--danger); }
</style>
