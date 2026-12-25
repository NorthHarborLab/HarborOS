<script lang="ts">
  import { formatDesktopDateTime } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, FormModal, Switch, type DataGridColumn } from "@harbor/ui";
  import { Plus, RefreshCw, Send } from "@lucide/svelte";
  import { systemApi, type NotificationChannelDto } from "../../core/systemApi";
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
  let testTitle = $state("HarborOS System Test");
  let testBody = $state("Notification pipeline verification succeeded.");
  let testSeverity = $state<"info" | "warning" | "critical">("info");

  const columns = $derived<DataGridColumn<NotificationChannelDto>[]>([
    { key: "name", title: t("notify.name"), width: "180px" },
    { key: "kind", title: t("notify.kind"), width: "110px", render: (r) => r.kind.toUpperCase() },
    { key: "endpointOrTarget", title: t("notify.target") },
    {
      key: "minSeverity",
      title: t("notify.severity"),
      width: "120px",
      render: (r) => r.minSeverity.toUpperCase(),
    },
    {
      key: "enabled",
      title: t("users.col.status"),
      width: "100px",
      render: (r) => (r.enabled ? t("common.enabled") : t("common.disabled")),
    },
    {
      key: "updatedAtMs",
      title: t("audit.col.time"),
      width: "175px",
      numeric: true,
      render: (r) => formatDesktopDateTime(r.updatedAtMs, harborEnv.locale, harborEnv.timeZoneId),
    },
  ]);

  async function loadChannels() {
    loading = true;
    errorMsg = "";
    try {
      const res = await systemApi.listChannels();
      channels = res.items;
    } catch (err) {
      errorMsg = err instanceof Error ? err.message : "Failed to load channels";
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
    formSecretRef = row.secretKeyRef ?? "";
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
        secretKeyRef: formSecretRef.trim() || null,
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
      errorMsg = err instanceof Error ? err.message : "Save failed";
    } finally {
      saving = false;
    }
  }

  async function removeChannel(row: NotificationChannelDto) {
    try {
      await systemApi.deleteChannel(row.id);
      await loadChannels();
    } catch (err) {
      errorMsg = err instanceof Error ? err.message : "Delete failed";
    }
  }

  async function submitTestNotice() {
    if (!testTitle.trim() || saving) return;
    saving = true;
    try {
      await systemApi.sendTestNotification(testTitle.trim(), testBody.trim(), testSeverity);
      testOpen = false;
      onNoticeSent?.();
    } catch (err) {
      errorMsg = err instanceof Error ? err.message : "Test send failed";
    } finally {
      saving = false;
    }
  }
</script>

<div class="tool-page">
  {#if errorMsg}
    <div class="err-strip">{errorMsg}</div>
  {/if}

  <DataGrid
    rows={channels}
    {columns}
    rowKey={(r) => r.id}
    {loading}
    actionsTitle={t("common.actions")}
    actionsWidth="130px"
  >
    {#snippet toolbar()}
      <div class="bar-left">
        <button type="button" class="button primary" onclick={openCreate}>
          <Plus size={14} />
          <span>{t("notify.create")}</span>
        </button>
        <button type="button" class="button" onclick={() => (testOpen = true)}>
          <Send size={14} />
          <span>{t("notify.sendTest")}</span>
        </button>
      </div>
      <button type="button" class="button" onclick={loadChannels}>
        <RefreshCw size={14} />
        <span>{t("common.refresh")}</span>
      </button>
    {/snippet}

    {#snippet actions(row)}
      <button type="button" class="table-row-action" onclick={() => openEdit(row)}>
        {t("common.edit")}
      </button>
      <button type="button" class="table-row-action danger" onclick={() => removeChannel(row)}>
        {t("common.delete")}
      </button>
    {/snippet}
  </DataGrid>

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
      <label class="field">
        <span>{t("notify.name")}</span>
        <input type="text" required bind:value={formName} />
      </label>

      <div class="two-col">
        <label class="field">
          <span>{t("notify.kind")}</span>
          <select bind:value={formKind}>
            <option value="webhook">Webhook (JSON POST)</option>
            <option value="telegram">Telegram Bot</option>
            <option value="smtp">SMTP Email</option>
          </select>
        </label>

        <label class="field">
          <span>{t("notify.severity")}</span>
          <select bind:value={formSeverity}>
            <option value="info">INFO</option>
            <option value="warning">WARNING</option>
            <option value="critical">CRITICAL</option>
          </select>
        </label>
      </div>

      <label class="field">
        <span>{t("notify.target")}</span>
        <input type="text" required bind:value={formTarget} placeholder="https://..." />
      </label>

      <label class="field">
        <span>{t("notify.secretRef")}</span>
        <input type="text" bind:value={formSecretRef} placeholder="smtp-pass / tg-bot-token" />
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
    onconfirm={submitTestNotice}
  >
    <div class="form-stack">
      <label class="field">
        <span>{t("notify.severity")}</span>
        <select bind:value={testSeverity}>
          <option value="info">INFO</option>
          <option value="warning">WARNING</option>
          <option value="critical">CRITICAL</option>
        </select>
      </label>
      <label class="field">
        <span>Title</span>
        <input type="text" required bind:value={testTitle} />
      </label>
      <label class="field">
        <span>Message</span>
        <textarea rows="3" bind:value={testBody}></textarea>
      </label>
    </div>
  </FormModal>
</div>

<style>
  .tool-page {
    display: flex;
    flex-direction: column;
    height: 100%;
    padding: 12px;
    gap: 10px;
  }

  .err-strip {
    padding: 8px 12px;
    font-size: 12px;
    color: var(--danger);
    background: var(--danger-soft);
    border-radius: 4px;
  }

  .bar-left {
    display: flex;
    align-items: center;
    gap: 8px;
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
