<script lang="ts">
  import { untrack } from "svelte";
  import { copyTextSafe } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, type DataGridColumn } from "@harbor/ui";
  import { ExternalLink, Globe, Network, RefreshCw, Shield } from "@lucide/svelte";
  import {
    hostApi,
    type DevPreviewTicketDto,
    type ListeningPortDto,
    type NetworkInterfaceAddressDto,
  } from "../../core/hostApi";
  import { t } from "../../i18n/messages";

  let { onPrefillFirewallPort }: {
    onPrefillFirewallPort?: (port: number, protocol: string) => void;
  } = $props();

  const en = $derived(harborEnv.locale === "en-US");
  let activeTab = $state<"ports" | "interfaces" | "preview">("ports");
  let ports = $state.raw<ListeningPortDto[]>([]);
  let interfaces = $state.raw<NetworkInterfaceAddressDto[]>([]);
  let devPreviewOrigin = $state("");
  let portSearch = $state("");
  let previewPort = $state(5173);
  let previewPath = $state("/");
  let issuedTicket = $state<DevPreviewTicketDto | null>(null);
  let copied = $state(false);
  let busy = $state(false);
  let error = $state("");

  let exposure = $state(0);
  let embedded = $state("");
  const localCount = $derived(ports.filter(p => p.isLoopback).length);
  const counts = $derived([ports.length, localCount, ports.length - localCount]);
  const scopes = $derived([en ? "All" : "全部", t("net.scope.loopback"), t("net.scope.external")]);

  const filteredPorts = $derived.by(() => {
    const q = portSearch.trim().toLowerCase();
    const scoped = ports.filter(p => !exposure || p.isLoopback === (exposure === 1));
    if (!q) return scoped;
    return scoped.filter(
      (p) =>
        String(p.port).includes(q) ||
        p.protocol.toLowerCase().includes(q) ||
        p.localAddress.toLowerCase().includes(q) ||
        p.processName.toLowerCase().includes(q),
    );
  });

  const portColumns = $derived<DataGridColumn<ListeningPortDto>[]>([
    { key: "protocol", title: t("net.col.proto"), width: "80px", render: (r) => r.protocol.toUpperCase() },
    { key: "localAddress", title: t("net.col.addr"), width: "160px" },
    { key: "port", title: t("net.col.port"), width: "90px", align: "right" },
    { key: "state", title: t("net.col.state"), width: "95px" },
    {
      key: "processName",
      title: t("net.col.proc"),
      render: (r) => (r.pid ? `${r.processName || (en ? "Process" : "进程")} (PID ${r.pid})` : "—"),
    },
    {
      key: "isLoopback",
      title: t("net.col.scope"),
      width: "130px",
      render: (r) => (r.isLoopback ? t("net.scope.loopback") : t("net.scope.external")),
    },
  ]);

  $effect(() => {
    untrack(() => {
      void refreshSnapshot();
    });
  });

  async function refreshSnapshot() {
    if (busy) return;
    busy = true;
    error = "";
    try {
      const snap = await hostApi.getNetworkSnapshot();
      ports = snap.listeningPorts;
      interfaces = snap.interfaces;
      devPreviewOrigin = snap.devPreviewOrigin;
    } catch (err) {
      error = err instanceof Error ? err.message : en ? "Failed to query host network" : "查询宿主机网络失败";
    } finally {
      busy = false;
    }
  }

  async function issuePreviewForPort(port: number, redirect = "/", embed = false) {
    if (busy) return;
    busy = true;
    error = "";
    copied = false;
    try {
      previewPort = port;
      previewPath = redirect;
      issuedTicket = null;
      embedded = "";
      const ticket = await hostApi.issuePreviewTicket(port, redirect);
      if (embed) embedded = ticket.bootstrapUrl;
      else issuedTicket = ticket;
      activeTab = "preview";
    } catch (err) {
      error = err instanceof Error ? err.message : en ? "Failed to issue preview ticket" : "签发预览票据失败";
    } finally {
      busy = false;
    }
  }

  async function launchTab(port: number) {
    if (busy) return;
    // Open during the user gesture so the ticket request cannot trigger popup blocking.
    const tab = window.open("about:blank", "_blank");
    if (!tab) {
      await issuePreviewForPort(port);
      return;
    }
    tab.opener = null;
    busy = true;
    error = "";
    try {
      const ticket = await hostApi.issuePreviewTicket(port, "/");
      tab.location.replace(ticket.bootstrapUrl);
    } catch (cause) {
      tab.close();
      error = cause instanceof Error ? cause.message : en ? "Preview failed" : "预览失败";
    } finally {
      busy = false;
    }
  }

  async function copyBootstrapUrl() {
    if (!issuedTicket) return;
    copied = await copyTextSafe(issuedTicket.bootstrapUrl);
    if (!copied) error = en ? "Copy failed. Select the link manually." : "复制失败，请手动选择链接。";
  }
</script>

<div class="net-layout">
  <div class="metrics">
    {#each [t("net.tab.interfaces"), t("net.tab.ports"), ...scopes.slice(1)] as label, index}
      <div><span>{label}</span><strong>{[interfaces.length, ...counts][index].toLocaleString(harborEnv.locale)}</strong></div>
    {/each}
  </div>
  <div class="net-toolbar">
    <div class="tab-group">
      <button
        type="button"
        class={["tab-btn", { active: activeTab === "ports" }]}
        onclick={() => (activeTab = "ports")}
      >
        <Network size={14} />
        <span>{t("net.tab.ports")}</span>
      </button>
      <button
        type="button"
        class={["tab-btn", { active: activeTab === "interfaces" }]}
        onclick={() => (activeTab = "interfaces")}
      >
        <Globe size={14} />
        <span>{t("net.tab.interfaces")}</span>
      </button>
      <button
        type="button"
        class={["tab-btn", { active: activeTab === "preview" }]}
        onclick={() => (activeTab = "preview")}
      >
        <Shield size={14} />
        <span>{t("net.tab.preview")}</span>
      </button>
    </div>

    <div class="toolbar-right">
      {#if activeTab === "ports"}
        <input
          class="search-input"
          aria-label={t("net.searchPort")}
          bind:value={portSearch}
          placeholder={t("net.searchPort")}
        />
      {/if}
      <button type="button" class="btn" disabled={busy} onclick={() => void refreshSnapshot()}>
        <RefreshCw size={14} />
        <span>{t("common.refresh")}</span>
      </button>
    </div>
  </div>

  {#if error}
    <div class="error-banner">{error}</div>
  {/if}

  {#if activeTab === "ports"}
    <div class="tab-group">
      {#each scopes as label, index}
        <button class={["scope", { selected: exposure === index }]} aria-pressed={exposure === index}
          onclick={() => exposure = index}>{label} · {counts[index].toLocaleString(harborEnv.locale)}</button>
      {/each}
    </div>
    <div class="grid-region">
      <DataGrid
        columns={portColumns}
        rows={filteredPorts}
        rowKey={(r) => `${r.protocol}:${r.localAddress}:${r.port}:${r.pid}`}
        actionsTitle={t("common.actions")}
        actionsWidth={en ? "238px" : "180px"} loading={busy}
        emptyText={en ? "No active listening sockets" : "未发现活动监听套接字"}
      >
        {#snippet actions(row)}
          {#if row.protocol.toLowerCase().startsWith("tcp") && row.port >= 1024}
            <button
              type="button"
              class="link-btn"
              disabled={busy} onclick={() => void issuePreviewForPort(row.port, "/", true)}
            >
              {en ? "Embed :83" : "内嵌 :83"}
            </button>
            <button class="link-btn" title={t("net.openPreview")} aria-label={t("net.openPreview")}
              disabled={busy} onclick={() => launchTab(row.port)}><ExternalLink size={14}/></button>
          {/if}
          {#if !row.isLoopback && onPrefillFirewallPort}
            <button class="link-btn" onclick={() => onPrefillFirewallPort?.(row.port, row.protocol)}>
              <Shield size={13}/> {en ? "Firewall" : "防火墙"}
            </button>
          {/if}
        {/snippet}
      </DataGrid>
    </div>
  {:else if activeTab === "interfaces"}
    <div class="interfaces">
      {#each interfaces as nic (nic.name)}
        <article>
          <header><Network size={16}/><strong>{nic.name}</strong><span>{nic.status}</span></header>
          <small>MAC · {nic.macAddress || "—"}</small>
          {#each nic.addresses as address}<code>{address}</code>{/each}
        </article>
      {:else}
        {en ? "No network interfaces detected" : "未检测到网络接口"}
      {/each}
    </div>
  {:else}
    <div class="preview-card">
      <p class="preview-desc">{t("net.previewDesc")}</p>
      {#if devPreviewOrigin}
        <div class="origin-pill">
          <span>{en ? "Active :83 Origin:" : "当前动态对齐 :83 预览源:"}</span>
          <code>{devPreviewOrigin}</code>
        </div>
      {/if}

      <form
        class="preview-form"
        onsubmit={(e) => {
          e.preventDefault();
          void issuePreviewForPort(Number(previewPort), previewPath);
        }}
      >
        <label class="field">
          <span>{t("net.previewPort")}</span>
          <input
            type="number"
            min={1024}
            max={65535}
            class="input mono"
            bind:value={previewPort}
            required
          />
        </label>
        <label class="field">
          <span>{t("net.previewPath")}</span>
          <input class="input mono" bind:value={previewPath} required placeholder="/" />
        </label>
        <div class="form-btn-row">
          <button type="submit" class="btn primary" disabled={busy}>
            <span>{t("net.issueTicket")}</span>
          </button>
        </div>
      </form>

      <div class="ticket-actions">
        <button class="btn" disabled={busy || !(previewPort >= 1024 && previewPort <= 65535) || !previewPath}
          onclick={() => issuePreviewForPort(previewPort, previewPath, true)}>
          {en ? "Embed preview" : "内嵌预览"}
        </button>
        {#if embedded}
          <button class="btn" onclick={() => embedded = ""}>{en ? "Close preview" : "关闭预览"}</button>
        {/if}
      </div>
      {#if embedded}
        <iframe title={t("net.tab.preview")} src={embedded} sandbox="allow-scripts allow-forms allow-same-origin" referrerpolicy="no-referrer"></iframe>
      {/if}
      {#if issuedTicket}
        <div class="ticket-box">
          <div class="ticket-meta">
            <span>:{issuedTicket.port} → {issuedTicket.previewOrigin}</span>
            <span>TTL: {issuedTicket.expiresInSeconds}s</span>
          </div>
          <code class="ticket-url">{issuedTicket.bootstrapUrl}</code>
          <div class="ticket-actions">
            <a
              class="btn primary link-button"
              href={issuedTicket.bootstrapUrl}
              target="_blank"
              rel="noopener noreferrer"
            >
              <ExternalLink size={14} />
              <span>{t("net.openPreview")}</span>
            </a>
            <button type="button" class="btn" onclick={() => void copyBootstrapUrl()}>
              <span>{copied ? t("net.previewCopied") : t("net.copyPreviewUrl")}</span>
            </button>
          </div>
        </div>
      {/if}
    </div>
  {/if}
</div>

<style>
  .net-layout {
    display: flex;
    flex-direction: column;
    height: 100%;
    min-height: 0;
    gap: 8px;
    padding: 10px 12px;
    font-variant-numeric: tabular-nums;
  }

  .net-toolbar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
    flex-wrap: wrap;
    min-height: 36px;
  }

  .tab-group,
  .toolbar-right {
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
    border: 1px solid var(--border);
    background: var(--surface);
    color: var(--text-muted);
    font-size: 12.5px;
    cursor: pointer;
  }

  .tab-btn.active {
    background: var(--accent-soft);
    color: var(--text);
    border-color: transparent;
    box-shadow: inset 0 -2px var(--accent);
  }

  .search-input,
  .input {
    height: 30px;
    padding: 0 10px;
    border-radius: 6px;
    border: 1px solid var(--border);
    background: var(--surface-input, var(--surface));
    color: var(--text);
    font-size: 12.5px;
  }

  .search-input {
    width: 230px;
  }

  .mono {
    font-family: var(--font-mono);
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
    border: 1px solid var(--border);
    background: var(--surface);
    color: var(--text);
    font-size: 12.5px;
    text-decoration: none;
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
    min-height: 160px;
  }

  .link-btn {
    border: none;
    background: transparent;
    padding: 0;
    color: var(--accent);
    font-size: 12.5px;
    cursor: pointer;
    white-space: nowrap;
  }

  .link-btn:hover {
    text-decoration: underline;
  }

  .metrics, .interfaces { display: grid; gap: 8px; grid-template-columns: repeat(auto-fit, minmax(min(210px, 100%), 1fr)); align-content: start; }
  .metrics { grid-template-columns: repeat(4, 1fr); }
  .metrics div, article { display: grid; gap: 6px; border: 1px solid var(--border); background: var(--surface); border-radius: 8px; padding: 12px; overflow-wrap: anywhere; }
  .metrics span, small { color: var(--text-muted); font-size: 12px; }
  .metrics strong { font-size: 21px; font-weight: 600; }
  .metrics div:last-child strong { color: var(--warning); }
  header { display: flex; align-items: center; gap: 8px; }
  header span { margin-left: auto; color: var(--accent); }
  .scope { color: var(--text); background: var(--control); border: 1px solid var(--border); border-radius: 16px; padding: 5px 12px; cursor: pointer; }
  .scope.selected { background: var(--accent-soft); border-color: var(--accent); }
  .grid-region :global(.harbor-grid) { min-width: 960px; }
  .link-btn { display: inline-flex; align-items: center; gap: 4px; }
  .net-layout { overflow: auto; }
  .preview-card { flex: 1 0 auto; }
  iframe { flex: 1; min-height: 260px; border: 1px solid var(--border); border-radius: 6px; }

  .preview-card {
    display: flex;
    flex-direction: column;
    gap: 14px;
    padding: 16px;
    border-radius: 8px;
    border: 1px solid var(--border);
    background: var(--surface);
  }

  .preview-desc {
    margin: 0;
    font-size: 13px;
    line-height: 1.55;
    color: var(--text-muted);
  }

  .origin-pill {
    display: inline-flex;
    align-items: center;
    gap: 8px;
    align-self: flex-start;
    padding: 5px 10px;
    border-radius: 6px;
    background: var(--surface-elevated, var(--surface));
    border: 1px solid var(--border);
    font-size: 12px;
    color: var(--text-muted);
  }

  .preview-form {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(min(220px, 100%), 1fr));
    align-items: end;
    gap: 10px;
  }

  .field {
    display: flex;
    flex-direction: column;
    gap: 5px;
    font-size: 12.5px;
    color: var(--text-muted);
  }

  .form-btn-row {
    display: flex;
    align-items: center;
  }

  .ticket-box {
    display: flex;
    flex-direction: column;
    gap: 10px;
    padding: 12px;
    border-radius: 6px;
    border: 1px solid color-mix(in srgb, var(--accent) 45%, var(--border));
    background: color-mix(in srgb, var(--accent) 7%, var(--surface));
  }

  .ticket-meta {
    display: flex;
    justify-content: space-between;
    font-size: 12px;
    color: var(--text-muted);
    font-family: var(--font-mono);
  }

  .ticket-url {
    display: block;
    padding: 8px 10px;
    border-radius: 5px;
    background: var(--surface);
    border: 1px solid var(--border);
    font-family: var(--font-mono);
    font-size: 12px;
    word-break: break-all;
  }

  .ticket-actions {
    display: flex;
    align-items: center;
    gap: 8px;
  }

  .link-button {
    color: var(--on-accent);
  }

  @media (max-width: 720px) {
    .preview-form {
      grid-template-columns: 1fr;
    }
  }
</style>
