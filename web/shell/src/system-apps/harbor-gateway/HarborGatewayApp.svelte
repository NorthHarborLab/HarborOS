<script lang="ts">
  import { copyTextSafe } from "@harbor/app-sdk";
  import { m2cApi, type GatewayRouteDto, type GatewayRouteInput, type GatewayProbeResultDto } from "../../core/m2cApi";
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

  let copied = $state(false);
  let timer: ReturnType<typeof setTimeout>;
  onMount(() => () => clearTimeout(timer));

  async function copy(text: string) {
    copied = await copyTextSafe(text);
    clearTimeout(timer);
    if (copied) timer = setTimeout(() => copied = false, 2000);
    else error = en ? "Copy failed. Select and copy the text manually." : "复制失败，请手动选择并复制文本。";
  }

  let rows = $state.raw<GatewayRouteDto[]>([]);
  let tab = $state(0);
  let previewOpen = $state(false);
  const config = $derived(tab === 1);
  const labels = $derived(en ? ["Reverse proxy sites", "Generated configuration", "TLS certificates"]
    : ["反向代理站点", "生成配置预览", "TLS 证书概览"]);
  const tlsColumns = $derived<DataGridColumn<GatewayRouteDto>[]>([
    { key: "domain", title: t("gw.domain") },
    { key: "name", title: t("gw.name") },
    { key: "tlsMode", title: t("gw.tls"), render: row => row.tlsMode === "auto" ? (en ? "Automatic" : "自动")
      : row.tlsMode === "custom" ? (en ? "Custom" : "自定义") : (en ? "Off" : "未启用") },
    { key: "certSecretRef", title: t("gw.certSecret"), render: row => row.certSecretRef || "—" },
    { key: "enabled", title: t("common.enabled"), render: row => t(row.enabled ? "common.yes" : "common.no") },
  ]);
  let engine = $state<"caddy" | "nginx">("caddy");
  let text = $state("");
  let probe = $state.raw<GatewayProbeResultDto | null>(null);
  const healthy = $derived(en ? "Healthy" : "正常");
  const unhealthy = $derived(en ? "Unhealthy" : "异常");

  function health(status: string | null) {
    switch (status?.split(":")[0]?.toLowerCase()) {
      case "healthy": case "ok": case "up": return "🟢 " + healthy;
      case "unreachable": case "unhealthy": case "failed": case "down": case "error": return "🔴 " + unhealthy;
      default: return "○ " + (en ? "Unknown" : "未知");
    }
  }

  const columns = $derived<DataGridColumn<GatewayRouteDto>[]>([
    { key: "name", title: t("gw.name"), width: "136px" },
    { key: "domain", title: t("gw.domain") },
    { key: "pathPrefix", title: t("gw.pathPrefix"), width: "116px" },
    { key: "upstreamUrl", title: t("gw.upstream") },
    { key: "tlsMode", title: t("gw.tls"), width: "112px" },
    { key: "lastHealthStatus", title: t("gw.col.health"), width: "148px", render: r => health(r.lastHealthStatus) },
    { key: "enabled", title: t("common.enabled"), width: "80px", render: r => t(r.enabled ? "common.yes" : "common.no") },
  ]);

  async function refresh() {
    copied = false;
    probe = null;
    if (config) {
      text = "";
      text = (await m2cApi.previewGatewayConfig(engine)).configText;
    } else {
      rows = (await m2cApi.listGatewayRoutes()).items;
    }
  }

  async function check(row: GatewayRouteDto) {
    probe = null;
    probe = await m2cApi.probeGatewayRoute(row.id);
    rows = (await m2cApi.listGatewayRoutes()).items;
  }

  function fields(r?: GatewayRouteDto) {
    return {
      name: r?.name ?? "", domain: r?.domain ?? "", pathPrefix: r?.pathPrefix ?? "/",
      upstreamUrl: r?.upstreamUrl ?? "", tlsMode: r?.tlsMode ?? "auto",
      certSecretRef: r?.certSecretRef ?? "", preserveHost: r?.preserveHost ?? true,
      websocketEnabled: r?.websocketEnabled ?? true, enabled: r?.enabled ?? true,
    };
  }
  let selected = $state.raw<GatewayRouteDto>();
  let draft = $state(fields());
  let mode = $state<"edit" | "delete" | null>(null);

  function open(next: typeof mode, row?: GatewayRouteDto) {
    selected = row;
    draft = fields(row);
    mode = next;
    error = "";
  }

  async function save() {
    if (mode === "delete" && selected) {
      await m2cApi.deleteGatewayRoute(selected.id);
    } else {
      const input: GatewayRouteInput = {
        ...draft, name: draft.name.trim(), domain: draft.domain.trim(),
        upstreamUrl: draft.upstreamUrl.trim(), pathPrefix: draft.pathPrefix.trim(),
        certSecretRef: draft.tlsMode === "custom" ? draft.certSecretRef.trim() : null,
      };
      if (selected) await m2cApi.updateGatewayRoute(selected.id, input);
      else await m2cApi.createGatewayRoute(input);
    }
    open(null);
    await refresh();
  }
</script>

<div class="app">
  <div class="content" inert={!!mode || previewOpen} onmouseover={showOverflow} onfocus={showOverflow} role="presentation">
    <div class="toolbar">
      {#each labels as label, index}
        <button class={["button tab-btn", { active: tab === index }]} disabled={busy} aria-pressed={tab === index}
          onclick={() => { tab = index; void run(refresh); }}>{label}</button>
      {/each}
      {#if config}
        <select aria-label={en ? "Proxy engine" : "代理引擎"} disabled={busy} value={engine}
          onchange={event => {
            engine = event.currentTarget.value === "nginx" ? "nginx" : "caddy";
            void run(refresh);
          }}>
          <option value="caddy">Caddy</option><option value="nginx">Nginx</option>
        </select>
        <button class="button" disabled={busy || !text} onclick={() => previewOpen = true}>{en ? "Expand" : "展开预览"}</button>
        <button class="button primary" disabled={busy || !text} onclick={() => run(() => copy(text))}>
          {copied ? (en ? "Copied" : "已复制") : (en ? "Copy config" : "复制配置")}
        </button>
      {:else if tab === 0}
        <button class="button primary" disabled={busy} onclick={() => open("edit")}><Plus size={14}/>{t("gw.addRoute")}</button>
      {/if}
      <button class="button" disabled={busy} onclick={() => run(refresh)}><RefreshCw size={14}/>{t("common.refresh")}</button>
    </div>
    {#if error && !mode}<div role="alert">{error}</div>{/if}
    {#if config}
      <pre>{text}</pre>
    {:else if tab === 2}
      <div class="overview">
        <strong>{en ? "TLS enabled" : "已设置 TLS"} · {rows.filter(r => r.tlsMode !== "none").length.toLocaleString(harborEnv.locale)} / {rows.length.toLocaleString(harborEnv.locale)}</strong>
        {en ? "Route settings only. Issuance and expiry data are unavailable." : "仅展示路由配置，未提供证书签发状态与有效期。"}
      </div>
      <DataGrid {rows} columns={tlsColumns} rowKey={r => r.id} loading={busy}
        emptyText={en ? "No sites" : "暂无站点"} actionsTitle={t("common.actions")} actionsWidth="90px">
        {#snippet actions(row)}
          <button class="table-row-action" disabled={busy} onclick={() => open("edit", row)}>{t("common.edit")}</button>
        {/snippet}
      </DataGrid>
    {:else}
      {#if probe}
        <div role="status" class={["probe", { failed: !probe.healthy }]}>
          <strong>{rows.find(r => r.id === probe?.id)?.name} · {probe.healthy ? healthy : unhealthy}</strong>
          {#if probe.statusCode} · HTTP {probe.statusCode}{/if} · {probe.latencyMs.toLocaleString(harborEnv.locale)} ms
          {#if probe.detail === "unreachable"} · {en ? "Upstream unreachable" : "无法连接上游服务"}{/if}
        </div>
      {/if}
      <DataGrid {rows} {columns} rowKey={r => r.id} loading={busy} emptyText={en ? "No routes" : "暂无代理路由"}
        actionsTitle={t("common.actions")} actionsWidth={en ? "244px" : "188px"}>
        {#snippet actions(row)}
          <button class="table-row-action" disabled={busy} onclick={() => run(() => check(row))}>{t("gw.probe")}</button>
          <button class="table-row-action" disabled={busy} onclick={() => open("edit", row)}>{t("common.edit")}</button>
          <button class="table-row-action danger" disabled={busy} onclick={() => open("delete", row)}>{t("common.delete")}</button>
        {/snippet}
      </DataGrid>
    {/if}
  </div>
  <FormModal open={previewOpen} title={labels[1] + " · " + engine} saving={busy}
    confirmLabel={copied ? (en ? "Copied" : "已复制") : (en ? "Copy config" : "复制配置")}
    cancelLabel={en ? "Close" : "关闭"} onclose={() => previewOpen = false} onconfirm={() => run(() => copy(text))}>
    {#if error}<p role="alert">{error}</p>{/if}
    <pre>{text}</pre>
  </FormModal>
  <FormModal open={!!mode} title={t(mode === "delete" ? "common.delete" : selected ? "gw.editRoute" : "gw.addRoute")}
    maximizable={mode !== "delete"} saving={busy} resetLabel={t("common.reset")} cancelLabel={t("common.cancel")}
    confirmLabel={t(mode === "delete" ? "common.delete" : "common.save")} onclose={() => open(null)}
    onreset={mode === "edit" ? () => open("edit", selected) : undefined} onconfirm={() => run(save)}>
    {#if error}<p role="alert">{error}</p>{/if}
    {#if mode === "delete" && selected}
      <strong>{en ? `Delete route “${selected.name}”?` : `确认删除路由“${selected.name}”？`}</strong>
    {:else}
      <fieldset disabled={busy}>
        <label>{t("gw.name")}<input required bind:value={draft.name}/></label>
        <label>{t("gw.domain")}<input required bind:value={draft.domain}/></label>
        <label>{t("gw.pathPrefix")}<input required bind:value={draft.pathPrefix}/></label>
        <label>{t("gw.upstream")}<input required type="url" bind:value={draft.upstreamUrl}/></label>
        <label>{t("gw.tls")}<select bind:value={draft.tlsMode}>
          <option value="auto">{en ? "Automatic" : "自动"}</option>
          <option value="none">{en ? "None" : "无"}</option>
          <option value="custom">{en ? "Custom" : "自定义"}</option>
        </select></label>
        <label>{t("gw.certSecret")}<input required disabled={draft.tlsMode !== "custom"} bind:value={draft.certSecretRef}/></label>
        <Switch label={t("gw.preserveHost")} bind:checked={draft.preserveHost}/>
        <Switch label={t("gw.websocket")} bind:checked={draft.websocketEnabled}/>
        <Switch label={t("common.enabled")} bind:checked={draft.enabled}/>
      </fieldset>
    {/if}
  </FormModal>
</div>

<style>
  .app { font-variant-numeric: tabular-nums; }
  .overview, .toolbar { padding: 10px; background: var(--surface); border: 1px solid var(--border); border-radius: 8px; }
  .overview { display: flex; gap: 12px; flex-wrap: wrap; font-size: 12px; }
  .overview strong { color: var(--accent); }
  :global(.modal-body) pre { max-height: 55vh; }
  .app { position: relative; height: 100%; min-height: 0; }
  .content { display: flex; flex-direction: column; gap: 8px; height: 100%; overflow: auto; }
  .toolbar { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; }
  .content :global(.harbor-grid-wrap) { flex: 1; min-height: 120px; }
  .app :global(.modal-backdrop) { position: absolute; padding: 12px; }
  .app :global(.modal-panel) { max-height: 100%; max-width: 100%; }
  fieldset { display: grid; gap: 14px; padding: 0; margin: 0; border: 0; min-width: 0; }
  label { display: grid; gap: 5px; min-width: 0; }
  [role=alert] { color: var(--danger); overflow-wrap: anywhere; }
  fieldset { grid-template-columns: repeat(auto-fit, minmax(min(250px, 100%), 1fr)); }
  .tab-btn { background: transparent; border-color: transparent; }
  .tab-btn.active { background: var(--accent-soft); box-shadow: inset 0 -2px var(--accent); }
  .toolbar select { width: auto; }
  pre { flex: 1; min-height: 100px; margin: 0; padding: 14px; overflow: auto; background: var(--surface); border: 1px solid var(--border); border-radius: 6px; font: 13px/1.6 ui-monospace, monospace; user-select: text; }
  .content :global(.harbor-grid) { min-width: 1210px; }
  [role=status] { padding: 10px; border-radius: 6px; overflow-wrap: anywhere; background: var(--success-soft); color: var(--success); }
  .failed { background: var(--danger-soft); color: var(--danger); }
</style>
