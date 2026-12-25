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

  const en = $derived(harborEnv.locale === "en-US");
  let tab = $state(0);
  let detail = $state<AiInvocationDto>();
  let testing = $state<AiModelDto>();
  let prompt = $state("");
  let reply = $state("");
  let removing = $state<{id:string; name:string; provider:boolean}>();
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

  function testProvider(provider: AiProviderDto) {
    const candidates = models.filter(m => m.providerId === provider.id && available(m));
    const model = candidates.find(m => m.isDefault) ?? candidates[0];
    if (model) test(model);
  }

  function test(model: AiModelDto) {
    testing = model;
    errorMsg = reply = "";
    prompt = en ? "Reply with OK" : "请回复 OK";
  }

  async function invoke() {
    if (saving || !testing || !prompt.trim()) return;
    saving = true;
    reply = errorMsg = "";
    try {
      const result = await systemApi.invokeAiChat({
        modelLogicalName: testing.logicalName,
        messages: [{role:"user", content:prompt.trim()}],
      });
      reply = result.reply + "\n\n" + result.durationMs + " ms · $" + result.costDecimal;
      await refreshAll();
    } catch (err) {
      errorMsg = err instanceof Error ? err.message : (en ? "Test failed" : "测试失败");
    } finally { saving = false; }
  }

  async function remove() {
    if (!removing || saving) return;
    saving = true;
    try {
      if (removing.provider) await systemApi.deleteAiProvider(removing.id);
      else await systemApi.deleteAiModel(removing.id);
      removing = undefined;
      await refreshAll();
    } catch (err) {
      errorMsg = err instanceof Error ? err.message : (en ? "Delete failed" : "删除失败");
    } finally { saving = false; }
  }

  const tokens = (r:AiInvocationDto) => r.promptTokens + r.completionTokens;
  const totalTokens = $derived(invocations.reduce((n,r) => n + tokens(r),0));
  const latency = $derived(Math.round(invocations.reduce((n,r) => n + r.durationMs,0) / (invocations.length || 1)));
  const recent = $derived(invocations.slice(0,30).reverse());
  const maxTokens = $derived(Math.max(1,...recent.map(tokens)));
  const maxTime = $derived(Math.max(1,...recent.map(r => r.durationMs)));
  function available(model: AiModelDto) {
    return model.enabled && providers.some(p => p.id === model.providerId && p.enabled);
  }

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
    { key: "callerSource", title: en ? "Source" : "来源", width: "130px" },
    { key: "promptTokens", title: en ? "Input" : "输入", width: "90px", numeric: true },
    { key: "completionTokens", title: en ? "Output" : "输出", width: "90px", numeric: true },
    {
      key: "costDecimal",
      title: en ? "Cost ($)" : "费用 ($)",
      width: "110px",
      numeric: true,
      render: (r) => `$${r.costDecimal}`,
    },
    { key: "durationMs", title: en ? "Latency (ms)" : "耗时 (ms)", width: "110px", numeric: true },
    { key: "status", title: t("users.col.status"), width: "90px", render: row => row.status === "success" ? (en ? "Success" : "成功") : row.status === "failed" ? (en ? "Failed" : "失败") : row.status },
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
      errorMsg = err instanceof Error ? err.message : (en ? "Operation failed" : "操作失败");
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
    provSecretRef = p.secretKeyRef ? "vault:kv:" + p.secretKeyRef : "";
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
        secretKeyRef: provSecretRef.trim().replace(/^vault:kv:/, "") || null,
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
      errorMsg = err instanceof Error ? err.message : (en ? "Operation failed" : "操作失败");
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
      errorMsg = err instanceof Error ? err.message : (en ? "Operation failed" : "操作失败");
    } finally {
      saving = false;
    }
  }
</script>

<div class="workspace tabular-nums">
  <nav>
    {#each [en ? "Providers & models" : "服务商与模型", en ? "Usage & logs" : "调用统计与日志"] as label, i}
      <button aria-pressed={tab === i} onclick={() => { tab = i; detail = undefined; }}>{label}</button>
    {/each}
  </nav>
  <div class="line">
    <button class="button" disabled={loading || saving} onclick={refreshAll}><RefreshCw size={14}/>{t("common.refresh")}</button>
    {#if tab === 0}
      <button class="button primary" onclick={openNewProvider}><Plus size={14}/>{t("ai.addProvider")}</button>
      <button class="button" disabled={!providers.length} onclick={openNewModel}><Plus size={14}/>{t("ai.addModel")}</button>
    {/if}
    {#if errorMsg}<span role="alert">{errorMsg}</span>{/if}
  </div>
  {#if tab === 0}
    <div class="cards">
      {#each providers as p (p.id)}
        <article>
          <div class="line"><strong>{p.name}</strong><span class="badge">{p.protocol}</span>{t(p.enabled ? "common.enabled" : "common.disabled")}</div>
          <small>{p.baseUrl}</small>
          <code>{p.secretKeyRef ? "vault:kv:" + p.secretKeyRef : "—"}</code>
          <div class="line">
            <button class="button" disabled={!models.some(m => m.providerId === p.id && available(m))}
              onclick={() => testProvider(p)}>{en ? "Test" : "测试"}</button>
            <button class="button" onclick={() => openEditProvider(p)}>{t("common.edit")}</button>
            <button class="button" onclick={() => { openNewModel(); modProviderId = p.id; }}>{t("ai.addModel")}</button>
            <button class="table-row-action danger" onclick={() => removing = {id:p.id,name:p.name,provider:true}}>{t("common.delete")}</button>
          </div>
        </article>
      {:else}<small>{en ? "Add a provider to configure models." : "请先添加服务商，再配置模型。"}</small>{/each}
    </div>
    <div class="grid">
      <DataGrid rows={models} columns={modelCols} rowKey={row => row.id} {loading} actionsTitle={t("common.actions")} actionsWidth="200px" emptyText={en ? "No models" : "暂无模型"}>
        {#snippet actions(row)}
          <button class="table-row-action" disabled={!available(row)} onclick={() => test(row)}>{en ? "Test" : "测试"}</button>
          <button class="table-row-action" onclick={() => openEditModel(row)}>{t("common.edit")}</button>
          <button class="table-row-action danger" onclick={() => removing = {id:row.id,name:row.logicalName,provider:false}}>{t("common.delete")}</button>
        {/snippet}
      </DataGrid>
    </div>
  {:else}
    <article>
      <div class="line">
        <span class="badge">{en ? "Recent calls" : "近期调用"} · {invocations.length}</span>
        <strong>{totalTokens.toLocaleString(harborEnv.locale)} Tokens</strong>
        <strong>{en ? "Mean latency" : "平均耗时"} · {latency} ms</strong>
        <strong>{t("ai.totalCost")} · ${totalCost}</strong>
      </div>
      <small>{en ? "Latest 30 calls · Tokens (left) / latency (right), independently scaled" : "最近 30 次调用 · 左柱 Token 数 / 右柱耗时，分别按峰值缩放"}</small>
      <div class="chart">
        {#each recent as r}
          <button onclick={() => detail = r} aria-label={r.modelLogicalName} title={r.modelLogicalName + " · " + tokens(r) + " tokens · " + r.durationMs + " ms"}>
            <svg width="100%" height="72" viewBox="0 0 20 72" preserveAspectRatio="none">
              <rect x="1" y={72-72*tokens(r)/maxTokens} width="8" height={72*tokens(r)/maxTokens} rx="2" fill="var(--accent)"/>
              <rect x="11" y={72-72*r.durationMs/maxTime} width="8" height={72*r.durationMs/maxTime} rx="2" fill="var(--success)"/>
            </svg>
          </button>
        {/each}
      </div>
    </article>
    <div class="grid">
      <DataGrid rows={invocations} columns={ledgerCols} rowKey={r => r.id} {loading} actionsWidth="100px" actionsTitle={t("common.actions")} emptyText={en ? "No calls" : "暂无调用"}>
        {#snippet actions(row)}
          <button class="table-row-action" onclick={() => detail = row}>{en ? "Details" : "详情"}</button>
        {/snippet}
      </DataGrid>
    </div>
    {#if detail}
      <aside>
        <button class="button" onclick={() => detail = undefined}>{en ? "Close" : "关闭"}</button>
        <h3>{detail.modelLogicalName} · {detail.status}</h3>
        <small>{formatDesktopDateTime(detail.createdAtMs,harborEnv.locale,harborEnv.timeZoneId)}</small>
        <pre>{JSON.stringify(detail,null,2)}</pre>
      </aside>
    {/if}
  {/if}
  <FormModal open={!!testing} title={(en ? "Test " : "测试 ") + testing?.logicalName} {saving} onclose={() => testing = undefined}
    onconfirm={invoke} cancelLabel={en ? "Close" : "关闭"} confirmLabel={t("ai.pg.send")}>
    <label class="field">{en ? "Live request · usage charges may apply" : "实际调用，可能产生费用"}<textarea required rows="4" bind:value={prompt}></textarea></label>
    {#if reply}<pre>{reply}</pre>{/if}
    {#if errorMsg}<div role="alert">{errorMsg}</div>{/if}
  </FormModal>
  <FormModal open={!!removing} title={t("common.delete")} {saving} onclose={() => removing = undefined}
    onconfirm={remove} cancelLabel={t("common.cancel")} confirmLabel={t("common.delete")}>
    {removing?.name}
    {#if errorMsg}<div role="alert">{errorMsg}</div>{/if}
  </FormModal>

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
      {#if errorMsg}<div role="alert">{errorMsg}</div>{/if}
      <label class="field">
        <span>{t("ai.providerName")}</span>
        <input type="text" required bind:value={provName} placeholder="OpenAI / DeepSeek / Ark" />
      </label>
      <label class="field">
        <span>{en ? "Protocol" : "协议"}</span>
        <select bind:value={provProtocol}>
          <option value="openai-compatible">openai-compatible</option>
          <option value="mock">{en ? "Mock (offline)" : "模拟（离线）"}</option>
        </select>
      </label>
      <label class="field">
        <span>{t("ai.baseUrl")}</span>
        <input type="text" required bind:value={provBaseUrl} />
      </label>
      <label class="field">
        <span>{t("ai.apiKeyRef")}</span>
        <input type="text" bind:value={provSecretRef} placeholder="vault:kv:openai-api-key" />
      </label>
      <small>{en ? "Paste a vault reference or key name. Keep API keys in Secret Vault." : "粘贴密钥库引用或键名。请将 API 密钥保存在密钥库中。"}</small>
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
      {#if errorMsg}<div role="alert">{errorMsg}</div>{/if}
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
  .grid { container-type:inline-size; }
  @container (min-width:480px) {
    .grid :global(td:last-child:not(:first-child)), .grid :global(th:last-child) {
      position:sticky; right:0; background:var(--surface); box-shadow:-1px 0 var(--border);
    }
    .grid :global(th:last-child) { background:var(--surface-muted); z-index:3; }
  }
  nav { display:flex; gap:4px; align-items:center; overflow:auto; flex:none; border-bottom:1px solid var(--border); padding:0 8px; }
  nav button { flex:none; border:0; background:transparent; color:var(--text-muted); padding:12px 14px; cursor:pointer; }
  nav button:hover { background:var(--surface-muted); }
  nav button[aria-pressed=true] { color:var(--text-strong); font-weight:600; box-shadow:inset 0 -3px var(--accent); }
  .workspace { height:100%; min-height:0; display:flex; flex-direction:column; gap:10px; position:relative; overflow:auto; }
  .grid { flex:1; min-height:210px; min-width:0; }
  .cards { display:grid; grid-template-columns:repeat(auto-fit,minmax(min(265px,100%),1fr)); gap:10px; }
  article, aside { border:1px solid var(--border); background:var(--surface); padding:16px; border-radius:8px; overflow-wrap:anywhere; }
  article { display:flex; flex-direction:column; gap:10px; }
  aside { width:min(320px,90%); overflow:auto; }
  .line { display:flex; gap:8px; align-items:center; flex-wrap:wrap; }
  small { color:var(--text-muted); }
  .badge { padding:3px 9px; border-radius:12px; background:var(--accent-subtle); color:var(--accent); font-size:12px; }
  .form-stack, .field { display:flex; flex-direction:column; gap:12px; }
  .field { gap:5px; min-width:0; }
  .two-col { display:grid; grid-template-columns:repeat(2,minmax(0,1fr)); gap:12px; }
  .workspace :global(.modal-backdrop) { position:absolute; padding:12px; }
  .workspace :global(.modal-panel) { max-width:100%; max-height:100%; }
  [role=alert] { color:var(--danger); overflow-wrap:anywhere; }

  .grid :global(.harbor-grid) { min-width:1110px; }
  .chart { display:flex; gap:4px; border-bottom:1px solid var(--border); }
  .chart button { flex:1; max-width:38px; background:transparent; border:0; padding:0; cursor:pointer; }
  .chart button:hover { background:var(--accent-subtle); }
  aside { position:absolute; inset:44px 0 0 auto; z-index:4; box-shadow:0 8px 24px #0002; }
  pre { white-space:pre-wrap; overflow-wrap:anywhere; user-select:text; }
</style>
