<script lang="ts">
  import { formatDesktopDateTime } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, FormModal, Switch, type DataGridColumn } from "@harbor/ui";
  import { Plus, RefreshCw, Send } from "@lucide/svelte";
  import { systemApi, type InboxMessageDto, type NotificationChannelDto } from "../../core/systemApi";
  import { t } from "../../i18n/messages";

  interface Props {
    onNoticeSent?: () => void;
  }

  let { onNoticeSent }: Props = $props();

  let channels = $state<NotificationChannelDto[]>([]);
  let loading = $state(false);
  let errorMsg = $state("");

  let modalOpen = $state(false);
  let editingId = $state<string | null>(null);
  let saving = $state(false);

  let formName = $state("");
  let formKind = $state<"webhook" | "telegram" | "smtp">("webhook");
  let formTarget = $state("");
  let formSecretRef = $state("");
  let formSeverity = $state<"info" | "warning" | "critical">("info");
  let formEnabled = $state(true);

  let testOpen = $state(false);
  const en = $derived(harborEnv.locale === "en-US");
  let tab = $state(0);
  let removing = $state<NotificationChannelDto>();
  let receipt = $state<InboxMessageDto>();
  let inbox = $state<InboxMessageDto[]>([]);
  const levels = ["info", "warning", "critical"] as const;
  type Severity = typeof levels[number];
  const names = $derived({info: en ? "Info" : "信息", warning: en ? "Warning" : "警告", critical: en ? "Critical" : "严重"});
  function routes(level: Severity) {
    return channels.filter(c => c.enabled && levels.indexOf(c.minSeverity) <= levels.indexOf(level));
  }
  let testTitle = $state("");
  let testBody = $state("");
  let testSeverity = $state<Severity>("info");
  let title = $state("");
  let body = $state("");
  let severity = $state<Severity>("info");

  function test() {
    testTitle = en ? "HarborOS test" : "HarborOS 测试";
    testBody = en ? "Test notification" : "测试通知";
    testSeverity = "info";
    errorMsg = "";
    testOpen = true;
  }

  async function loadInbox() {
    inbox = (await systemApi.listInbox()).items.filter(item => item.source === "notification-channels");
  }

  const columns = $derived<DataGridColumn<InboxMessageDto>[]>([
    {key:"createdAtMs", title:t("audit.col.time"), width:"180px", render:r => formatDesktopDateTime(r.createdAtMs,harborEnv.locale,harborEnv.timeZoneId)},
    {key:"severity", title:t("notify.severity"), width:"110px", render:r => names[r.severity]},
    {key:"title", title:en ? "Title" : "标题"},
    {key:"body", title:en ? "Message" : "正文"},
    {key:"isRead", title:t("users.col.status"), width:"100px", render:r => r.isRead ? (en ? "Read" : "已读") : (en ? "Unread" : "未读")},
  ]);

  async function loadChannels() {
    loading = true;
    errorMsg = "";
    try {
      const res = await systemApi.listChannels();
      channels = res.items;
      await loadInbox();
    } catch (err) {
      errorMsg = err instanceof Error ? err.message : (en ? "Operation failed" : "操作失败");
    } finally {
      loading = false;
    }
  }

  $effect(() => {
    void loadChannels();
  });

  function openCreate() {
    editingId = null;
    formName = "";
    formKind = "webhook";
    formTarget = "";
    formSecretRef = "";
    formSeverity = "info";
    formEnabled = true;
    modalOpen = true;
  }

  function openEdit(row: NotificationChannelDto) {
    editingId = row.id;
    formName = row.name;
    formKind = row.kind;
    formTarget = row.endpointOrTarget;
    formSecretRef = row.secretKeyRef ? "vault:kv:" + row.secretKeyRef : "";
    formSeverity = row.minSeverity;
    formEnabled = row.enabled;
    modalOpen = true;
  }

  async function saveChannel() {
    if (!formName.trim() || !formTarget.trim() || saving) return;
    saving = true;
    errorMsg = "";
    try {
      const payload = {
        name: formName.trim(),
        kind: formKind,
        endpointOrTarget: formTarget.trim(),
        secretKeyRef: formSecretRef.trim().replace(/^vault:kv:/, "") || null,
        minSeverity: formSeverity,
        enabled: formEnabled,
      };
      if (editingId) {
        await systemApi.updateChannel(editingId, payload);
      } else {
        await systemApi.createChannel(payload);
      }
      modalOpen = false;
      await loadChannels();
    } catch (err) {
      errorMsg = err instanceof Error ? err.message : (en ? "Operation failed" : "操作失败");
    } finally {
      saving = false;
    }
  }

  async function removeChannel(row: NotificationChannelDto) {
    saving = true;
    try {
      await systemApi.deleteChannel(row.id);
      removing = undefined;
      await loadChannels();
    } catch (err) {
      errorMsg = err instanceof Error ? err.message : (en ? "Operation failed" : "操作失败");
    } finally { saving = false; }
  }

  async function send(isTest: boolean) {
    const subject = (isTest ? testTitle : title).trim();
    if (!subject || saving) return;
    saving = true;
    errorMsg = "";
    receipt = undefined;
    try {
      receipt = await systemApi.sendTestNotification(subject, (isTest ? testBody : body).trim(), isTest ? testSeverity : severity);
      inbox = [receipt, ...inbox];
      if (!isTest) title = body = "";
      testOpen = false;
      onNoticeSent?.();
    } catch (err) {
      errorMsg = err instanceof Error ? err.message : (en ? "Send failed" : "发送失败");
    } finally { saving = false; }
  }
</script>

{#snippet destination(level:Severity)}
  <small>{en ? "Your inbox and all matching webhooks" : "当前账号收件箱及所有匹配的 Webhook"} ·
    {routes(level).filter(c => c.kind === "webhook").map(c => c.name).join(", ") || "—"}
  </small>
{/snippet}

<div class="workspace tabular-nums">
  <nav>
    {#each [en ? "Channels" : "通知渠道", en ? "Severity routing" : "级别路由矩阵", en ? "Send & history" : "发送与记录"] as label, i}
      <button aria-pressed={tab === i} onclick={() => tab = i}>{label}</button>
    {/each}
  </nav>
  {#if errorMsg && !modalOpen && !testOpen && !removing}<div role="alert">{errorMsg}</div>{/if}
  {#if receipt}<div role="status">{en ? "Delivered to your inbox" : "已送达当前收件箱"} · {receipt.title} · {formatDesktopDateTime(receipt.createdAtMs,harborEnv.locale,harborEnv.timeZoneId)}</div>{/if}
  <div class="line">
    {#if tab === 0}
      <button class="button primary" onclick={openCreate}><Plus size={15}/>{t("notify.create")}</button>
      <button class="button" onclick={test} disabled={loading || saving}><Send size={14}/>{t("notify.sendTest")}</button>
    {/if}
    <button class="button" disabled={loading || saving} onclick={loadChannels}><RefreshCw size={14}/>{t("common.refresh")}</button>
    <small>{en ? "External delivery supports webhooks only. No delivery receipts." : "外部投递仅支持 Webhook，接口不返回外部回执。"}</small>
  </div>
  {#if tab === 0}
    <div class="cards">
      {#each channels as row (row.id)}
        <article>
          <div class="line"><span class="badge">{row.kind.toUpperCase()}</span><strong>{row.name}</strong></div>
          <small>{row.endpointOrTarget}</small>
          <code>{row.secretKeyRef ? "vault:kv:" + row.secretKeyRef : "—"}</code>
          <div>{t(row.enabled ? "common.enabled" : "common.disabled")} · ≥ {names[row.minSeverity]}</div>
          <small>{formatDesktopDateTime(row.updatedAtMs,harborEnv.locale,harborEnv.timeZoneId)}</small>
          <div class="line">
            <button class="button" onclick={() => openEdit(row)}>{t("common.edit")}</button>
            <button class="table-row-action danger" onclick={() => removing = row}>{t("common.delete")}</button>
          </div>
        </article>
      {:else}<small>{en ? "No external channels" : "尚未配置外部渠道"}</small>{/each}
    </div>
  {:else if tab === 1}
    <div class="cards">
      {#each levels as level}
        <article>
          <strong>{names[level]} · {routes(level).length}</strong>
          {#each routes(level) as channel}
            <div class="line"><span class="badge">{channel.kind}</span>{channel.name}</div>
          {/each}
          {@render destination(level)}
        </article>
      {/each}
    </div>
  {:else}
    <article>
      <strong>{en ? "Broadcast notice" : "广播通知"}</strong>
      <div class="two-col">
        <input bind:value={title} placeholder={en ? "Title" : "标题"} />
        <select aria-label={t("notify.severity")} bind:value={severity}>
          {#each levels as level}<option value={level}>{names[level]}</option>{/each}
        </select>
      </div>
      <textarea rows="3" placeholder={en ? "Message" : "正文"} bind:value={body}></textarea>
      <div class="line">
        <button class="button primary" disabled={loading || saving || !title.trim()} onclick={() => send(false)}><Send size={14}/>{en ? "Send" : "发送"}</button>
        {@render destination(severity)}
      </div>
    </article>
    <strong>{en ? "Recent inbox deliveries" : "最近收件记录"}</strong>
    <div class="grid"><DataGrid {columns} rows={inbox} rowKey={row => row.id} {loading} emptyText={en ? "No deliveries" : "暂无记录"}/></div>
  {/if}
  <FormModal open={!!removing} {saving} title={t("common.delete")} onclose={() => removing = undefined}
    onconfirm={() => removing && removeChannel(removing)} cancelLabel={t("common.cancel")} confirmLabel={t("common.delete")}>
    {removing?.name}
    {#if errorMsg}<div role="alert">{errorMsg}</div>{/if}
  </FormModal>

  <FormModal
    open={modalOpen}
    title={editingId ? t("notify.edit") : t("notify.create")}
    maximizable={false}
    {saving}
    cancelLabel={t("common.cancel")}
    confirmLabel={t("common.save")}
    onclose={() => (modalOpen = false)}
    onconfirm={saveChannel}
  >
    <div class="form-stack">
      {#if errorMsg}<div role="alert">{errorMsg}</div>{/if}
      <label class="field">
        <span>{t("notify.name")}</span>
        <input type="text" required bind:value={formName} />
      </label>

      <div class="two-col">
        <label class="field">
          <span>{t("notify.kind")}</span>
          <select bind:value={formKind}>
            <option value="webhook">Webhook (JSON POST)</option>
            <option value="telegram">{en ? "Telegram Bot" : "Telegram 机器人"}</option>
            <option value="smtp">{en ? "SMTP Email" : "SMTP 邮件"}</option>
          </select>
        </label>

        <label class="field">
          <span>{t("notify.severity")}</span>
          <select bind:value={formSeverity}>
          {#each levels as level}<option value={level}>{names[level]}</option>{/each}
          </select>
        </label>
      </div>

      <label class="field">
        <span>{t("notify.target")}</span>
        <input type="text" required bind:value={formTarget} placeholder="https://..." />
      </label>

      <label class="field">
        <span>{t("notify.secretRef")}</span>
        <input type="text" bind:value={formSecretRef} placeholder="vault:kv:smtp-pass" />
      </label>

      <Switch bind:checked={formEnabled} label={t("common.enabled")} />
    </div>
  </FormModal>

  <FormModal
    open={testOpen}
    title={t("notify.sendTest")}
    maximizable={false}
    {saving}
    cancelLabel={t("common.cancel")}
    confirmLabel={t("common.confirm")}
    onclose={() => (testOpen = false)}
    onconfirm={() => send(true)}
  >
    <div class="form-stack">
      {#if errorMsg}<div role="alert">{errorMsg}</div>{/if}
      <label class="field">
        <span>{t("notify.severity")}</span>
        <select bind:value={testSeverity}>
          {#each levels as level}<option value={level}>{names[level]}</option>{/each}
        </select>
      </label>
      {@render destination(testSeverity)}
      <label class="field">
        <span>{en ? "Title" : "标题"}</span>
        <input type="text" required bind:value={testTitle} />
      </label>
      <label class="field">
        <span>{en ? "Message" : "正文"}</span>
        <textarea rows="3" bind:value={testBody}></textarea>
      </label>
    </div>
  </FormModal>
</div>

<style>
  nav { display:flex; gap:4px; align-items:center; overflow:auto; flex:none; border-bottom:1px solid var(--border); padding:0 8px; }
  nav button { flex:none; border:0; background:transparent; color:var(--text-muted); padding:12px 14px; cursor:pointer; }
  nav button:hover { background:var(--surface-muted); }
  nav button[aria-pressed=true] { color:var(--text-strong); font-weight:600; box-shadow:inset 0 -3px var(--accent); }
  .workspace { height:100%; min-height:0; display:flex; flex-direction:column; gap:10px; position:relative; overflow:auto; }
  .grid { flex:1; min-height:210px; min-width:0; }
  .cards { display:grid; grid-template-columns:repeat(auto-fit,minmax(min(265px,100%),1fr)); gap:10px; }
  article { border:1px solid var(--border); background:var(--surface); padding:16px; border-radius:8px; overflow-wrap:anywhere; }
  article { display:flex; flex-direction:column; gap:10px; }
  .line { display:flex; gap:8px; align-items:center; flex-wrap:wrap; }
  small { color:var(--text-muted); }
  .badge { padding:3px 9px; border-radius:12px; background:var(--accent-subtle); color:var(--accent); font-size:12px; }
  .form-stack, .field { display:flex; flex-direction:column; gap:12px; }
  .field { gap:5px; min-width:0; }
  .two-col { display:grid; grid-template-columns:repeat(2,minmax(0,1fr)); gap:12px; }
  .workspace :global(.modal-backdrop) { position:absolute; padding:12px; }
  .workspace :global(.modal-panel) { max-width:100%; max-height:100%; }
  [role=alert] { color:var(--danger); overflow-wrap:anywhere; }
  [role=status] { color:var(--success); }

  .grid :global(.harbor-grid) { min-width:720px; }
</style>
