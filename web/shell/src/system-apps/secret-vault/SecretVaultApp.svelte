<script lang="ts">
  import { untrack } from "svelte";
  import { copyTextSafe, formatDesktopDateTime } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, FormModal, type DataGridColumn } from "@harbor/ui";
  import { Folder, Plus, RefreshCw } from "@lucide/svelte";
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
  let folder = $state("");
  const folders = $derived.by(() => {
    const prefixes = new Map<string, number>();
    for (const row of records) {
      for (const match of row.secretKey.matchAll(/[/:]/g)) {
        const prefix = row.secretKey.slice(0, match.index + 1);
        prefixes.set(prefix, (prefixes.get(prefix) ?? 0) + 1);
      }
    }
    return [...prefixes].sort(([a], [b]) => a.localeCompare(b, harborEnv.locale));
  });
  let format = $state("text");
  let multiline = $state(false);
  let pairs = $state([{ key: "", value: "" }]);
  let seconds = $state(30);
  let reference = $state(false);
  $effect(() => {
    if (mode !== "view") return;
    const deadline = Date.now() + 30000;
    seconds = 30;
    function check() {
      seconds = Math.max(0, Math.ceil((deadline - Date.now()) / 1000));
      if (!seconds) close();
    }
    const interval = setInterval(check, 500);
    document.addEventListener("visibilitychange", check);
    return () => {
      clearInterval(interval);
      document.removeEventListener("visibilitychange", check);
    };
  });

  function validateJson(pretty = false) {
    error = "";
    try {
      const value = JSON.parse(plaintext);
      if (pretty) plaintext = JSON.stringify(value, null, 2);
      return true;
    } catch {
      error = en ? "Invalid JSON. Check the syntax." : "JSON 无效，请检查语法。";
      return false;
    }
  }

  async function copyReference(row: Row) {
    reference = true;
    copied = await copyTextSafe("vault:kv:" + row.secretKey);
    if (!copied) error = en ? "Copy failed" : "复制失败";
    timer = setTimeout(() => copied = false, 2200);
  }

  const query = $derived(search.trim().toLowerCase());
  const rows = $derived(records.filter(row =>
    row.secretKey.startsWith(folder) && (!filter || row.category === filter) && (!query ||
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
    reference = false;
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
    if (!records.some(row => row.secretKey.startsWith(folder))) folder = "";
  }

  function open(next: "create" | "edit" | "delete", row?: Row) {
    error = "";
    format = "text";
    multiline = false;
    mode = next;
    id = row?.id ?? "";
    secretKey = row?.secretKey ?? folder;
    name = row?.name ?? "";
    category = row?.category ?? "generic";
    description = row?.description ?? "";
    allowedApps = row?.allowedAppIds.join(", ") ?? "";
    plaintext = "";
  }

  function close() {
    plaintext = "";
    pairs = [{ key: "", value: "" }];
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
      if (format === "json" && (plaintext || mode === "create") && !validateJson()) return;
      if (format === "kv") {
        const entries = pairs.filter(p => p.key || p.value).map(p => [p.key.trim(), p.value] as const);
        if (entries.some(([key]) => !key) || new Set(entries.map(([key]) => key)).size !== entries.length ||
          (!entries.length && mode === "create")) {
          error = en ? "Enter unique, non-empty keys." : "键名不能为空或重复。";
          return;
        }
        plaintext = entries.length ? JSON.stringify(Object.fromEntries(entries)) : "";
      }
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
  <aside inert={mode !== null}>
    <button aria-pressed={!folder} onclick={() => folder = ""}><Folder size={15}/>{en ? "All" : "全部"} <small>{records.length}</small></button>
    {#each folders as [prefix, count]}
      <button aria-pressed={folder === prefix} onclick={() => folder = prefix}>
        <Folder size={15}/><span title={prefix}>{prefix}</span><small>{count}</small>
      </button>
    {/each}
  </aside>
  <div inert={mode !== null} class="list" {@attach cellTitles}>
    <DataGrid {rows} {columns} rowKey={row => row.id} loading={busy}
      emptyText={en ? "No secrets found" : "暂无匹配的密钥"} actionsTitle={t("common.actions")} actionsWidth={en ? "400px" : "312px"}>
      {#snippet toolbar()}
        <select aria-label={t("secrets.category")} bind:value={filter}>
          <option value="">{t("audit.allCategories")}</option>
          {#each Object.entries(categories) as [key, title]}<option value={key}>{title}</option>{/each}
        </select>
        <input type="search" bind:value={search} placeholder={en ? "Search secrets or app IDs" : "搜索密钥或应用 ID"} aria-label={en ? "Search secrets" : "搜索密钥"} />
        <button class="button" disabled={busy} onclick={() => perform(refresh)}><RefreshCw size={14} />{t("common.refresh")}</button>
        <button class="button primary" disabled={busy} onclick={() => open("create")}><Plus size={15} />{t("secrets.create")}</button>
        {#if copied}<span role="status">{reference ? (en ? "Reference copied" : "引用已复制") : t("secrets.copied")}</span>{/if}
        {#if error && !mode}<span role="alert">{error}</span>{/if}
      {/snippet}
      {#snippet actions(row)}
        <button class="table-row-action" disabled={busy} title={"vault:kv:" + row.secretKey} onclick={() => perform(() => copyReference(row))}>{en ? "Copy ref" : "复制引用"}</button>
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
      <p>{en ? "Hides in" : "自动隐藏倒计时"} · {seconds} s</p>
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
        <label class="wide">{t("secrets.plaintext")}
          <select bind:value={format} onchange={() => {
            error = "";
            if (plaintext.includes("\n")) multiline = true;
          }}>
            <option value="text">{en ? "Text" : "文本"}</option><option value="json">JSON</option><option value="kv">KV</option>
          </select>
        </label>
        {#if format === "kv"}
          {#each pairs as pair, i}
            <div class="wide pair">
              <input placeholder={en ? "Key" : "键名"} bind:value={pair.key} />
              <input type="password" autocomplete="new-password" placeholder={en ? "Value" : "值"} bind:value={pair.value} />
              <button type="button" class="button" aria-label={t("common.delete")} disabled={pairs.length === 1} onclick={() => pairs.splice(i,1)}>−</button>
            </div>
          {/each}
          <button type="button" class="button" onclick={() => pairs.push({key:"",value:""})}>{en ? "Add key" : "添加键值对"}</button>
        {:else}
          {#if format === "text" && !multiline}
            <input class="wide" type="password" aria-label={t("secrets.plaintext")} autocomplete="new-password" required={mode === "create"} bind:value={plaintext} />
            <button class="button" type="button" onclick={() => multiline = true}>
              {en ? "Show and edit multiline text" : "显示并编辑多行文本"}
            </button>
          {:else}
          <textarea class="wide" aria-label={t("secrets.plaintext")} required={mode === "create"} rows="5" spellcheck={false} autocomplete="off" bind:value={plaintext}></textarea>
          {/if}
          {#if format === "json"}<button class="button" type="button" onclick={() => validateJson(true)}>{en ? "Format JSON" : "格式化 JSON"}</button>{/if}
        {/if}
        {#if mode === "edit"}<small class="wide">{en ? "Leave blank to keep the current secret." : "留空保留原密钥。"}</small>{/if}
        <label class="wide">{t("secrets.allowedApps")}<input bind:value={allowedApps} /></label>
      </fieldset>
    {/if}
  </FormModal>
</div>

<style>
  .list { container-type:inline-size; }
  @container (min-width:610px) {
    .list :global(td:last-child:not(:first-child)), .list :global(th:last-child) {
      position:sticky; right:0; background:var(--surface); box-shadow:-1px 0 var(--border);
    }
    .list :global(th:last-child) { background:var(--surface-muted); z-index:3; }
  }
  .vault { display:flex; gap:10px; }
  .list { flex:1; min-width:0; }
  aside { width:clamp(120px,20%,220px); overflow:auto; border-right:1px solid var(--border); padding-right:8px; }
  aside button { width:100%; display:flex; align-items:center; gap:8px; border:none; border-radius:5px; background:transparent; padding:10px; color:var(--text); cursor:pointer; }
  aside button:hover { background:var(--surface-muted); }
  aside button[aria-pressed=true] { background:var(--accent-subtle); box-shadow:inset 3px 0 var(--accent); }
  aside span { overflow:hidden; white-space:nowrap; text-overflow:ellipsis; }
  small { margin-left:auto; color:var(--text-muted); }
  .pair { display:flex; gap:8px; }
  .pair input { min-width:0; flex:1; }
  .vault, .list { height: 100%; min-height: 0; position: relative; }
  .vault :global(.grid-toolbar) { flex-wrap: wrap; gap: 8px; }
  .list select { width: auto; }
  .list input { flex: 1 1 170px; min-width: 0; }
  .vault :global(.harbor-grid) { min-width: 1140px; }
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
