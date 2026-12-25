<script lang="ts">
  import { copyTextSafe, type HarborLaunchIntent } from "@harbor/app-sdk";
  import { m2cApi, type FirewallStateDto, type FirewallRuleDto, type FirewallRuleInput } from "../../core/m2cApi";
  import { onMount, untrack } from "svelte";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, FormModal, Switch, type DataGridColumn } from "@harbor/ui";
  import { Plus, RefreshCw } from "@lucide/svelte";
  import { t } from "../../i18n/messages";

  let { initialIntent, intentSequence = 0 }: {
    initialIntent?: HarborLaunchIntent;
    intentSequence?: number;
  } = $props();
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

  let firewall = $state.raw<FirewallStateDto | null>(null);
  let policy = $state("ACCEPT");
  let preview = $state(false);
  let nowMs = $state(Date.now());
  const pending = $derived(firewall?.pendingConfirmation);
  const remaining = $derived(pending ? Math.max(0, Math.ceil((pending.expiresAtMs - nowMs) / 1000)) : 0);
  const locked = $derived(busy || !firewall || !!pending);
  const columns = $derived<DataGridColumn<FirewallRuleDto>[]>([
    { key: "priority", title: t("fw.col.priority"), width: "86px", numeric: true },
    { key: "direction", title: t("fw.col.dir"), width: "100px" },
    { key: "action", title: t("fw.col.action"), width: "94px" },
    { key: "protocol", title: t("fw.col.proto"), width: "76px" },
    { key: "portRange", title: t("fw.col.port"), width: "110px", render: r => r.portRange || "*" },
    { key: "sourceCidr", title: t("fw.col.cidr"), width: "158px", render: r => r.sourceCidr || "0.0.0.0/0" },
    { key: "summary", title: t("fw.col.summary"), render: r => (r.enabled ? "" : "[" + t("common.disabled") + "] ") + (en ? r.summaryEn : r.summaryZh) },
  ]);

  function sync(next: FirewallStateDto, preservePolicy = false) {
    if (!preservePolicy || next.pendingConfirmation) policy = next.defaultInputPolicy;
    firewall = next;
    nowMs = Date.now();
    copied = false;
  }

  async function refresh() {
    sync(await m2cApi.getFirewallState());
  }

  $effect(() => {
    if (!pending) return;
    const interval = setInterval(() => {
      nowMs = Date.now();
      if (!remaining) void run(refresh);
    }, 1000);
    return () => clearInterval(interval);
  });

  let mode = $state<"edit" | "delete" | null>(null);
  let selected = $state.raw<FirewallRuleDto>();
  function fields(r?: FirewallRuleDto) {
    return {
      priority: r?.priority ?? 100, direction: r?.direction ?? "INPUT",
      action: r?.action ?? "ACCEPT", protocol: r?.protocol ?? "tcp",
      portRange: r?.portRange ?? "", sourceCidr: r?.sourceCidr ?? "",
      comment: r?.comment ?? "", enabled: r?.enabled ?? true,
    } satisfies FirewallRuleInput;
  }
  let draft = $state(fields());
  const hasPorts = $derived(["tcp", "udp"].includes(draft.protocol));

  function open(next: typeof mode, row?: FirewallRuleDto) {
    selected = row;
    draft = fields(row);
    error = "";
    mode = next;
  }

  const presets = [
    ["SSH", "22"], ["HTTP", "80"], ["HTTPS", "443"],
    ["HarborOS", "81:83"], ["PostgreSQL", "5432"], ["Redis", "6379"],
  ] as const;

  function prefill(port: string, protocol = "tcp", comment = "") {
    open("edit");
    draft = { ...fields(), portRange: port, protocol, comment };
  }

  let queued = $state.raw<HarborLaunchIntent>();
  $effect(() => {
    void intentSequence;
    queued = initialIntent?.kind === "prefill-firewall-port" ? initialIntent : undefined;
  });

  $effect(() => {
    if (locked || !queued) return;
    const { port, protocol } = queued;
    queued = undefined;
    const transport = (protocol ?? "tcp").toLowerCase().replace(/[46]$/, "");
    if (port && Number.isInteger(port) && port > 0 && port <= 65535 && ["tcp", "udp"].includes(transport)) {
      untrack(() => prefill(String(port), transport));
    } else {
      error = en ? "Invalid port or protocol" : "端口或协议无效";
    }
  });

  async function save() {
    if (locked) return;
    if (mode === "delete" && selected) {
      await m2cApi.deleteFirewallRule(selected.id);
    } else {
      const input = { ...draft, portRange: hasPorts ? draft.portRange.trim() : "", sourceCidr: draft.sourceCidr.trim() };
      if (selected) await m2cApi.updateFirewallRule(selected.id, input);
      else await m2cApi.createFirewallRule(input);
    }
    open(null);
    sync(await m2cApi.getFirewallState(), true);
  }
</script>

<div class="app">
  <div class="content" inert={!!mode} onmouseover={showOverflow} onfocus={showOverflow} role="presentation">
    {#if pending}
      <div class="warning toolbar" role="status">
        <div class="countdown" style:--time={Math.min(100, remaining / 30 * 100) + "%"}>{remaining}s</div>
        <strong>{t("fw.pendingBanner", { sec: remaining })}</strong>
        <button class="button primary" disabled={busy || !remaining} onclick={() => run(async () => sync(await m2cApi.confirmFirewall()))}>{t("fw.confirmNow")}</button>
        <button class="button" disabled={busy || !remaining} onclick={() => run(async () => sync(await m2cApi.rollbackFirewall()))}>{t("fw.rollbackNow")}</button>
      </div>
    {/if}
    <div class="toolbar">
      <button class={["button tab-btn", { active: !preview }]} aria-pressed={!preview} onclick={() => preview = false}>{t("fw.tab.rules")}</button>
      <button class={["button tab-btn", { active: preview }]} aria-pressed={preview} onclick={() => preview = true}>{t("fw.tab.preview")}</button>
      <label>{t("fw.defaultPolicy")}
        <select disabled={locked} bind:value={policy}><option>ACCEPT</option><option>DROP</option></select>
      </label>
      <span class="pill">{t("fw.protectedPorts")} · {(firewall?.protectedPorts ?? [22, 81, 82, 83]).join(", ")}</span>
      {#if preview}
        <button class="button" disabled={busy || !firewall?.generatedRuleset} onclick={() => run(() => copy(firewall?.generatedRuleset ?? ""))}>
          {copied ? (en ? "Copied" : "已复制") : (en ? "Copy" : "复制")}
        </button>
      {:else}
        <button class="button" disabled={locked} onclick={() => open("edit")}><Plus size={14}/>{t("fw.addRule")}</button>
      {/if}
      <button class="button primary" disabled={locked} onclick={() => run(async () => sync(await m2cApi.applyFirewall(policy)))}>{t("fw.apply30s")}</button>
      <button class="button" disabled={busy} onclick={() => run(refresh)}><RefreshCw size={14}/>{t("common.refresh")}</button>
    </div>
    {#if error && !mode}<div role="alert">{error}</div>{/if}
    {#if preview}
      {#if firewall && policy !== firewall.defaultInputPolicy}
        <div role="status">{en ? "The preview still uses the saved policy" : "预览仍使用已保存的策略"} · {firewall.defaultInputPolicy}</div>
      {/if}
      <pre>{firewall?.generatedRuleset ?? ""}</pre>
    {:else}
      <div class="toolbar templates">
        <strong>{en ? "Inbound TCP presets" : "入站 TCP 模板"}</strong>
        {#each presets as [service, port]}
          <button class="button" disabled={locked} onclick={() => prefill(port, "tcp", service)}>
            {service} <code>{port.replace(":", "–")}</code>
          </button>
        {/each}
      </div>
      <DataGrid rows={firewall?.rules ?? []} {columns} rowKey={r => r.id} loading={busy}
        emptyText={en ? "No firewall rules" : "暂无防火墙规则"} actionsTitle={t("common.actions")} actionsWidth="144px">
        {#snippet actions(row)}
          <button class="table-row-action" disabled={locked} onclick={() => open("edit", row)}>{t("common.edit")}</button>
          <button class="table-row-action danger" disabled={locked} onclick={() => open("delete", row)}>{t("common.delete")}</button>
        {/snippet}
      </DataGrid>
    {/if}
  </div>
  <FormModal open={!!mode} title={t(mode === "delete" ? "common.delete" : selected ? "fw.editRule" : "fw.addRule")}
    maximizable={mode !== "delete"} saving={busy} resetLabel={t("common.reset")} cancelLabel={t("common.cancel")}
    confirmLabel={t(mode === "delete" ? "common.delete" : "common.save")} onclose={() => open(null)}
    onreset={mode === "edit" ? () => open("edit", selected) : undefined} onconfirm={() => run(save)}>
    {#if error}<p role="alert">{error}</p>{/if}
    {#if mode === "delete" && selected}
      <strong>{en ? "Delete this rule?" : "确认删除此规则？"}</strong>
      <p>{en ? selected.summaryEn : selected.summaryZh}</p>
    {:else}
      <fieldset disabled={busy}>
        <label>{t("fw.col.priority")}<input type="number" required bind:value={draft.priority}/></label>
        <label>{t("fw.col.dir")}<select bind:value={draft.direction}><option>INPUT</option><option>OUTPUT</option></select></label>
        <label>{t("fw.col.action")}<select bind:value={draft.action}><option>ACCEPT</option><option>DROP</option><option>REJECT</option></select></label>
        <label>{t("fw.col.proto")}<select bind:value={draft.protocol}><option>tcp</option><option>udp</option><option>icmp</option><option>all</option></select></label>
        <label>{t("fw.col.port")}<input disabled={!hasPorts} placeholder="*" bind:value={draft.portRange}/></label>
        <label>{t("fw.col.cidr")}<input placeholder="0.0.0.0/0" bind:value={draft.sourceCidr}/></label>
        <label>{en ? "Comment" : "备注"}<input bind:value={draft.comment}/></label>
        <Switch label={t("common.enabled")} bind:checked={draft.enabled}/>
      </fieldset>
    {/if}
  </FormModal>
</div>

<style>
  .app { font-variant-numeric: tabular-nums; }
  .templates { background: var(--surface); padding: 10px; border: 1px solid var(--border); border-radius: 8px; font-size: 12px; }
  code { color: var(--accent); }
  .warning { border: 1px solid var(--warning); }
  .countdown { display: grid; place-items: center; width: 54px; height: 54px; border-radius: 50%; font-weight: 650;
    background: radial-gradient(closest-side, var(--surface) 84%, transparent 86%), conic-gradient(var(--warning) var(--time), var(--border) 0); }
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
  .toolbar label { display: flex; align-items: center; }
  .warning { padding: 10px; color: var(--warning); background: var(--warning-soft); border-radius: 6px; }
  .warning strong { flex: 1 1 320px; }
  .pill { padding: 5px 10px; background: var(--accent-soft); border-radius: 16px; font-size: 12px; }
  .content :global(.harbor-grid) { min-width: 1100px; }
</style>
