<script lang="ts">
  import { untrack } from "svelte";
  import { copyTextSafe, formatDesktopDateTime } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, FormModal, type DataGridColumn } from "@harbor/ui";
  import { Plus, RefreshCw } from "@lucide/svelte";
  import { systemApi, type SecretRecordDto } from "../../core/systemApi";
  import { t } from "../../i18n/messages";

  let {}: Record<string, never> = $props();
  type Row = { [K in keyof SecretRecordDto]: SecretRecordDto[K] };
  const en = $derived(harborEnv.locale === "en-US");
  const categories = $derived<Record<string, string>>({
    "api-key": en ? "API key" : "API 密钥", database: en ? "Database" : "数据库",
    ssh: "SSH", webhook: "Webhook", generic: en ? "General" : "通用",
  });
  let records = $state.raw<Row[]>([]);
  let filter = $state("");
  let search = $state("");
  let busy = $state(false);
  let error = $state("");
  let copied = $state(false);
  let timer: ReturnType<typeof setTimeout>;
  let disposed = false;
  let mode = $state<"create" | "edit" | "delete" | "view" | null>(null);
  let id = $state("");
  let secretKey = $state("");
  let name = $state("");
  let category = $state("generic");
  let description = $state("");
  let plaintext = $state("");
  let allowedApps = $state("");
  const query = $derived(search.trim().toLowerCase());
  const rows = $derived(records.filter(row =>
    (!filter || row.category === filter) && (!query ||
      [row.secretKey, row.name, row.description, ...row.allowedAppIds]
        .some(value => value.toLowerCase().includes(query)))));
  const columns = $derived<DataGridColumn<Row>[]>([
    { key: "secretKey", title: t("secrets.key") },
    { key: "name", title: t("secrets.name") },
    { key: "category", title: t("secrets.category"), width: "110px", render: row => categories[row.category] ?? row.category },
    { key: "allowedAppIds", title: en ? "Allowed apps" : "授权应用",
      render: row => row.allowedAppIds.join(", ") || (en ? "Kernel Only" : "仅内核") },
    { key: "updatedAtMs", title: en ? "Updated" : "更新时间", width: "184px",
      render: row => formatDesktopDateTime(row.updatedAtMs, harborEnv.locale, harborEnv.timeZoneId) },
  ]);

  $effect(() => {
    untrack(() => void perform(refresh));
    return () => {
      disposed = true;
      clearTimeout(timer);
      plaintext = "";
    };
  });

  async function perform(action: () => Promise<void>) {
    if (busy) return;
    busy = true;
    error = "";
    copied = false;
    clearTimeout(timer);
    try {
      await action();
    } catch (cause) {
      error = cause instanceof Error ? cause.message : (en ? "Operation failed" : "操作失败");
    } finally {
      busy = false;
    }
  }

  async function refresh() {
    records = (await systemApi.listSecrets()).items;
  }

  function open(next: "create" | "edit" | "delete", row?: Row) {
    error = "";
    mode = next;
    id = row?.id ?? "";
    secretKey = row?.secretKey ?? "";
    name = row?.name ?? "";
    category = row?.category ?? "generic";
    description = row?.description ?? "";
    allowedApps = row?.allowedAppIds.join(", ") ?? "";
    plaintext = "";
  }

  function close() {
    plaintext = "";
    mode = null;
    error = "";
  }

  async function reveal(row: Row, copy: boolean) {
    const res = await systemApi.revealSecret(row.id);
    if (disposed) return;
    if (copy) {
      if (!await copyTextSafe(res.plaintext)) {
        error = en ? "Copy failed. Use Reveal Once to copy manually." : "复制失败，请单次查看后手动复制。";
      } else if (!disposed) {
        copied = true;
        timer = setTimeout(() => copied = false, 2200);
      }
    } else {
      secretKey = row.secretKey;
      plaintext = res.plaintext;
      mode = "view";
    }
  }

  async function save() {
    if (mode === "delete") {
      await systemApi.deleteSecret(id);
    } else {
      const fields = {
        name: name.trim(), category, description: description.trim(),
        allowedAppIds: [...new Set(allowedApps.split(/[,，]/).map(app => app.trim()).filter(Boolean))],
      };
      if (mode === "edit") {
        await systemApi.updateSecret(id, { ...fields, plaintext: plaintext || null });
      } else {
        await systemApi.createSecret({ ...fields, secretKey: secretKey.trim(), plaintext });
      }
    }
    close();
    await refresh();
  }

  function cellTitles(container: HTMLElement) {
    function showTitle(event: MouseEvent) {
      const cell = event.target;
      if (cell instanceof HTMLTableCellElement && cell.matches("tbody td")) {
        cell.title = cell.scrollWidth > cell.clientWidth ? cell.innerText : "";
      }
    }
    container.addEventListener("mouseover", showTitle);
    return () => container.removeEventListener("mouseover", showTitle);
  }
</script>

<div class={["vault", "tabular-nums", { compact: mode === "view" || mode === "delete" }]}>
  <div inert={mode !== null} class="list" {@attach cellTitles}>
    <DataGrid {rows} {columns} rowKey={row => row.id} loading={busy}
      emptyText={en ? "No secrets found" : "暂无匹配的密钥"} actionsTitle={t("common.actions")} actionsWidth={en ? "310px" : "226px"}>
      {#snippet toolbar()}
        <select aria-label={t("secrets.category")} bind:value={filter}>
          <option value="">{t("audit.allCategories")}</option>
          {#each Object.entries(categories) as [key, title]}<option value={key}>{title}</option>{/each}
        </select>
        <input type="search" bind:value={search} placeholder={en ? "Search secrets or app IDs" : "搜索密钥或应用 ID"} aria-label={en ? "Search secrets" : "搜索密钥"} />
        <button class="button" disabled={busy} onclick={() => perform(refresh)}><RefreshCw size={14} />{t("common.refresh")}</button>
        <button class="button primary" disabled={busy} onclick={() => open("create")}><Plus size={15} />{t("secrets.create")}</button>
        {#if copied}<span role="status">{t("secrets.copied")}</span>{/if}
        {#if error && !mode}<span role="alert">{error}</span>{/if}
      {/snippet}
      {#snippet actions(row)}
        <button class="table-row-action" disabled={busy} onclick={() => perform(() => reveal(row, true))}>{t("secrets.copySecret")}</button>
        <button class="table-row-action" disabled={busy} onclick={() => perform(() => reveal(row, false))}>{t("secrets.reveal")}</button>
        <button class="table-row-action" disabled={busy} onclick={() => open("edit", row)}>{t("common.edit")}</button>
        <button class="table-row-action danger" disabled={busy} onclick={() => open("delete", row)}>{t("common.delete")}</button>
      {/snippet}
    </DataGrid>
  </div>
  <div class="viewer">
    <FormModal open={mode === "view"} title={t("secrets.reveal")} maximizable={false}
      onclose={close} onconfirm={close} cancelLabel={t("common.cancel")} confirmLabel={en ? "Close" : "关闭"}>
      <label>{secretKey}
        <textarea readonly rows="4" spellcheck={false} value={plaintext} {@attach node => node.focus()}></textarea>
      </label>
    </FormModal>
  </div>
  <FormModal open={mode !== null && mode !== "view"} saving={busy} maximizable={mode !== "delete"}
    title={t(mode === "delete" ? "common.delete" : mode === "edit" ? "secrets.edit" : "secrets.create")}
    onclose={close} onconfirm={() => perform(save)} cancelLabel={t("common.cancel")}
    confirmLabel={t(mode === "delete" ? "common.delete" : "common.save")}>
    {#if error}<p role="alert">{error}</p>{/if}
    {#if mode === "delete"}
      <strong>{en ? `Delete secret “${secretKey}” permanently?` : `确认永久删除密钥“${secretKey}”？`}</strong>
    {:else}
      <fieldset disabled={busy}>
        <label>{t("secrets.key")}<input required readonly={mode === "edit"} bind:value={secretKey} /></label>
        <label>{t("secrets.name")}<input required bind:value={name} /></label>
        <label>{t("secrets.category")}
          <select bind:value={category}>
            {#each Object.entries(categories) as [key, title]}<option value={key}>{title}</option>{/each}
          </select>
        </label>
        <label>{t("secrets.desc")}<input bind:value={description} /></label>
        <label class="wide">{t("secrets.plaintext")}<input type="password" autocomplete="new-password" required={mode === "create"} bind:value={plaintext} /></label>
        <label class="wide">{t("secrets.allowedApps")}<input bind:value={allowedApps} /></label>
      </fieldset>
    {/if}
  </FormModal>
</div>

<style>
  .vault, .list { height: 100%; min-height: 0; position: relative; }
  .vault :global(.grid-toolbar) { flex-wrap: wrap; gap: 8px; }
  .list select { width: auto; }
  .list input { flex: 1 1 170px; min-width: 0; }
  .vault :global(.harbor-grid) { min-width: 1060px; }
  .vault :global(td:first-child), textarea { font-family: ui-monospace, monospace; }
  .vault :global(.modal-backdrop) { position: absolute; padding: 12px; }
  .vault :global(.modal-panel) { max-height: 100%; max-width: 100%; }
  .viewer :global(.footer-right button[type="button"]) { display: none; }
  .compact :global(.modal-panel) { max-width: 440px; }
  fieldset { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(230px, 100%), 1fr)); gap: 12px; border: none; padding: 0; margin: 0; min-width: 0; }
  label { display: grid; gap: 5px; min-width: 0; overflow-wrap: anywhere; }
  .wide { grid-column: 1 / -1; }
  [role=alert] { color: var(--danger); overflow-wrap: anywhere; }
  [role=status] { color: var(--success); }
</style>
