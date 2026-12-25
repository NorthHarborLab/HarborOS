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

  let {}: Record<string, never> = $props();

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

  const filteredPorts = $derived.by(() => {
    const q = portSearch.trim().toLowerCase();
    if (!q) return ports;
    return ports.filter(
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
      render: (r) => (r.pid ? `${r.processName || "process"} (PID ${r.pid})` : "—"),
    },
    {
      key: "isLoopback",
      title: t("net.col.scope"),
      width: "130px",
      render: (r) => (r.isLoopback ? t("net.scope.loopback") : t("net.scope.external")),
    },
  ]);

  const nicColumns = $derived<DataGridColumn<NetworkInterfaceAddressDto>[]>([
    { key: "name", title: en ? "Interface" : "网卡名称", width: "140px" },
    { key: "status", title: t("net.col.state"), width: "100px" },
    { key: "macAddress", title: "MAC", width: "165px", render: (r) => r.macAddress || "—" },
    {
      key: "addresses",
      title: "IPv4 / IPv6",
      render: (r) => r.addresses.join(", ") || "—",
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

  async function issuePreviewForPort(port: number, redirect = "/") {
    if (busy) return;
    busy = true;
    error = "";
    copied = false;
    try {
      previewPort = port;
      previewPath = redirect;
      issuedTicket = await hostApi.issuePreviewTicket(port, redirect);
      activeTab = "preview";
    } catch (err) {
      error = err instanceof Error ? err.message : en ? "Failed to issue preview ticket" : "签发预览票据失败";
    } finally {
      busy = false;
    }
  }

  async function copyBootstrapUrl() {
    if (!issuedTicket) return;
    await copyTextSafe(issuedTicket.bootstrapUrl);
    copied = true;
  }
</script>

<div class="net-layout">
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
    <div class="grid-region">
      <DataGrid
        columns={portColumns}
        rows={filteredPorts}
        rowKey={(r) => `${r.protocol}:${r.localAddress}:${r.port}`}
        actionsTitle={t("common.actions")}
        actionsWidth="130px"
        emptyText={en ? "No active listening sockets" : "未发现活动监听套接字"}
      >
        {#snippet actions(row)}
          {#if row.protocol.startsWith("tcp") && row.port >= 1024 && row.port !== 8080 && row.port !== 8081 && row.port !== 8082}
            <button
              type="button"
              class="link-btn"
              onclick={() => void issuePreviewForPort(row.port, "/")}
            >
              {t("net.previewBtn")}
            </button>
          {:else}
            <span class="muted-dash">—</span>
          {/if}
        {/snippet}
      </DataGrid>
    </div>
  {:else if activeTab === "interfaces"}
    <div class="grid-region">
      <DataGrid
        columns={nicColumns}
        rows={interfaces}
        rowKey={(r) => r.name}
        emptyText={en ? "No network interfaces detected" : "未检测到网络接口"}
      />
    </div>
  {:else}
    <div class="preview-card">
      <p class="preview-desc">{t("net.previewDesc")}</p>
      {#if devPreviewOrigin}
        <div class="origin-pill">
          <span>{en ? "Active :8082 Origin:" : "当前动态对齐 :8082 预览源:"}</span>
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

      {#if issuedTicket}
        <div class="ticket-box">
          <div class="ticket-meta">
            <span>127.0.0.1:{issuedTicket.port} → {issuedTicket.previewOrigin}</span>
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

  .search-input,
  .input {
    height: 30px;
    padding: 0 10px;
    border-radius: 6px;
    border: 1px solid var(--border-subtle);
    background: var(--surface-input, var(--surface-card));
    color: var(--text-primary);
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
    border: 1px solid var(--border-subtle);
    background: var(--surface-card);
    color: var(--text-primary);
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
    min-height: 0;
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

  .muted-dash {
    color: var(--text-muted);
  }

  .preview-card {
    display: flex;
    flex-direction: column;
    gap: 14px;
    padding: 16px;
    border-radius: 8px;
    border: 1px solid var(--border-subtle);
    background: var(--surface-card);
  }

  .preview-desc {
    margin: 0;
    font-size: 13px;
    line-height: 1.55;
    color: var(--text-secondary);
  }

  .origin-pill {
    display: inline-flex;
    align-items: center;
    gap: 8px;
    align-self: flex-start;
    padding: 5px 10px;
    border-radius: 6px;
    background: var(--surface-elevated, var(--surface-card));
    border: 1px solid var(--border-subtle);
    font-size: 12px;
    color: var(--text-secondary);
  }

  .preview-form {
    display: grid;
    grid-template-columns: 220px 1fr auto;
    align-items: end;
    gap: 10px;
  }

  .field {
    display: flex;
    flex-direction: column;
    gap: 5px;
    font-size: 12.5px;
    color: var(--text-secondary);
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
    border: 1px solid color-mix(in srgb, var(--accent) 45%, var(--border-subtle));
    background: color-mix(in srgb, var(--accent) 7%, var(--surface-card));
  }

  .ticket-meta {
    display: flex;
    justify-content: space-between;
    font-size: 12px;
    color: var(--text-secondary);
    font-family: var(--font-mono);
  }

  .ticket-url {
    display: block;
    padding: 8px 10px;
    border-radius: 5px;
    background: var(--surface-card);
    border: 1px solid var(--border-subtle);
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
