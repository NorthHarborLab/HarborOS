<script lang="ts">
  import { formatDesktopDateTime } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, FormModal, Switch, type DataGridColumn } from "@harbor/ui";
  import { Plus, RefreshCw } from "@lucide/svelte";
  import {
    systemApi,
    type AiInvocationDto,
    type AiModelDto,
    type AiProviderDto,
  } from "../../core/systemApi";
  import { t } from "../../i18n/messages";

  let {}: Record<string, never> = $props();

  let activeTab = $state<"providers" | "models" | "ledger">("providers");
  let providers = $state<AiProviderDto[]>([]);
  let models = $state<AiModelDto[]>([]);
  let invocations = $state<AiInvocationDto[]>([]);
  let totalCost = $state("0.000000");
  let loading = $state(false);
  let saving = $state(false);
  let errorMsg = $state("");

  // Provider Modal
  let provOpen = $state(false);
  let editProvId = $state<string | null>(null);
  let provName = $state("");
  let provProtocol = $state("openai-compatible");
  let provBaseUrl = $state("https://api.openai.com/v1");
  let provSecretRef = $state("");
  let provEnabled = $state(true);

  // Model Modal
  let modOpen = $state(false);
  let editModId = $state<string | null>(null);
  let modProviderId = $state("");
  let modLogicalName = $state("");
  let modUpstream = $state("");
  let modInPrice = $state("0.50");
  let modOutPrice = $state("1.50");
  let modDefault = $state(true);
  let modEnabled = $state(true);

  const providerCols = $derived<DataGridColumn<AiProviderDto>[]>([
    { key: "name", title: t("ai.providerName"), width: "170px" },
    { key: "protocol", title: "Protocol", width: "150px" },
    { key: "baseUrl", title: t("ai.baseUrl") },
    {
      key: "secretKeyRef",
      title: t("ai.apiKeyRef"),
      width: "160px",
      render: (r) => r.secretKeyRef ?? "—",
    },
    {
      key: "enabled",
      title: t("users.col.status"),
      width: "90px",
      render: (r) => (r.enabled ? t("common.enabled") : t("common.disabled")),
    },
  ]);

  const modelCols = $derived<DataGridColumn<AiModelDto>[]>([
    {
      key: "logicalName",
      title: t("ai.logicalName"),
      width: "190px",
      render: (r) => (r.isDefault ? `★ ${r.logicalName}` : r.logicalName),
    },
    { key: "providerName", title: t("ai.providerName"), width: "150px" },
    { key: "upstreamModel", title: t("ai.upstreamModel") },
    { key: "inputPricePer1M", title: t("ai.inputPrice"), width: "150px", numeric: true },
    { key: "outputPricePer1M", title: t("ai.outputPrice"), width: "150px", numeric: true },
    {
      key: "enabled",
      title: t("users.col.status"),
      width: "90px",
      render: (r) => (r.enabled ? t("common.enabled") : t("common.disabled")),
    },
  ]);

  const ledgerCols = $derived<DataGridColumn<AiInvocationDto>[]>([
    {
      key: "createdAtMs",
      title: t("audit.col.time"),
      width: "175px",
      numeric: true,
      render: (r) => formatDesktopDateTime(r.createdAtMs, harborEnv.locale, harborEnv.timeZoneId),
    },
    { key: "modelLogicalName", title: t("ai.logicalName"), width: "150px" },
    { key: "callerSource", title: "Source", width: "130px" },
    { key: "promptTokens", title: "Prompt", width: "90px", numeric: true },
    { key: "completionTokens", title: "Output", width: "90px", numeric: true },
    {
      key: "costDecimal",
      title: "Cost ($)",
      width: "110px",
      numeric: true,
      render: (r) => `$${r.costDecimal}`,
    },
    { key: "durationMs", title: "Latency (ms)", width: "110px", numeric: true },
    { key: "status", title: t("users.col.status"), width: "90px" },
  ]);

  async function refreshAll() {
    loading = true;
    errorMsg = "";
    try {
      const [cfg, led] = await Promise.all([
        systemApi.listAiConfig(),
        systemApi.listAiInvocations(),
      ]);
      providers = cfg.providers;
      models = cfg.models;
      invocations = led.items;
      totalCost = led.totalCostDecimal;
    } catch (err) {
      errorMsg = err instanceof Error ? err.message : "Failed to load AI configuration";
    } finally {
      loading = false;
    }
  }

  $effect(() => {
    void refreshAll();
  });

  function openNewProvider() {
    editProvId = null;
    provName = "";
    provProtocol = "openai-compatible";
    provBaseUrl = "https://api.openai.com/v1";
    provSecretRef = "";
    provEnabled = true;
    provOpen = true;
  }

  function openEditProvider(p: AiProviderDto) {
    editProvId = p.id;
    provName = p.name;
    provProtocol = p.protocol;
    provBaseUrl = p.baseUrl;
    provSecretRef = p.secretKeyRef ?? "";
    provEnabled = p.enabled;
    provOpen = true;
  }

  async function saveProvider() {
    if (!provName.trim() || !provBaseUrl.trim() || saving) return;
    saving = true;
    errorMsg = "";
    try {
      const input = {
        name: provName.trim(),
        protocol: provProtocol,
        baseUrl: provBaseUrl.trim(),
        secretKeyRef: provSecretRef.trim() || null,
        enabled: provEnabled,
      };
      if (editProvId) {
        await systemApi.updateAiProvider(editProvId, input);
      } else {
        await systemApi.createAiProvider(input);
      }
      provOpen = false;
      await refreshAll();
    } catch (err) {
      errorMsg = err instanceof Error ? err.message : "Failed to save provider";
    } finally {
      saving = false;
    }
  }

  function openNewModel() {
    editModId = null;
    modProviderId = providers[0]?.id ?? "";
    modLogicalName = "";
    modUpstream = "";
    modInPrice = "0.50";
    modOutPrice = "1.50";
    modDefault = models.length === 0;
    modEnabled = true;
    modOpen = true;
  }

  function openEditModel(m: AiModelDto) {
    editModId = m.id;
    modProviderId = m.providerId;
    modLogicalName = m.logicalName;
    modUpstream = m.upstreamModel;
    modInPrice = m.inputPricePer1M;
    modOutPrice = m.outputPricePer1M;
    modDefault = m.isDefault;
    modEnabled = m.enabled;
    modOpen = true;
  }

  async function saveModel() {
    if (!modProviderId || !modLogicalName.trim() || !modUpstream.trim() || saving) return;
    saving = true;
    errorMsg = "";
    try {
      const input = {
        providerId: modProviderId,
        logicalName: modLogicalName.trim(),
        upstreamModel: modUpstream.trim(),
        inputPricePer1M: modInPrice.trim() || "0",
        outputPricePer1M: modOutPrice.trim() || "0",
        isDefault: modDefault,
        enabled: modEnabled,
      };
      if (editModId) {
        await systemApi.updateAiModel(editModId, input);
      } else {
        await systemApi.createAiModel(input);
      }
      modOpen = false;
      await refreshAll();
    } catch (err) {
      errorMsg = err instanceof Error ? err.message : "Failed to save model";
    } finally {
      saving = false;
    }
  }
</script>

<div class="ai-page">
  <header class="context-bar">
    <div class="tab-strip">
      <button
        type="button"
        class={["tab-btn", { active: activeTab === "providers" }]}
        onclick={() => (activeTab = "providers")}
      >
        {t("ai.tab.providers")}
      </button>
      <button
        type="button"
        class={["tab-btn", { active: activeTab === "models" }]}
        onclick={() => (activeTab = "models")}
      >
        {t("ai.tab.models")}
      </button>
      <button
        type="button"
        class={["tab-btn", { active: activeTab === "ledger" }]}
        onclick={() => (activeTab = "ledger")}
      >
        {t("ai.tab.ledger")}
      </button>
    </div>

    <div class="bar-right">
      <span class="cost-badge tabular-nums">{t("ai.totalCost")}: ${totalCost}</span>
      <button type="button" class="button" onclick={refreshAll}>
        <RefreshCw size={14} />
        <span>{t("common.refresh")}</span>
      </button>
    </div>
  </header>

  {#if errorMsg}
    <div class="err-strip">{errorMsg}</div>
  {/if}

  <div class="grid-area">
    {#if activeTab === "providers"}
      <DataGrid
        rows={providers}
        columns={providerCols}
        rowKey={(r) => r.id}
        {loading}
        actionsTitle={t("common.actions")}
        actionsWidth="130px"
      >
        {#snippet toolbar()}
          <button type="button" class="button primary" onclick={openNewProvider}>
            <Plus size={14} />
            <span>{t("ai.addProvider")}</span>
          </button>
        {/snippet}
        {#snippet actions(row)}
          <button type="button" class="table-row-action" onclick={() => openEditProvider(row)}>
            {t("common.edit")}
          </button>
          <button
            type="button"
            class="table-row-action danger"
            onclick={async () => {
              await systemApi.deleteAiProvider(row.id);
              await refreshAll();
            }}
          >
            {t("common.delete")}
          </button>
        {/snippet}
      </DataGrid>
    {:else if activeTab === "models"}
      <DataGrid
        rows={models}
        columns={modelCols}
        rowKey={(r) => r.id}
        {loading}
        actionsTitle={t("common.actions")}
        actionsWidth="130px"
      >
        {#snippet toolbar()}
          <button
            type="button"
            class="button primary"
            disabled={providers.length === 0}
            onclick={openNewModel}
          >
            <Plus size={14} />
            <span>{t("ai.addModel")}</span>
          </button>
        {/snippet}
        {#snippet actions(row)}
          <button type="button" class="table-row-action" onclick={() => openEditModel(row)}>
            {t("common.edit")}
          </button>
          <button
            type="button"
            class="table-row-action danger"
            onclick={async () => {
              await systemApi.deleteAiModel(row.id);
              await refreshAll();
            }}
          >
            {t("common.delete")}
          </button>
        {/snippet}
      </DataGrid>
    {:else}
      <DataGrid rows={invocations} columns={ledgerCols} rowKey={(r) => r.id} {loading} />
    {/if}
  </div>

  <FormModal
    open={provOpen}
    title={editProvId ? t("ai.editProvider") : t("ai.addProvider")}
    maximizable={false}
    {saving}
    cancelLabel={t("common.cancel")}
    confirmLabel={t("common.save")}
    onclose={() => (provOpen = false)}
    onconfirm={saveProvider}
  >
    <div class="form-stack">
      <label class="field">
        <span>{t("ai.providerName")}</span>
        <input type="text" required bind:value={provName} placeholder="OpenAI / DeepSeek / Ark" />
      </label>
      <label class="field">
        <span>Protocol</span>
        <select bind:value={provProtocol}>
          <option value="openai-compatible">openai-compatible</option>
          <option value="mock">mock (Local Offline Deterministic)</option>
        </select>
      </label>
      <label class="field">
        <span>{t("ai.baseUrl")}</span>
        <input type="text" required bind:value={provBaseUrl} />
      </label>
      <label class="field">
        <span>{t("ai.apiKeyRef")}</span>
        <input type="text" bind:value={provSecretRef} placeholder="openai-api-key" />
      </label>
      <Switch bind:checked={provEnabled} label={t("common.enabled")} />
    </div>
  </FormModal>

  <FormModal
    open={modOpen}
    title={editModId ? t("ai.editModel") : t("ai.addModel")}
    maximizable={false}
    {saving}
    cancelLabel={t("common.cancel")}
    confirmLabel={t("common.save")}
    onclose={() => (modOpen = false)}
    onconfirm={saveModel}
  >
    <div class="form-stack">
      <label class="field">
        <span>{t("ai.providerName")}</span>
        <select bind:value={modProviderId}>
          {#each providers as p (p.id)}
            <option value={p.id}>{p.name}</option>
          {/each}
        </select>
      </label>
      <div class="two-col">
        <label class="field">
          <span>{t("ai.logicalName")}</span>
          <input type="text" required bind:value={modLogicalName} placeholder="harbor-default" />
        </label>
        <label class="field">
          <span>{t("ai.upstreamModel")}</span>
          <input type="text" required bind:value={modUpstream} placeholder="gpt-4o-mini" />
        </label>
      </div>
      <div class="two-col">
        <label class="field">
          <span>{t("ai.inputPrice")}</span>
          <input type="text" required bind:value={modInPrice} />
        </label>
        <label class="field">
          <span>{t("ai.outputPrice")}</span>
          <input type="text" required bind:value={modOutPrice} />
        </label>
      </div>
      <div class="two-col">
        <Switch bind:checked={modDefault} label={t("ai.isDefault")} />
        <Switch bind:checked={modEnabled} label={t("common.enabled")} />
      </div>
    </div>
  </FormModal>
</div>

<style>
  .ai-page {
    display: flex;
    flex-direction: column;
    height: 100%;
    padding: 12px;
    gap: 10px;
  }

  .context-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    min-height: 40px;
    flex: none;
  }

  .tab-strip {
    display: flex;
    align-items: center;
    gap: 6px;
  }

  .tab-btn {
    height: 32px;
    padding: 0 14px;
    font-size: 13px;
    font-weight: 500;
    background: var(--control);
    border: 1px solid var(--border);
    border-radius: 4px;
    color: var(--text);
    cursor: pointer;
  }

  .tab-btn.active {
    background: var(--accent);
    border-color: var(--accent);
    color: var(--on-accent);
  }

  .bar-right {
    display: flex;
    align-items: center;
    gap: 10px;
  }

  .cost-badge {
    padding: 5px 10px;
    font-size: 12px;
    font-weight: 600;
    background: var(--surface-muted);
    border: 1px solid var(--border);
    border-radius: 4px;
    color: var(--text-strong);
  }

  .err-strip {
    padding: 8px 12px;
    font-size: 12px;
    color: var(--danger);
    background: var(--danger-soft);
    border-radius: 4px;
  }

  .grid-area {
    flex: 1;
    min-height: 0;
  }

  .form-stack {
    display: flex;
    flex-direction: column;
    gap: 12px;
  }

  .two-col {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 12px;
  }

  .field {
    display: flex;
    flex-direction: column;
    gap: 5px;
  }

  .field > span {
    font-size: 13px;
    font-weight: 500;
  }
</style>
