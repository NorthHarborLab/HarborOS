<script lang="ts">
  import { untrack } from "svelte";
  import { formatDesktopDateTime } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, FormModal, Switch, type DataGridColumn } from "@harbor/ui";
  import { Plus, RefreshCw } from "@lucide/svelte";
  import { systemApi, type CronJobDto, type CronRunDto } from "../../core/systemApi";
  import { t } from "../../i18n/messages";

  let {}: Record<string, never> = $props();
  type Job = { [K in keyof CronJobDto]: CronJobDto[K] };
  type Run = { [K in keyof CronRunDto]: CronRunDto[K] };
  const en = $derived(harborEnv.locale === "en-US");
  const presets = $derived([
    ["*/5 * * * *", en ? "Every 5 minutes" : "每 5 分钟"],
    ["0 * * * *", en ? "Hourly" : "每小时"],
    ["0 3 * * *", en ? "Daily at 03:00 UTC" : "每天凌晨 3 点（UTC）"],
  ]);
  const cleanup = "system://sessions.cleanup";
  const heartbeat = "system://inbox.heartbeat";
  let jobs = $state.raw<Job[]>([]);
  let runs = $state.raw<Run[]>([]);
  let busy = $state(false);
  let error = $state("");
  let loadError = $state("");
  let mode = $state<"create" | "edit" | "delete" | "history" | null>(null);
  let id = $state("");
  let name = $state("");
  let cronExpression = $state("");
  let target = $state("");
  let webhook = $state("");
  let payload = $state("");
  let enabled = $state(true);

  function date(ms: number) {
    return formatDesktopDateTime(ms, harborEnv.locale, harborEnv.timeZoneId);
  }

  function status(value: string | null) {
    switch (value?.toLowerCase()) {
      case "success": case "succeeded": case "ok": return en ? "Success" : "成功";
      case "failed": case "failure": case "error": return en ? "Failed" : "失败";
      case "running": return en ? "Running" : "执行中";
      case "skipped": return en ? "Skipped" : "已跳过";
      default: return value || "—";
    }
  }

  const columns = $derived<DataGridColumn<Job>[]>([
    { key: "name", title: t("tasks.name"), width: "150px" },
    { key: "cronExpression", title: en ? "Cron (UTC)" : "Cron 表达式", width: "146px" },
    { key: "targetEndpoint", title: en ? "Target" : "执行目标" },
    { key: "nextRunMs", title: t("tasks.nextRun"), width: "185px", render: row => row.nextRunMs === null ? "—" : date(row.nextRunMs) },
    { key: "lastStatus", title: t("tasks.lastStatus"), width: "108px", render: row => status(row.lastStatus) },
    { key: "enabled", title: t("common.enabled"), width: "94px", render: row => t(row.enabled ? "common.enabled" : "common.disabled") },
  ]);
  const historyColumns = $derived<DataGridColumn<Run>[]>([
    { key: "startedAtMs", title: en ? "Started" : "开始时间", width: "185px", render: row => date(row.startedAtMs) },
    { key: "triggerKind", title: en ? "Trigger" : "触发方式", width: "110px",
      render: row => row.triggerKind === "manual" ? (en ? "Manual" : "手动") :
        ["scheduled", "cron", "schedule"].includes(row.triggerKind) ? (en ? "Scheduled" : "定时") : row.triggerKind },
    { key: "durationMs", title: en ? "Duration" : "耗时", numeric: true, width: "104px",
      render: row => row.durationMs.toLocaleString(harborEnv.locale) + " ms" },
    { key: "status", title: en ? "Status" : "状态", width: "96px", render: row => status(row.status) },
    { key: "outputSummary", title: en ? "Output summary" : "输出摘要" },
  ]);

  $effect(() => {
    untrack(() => void perform(refresh));
  });

  function describe(cause: unknown) {
    return cause instanceof Error ? cause.message : (en ? "Operation failed" : "操作失败");
  }

  async function perform(action: () => Promise<void>) {
    if (busy) return;
    busy = true;
    error = "";
    try {
      await action();
    } catch (cause) {
      error = describe(cause);
    } finally {
      busy = false;
    }
  }

  async function refresh() {
    loadError = "";
    try {
      jobs = (await systemApi.listCronJobs()).items;
    } catch (cause) {
      loadError = describe(cause);
    }
  }

  function open(next: "create" | "edit" | "delete", job?: Job) {
    mode = next;
    error = "";
    id = job?.id ?? "";
    name = job?.name ?? "";
    cronExpression = job?.cronExpression ?? "0 * * * *";
    const endpoint = job?.targetEndpoint ?? cleanup;
    target = [cleanup, heartbeat].includes(endpoint) ? endpoint : "custom";
    webhook = target === "custom" ? endpoint : "";
    payload = job?.payloadJson ?? "";
    enabled = job?.enabled ?? true;
  }

  function close() {
    mode = null;
    error = "";
    runs = [];
  }

  async function history(row: Job, execute = false) {
    if (execute) {
      await systemApi.runCronJobNow(row.id);
      await refresh();
    }
    name = row.name;
    mode = "history";
    runs = (await systemApi.listCronRuns(row.id)).items;
  }

  async function save() {
    if (mode === "delete") {
      await systemApi.deleteCronJob(id);
    } else {
      const payloadJson = payload.trim() || null;
      if (payloadJson) {
        try {
          JSON.parse(payloadJson);
        } catch {
          error = en ? "Enter valid JSON." : "请输入有效的 JSON。";
          return;
        }
      }
      const fields = {
        name: name.trim(), cronExpression: cronExpression.trim(), enabled, payloadJson,
        targetEndpoint: target === "custom" ? webhook.trim() : target,
      };
      if (mode === "edit") await systemApi.updateCronJob(id, fields);
      else await systemApi.createCronJob(fields);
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

<div class="scheduler tabular-nums" {@attach cellTitles}>
  <div class="jobs" inert={mode !== null}>
    <DataGrid rows={jobs} {columns} rowKey={row => row.id} loading={busy}
      emptyText={en ? "No scheduled tasks" : "暂无计划任务"} actionsTitle={t("common.actions")} actionsWidth={en ? "288px" : "226px"}>
      {#snippet toolbar()}
        <button class="button primary" disabled={busy} onclick={() => open("create")}><Plus size={15} />{t("tasks.create")}</button>
        {#if loadError || (error && !mode)}<span role="alert">{loadError || error}</span>{/if}
        <button class="button" disabled={busy} onclick={() => perform(refresh)}><RefreshCw size={14} />{t("common.refresh")}</button>
      {/snippet}
      {#snippet actions(row)}
        <button class="table-row-action" disabled={busy} onclick={() => perform(() => history(row, true))}>{t("tasks.runNow")}</button>
        <button class="table-row-action" disabled={busy} onclick={() => perform(() => history(row))}>{t("tasks.history")}</button>
        <button class="table-row-action" disabled={busy} onclick={() => open("edit", row)}>{t("common.edit")}</button>
        <button class="table-row-action danger" disabled={busy} onclick={() => open("delete", row)}>{t("common.delete")}</button>
      {/snippet}
    </DataGrid>
  </div>

  <div class="viewer">
    <FormModal open={mode === "history"} title={t("tasks.history") + " · " + name} saving={busy}
      cancelLabel={t("common.cancel")} confirmLabel={en ? "Close" : "关闭"} onclose={close} onconfirm={close}>
      {#if error}<p role="alert">{error}</p>{/if}
      <div class="history" tabindex="-1" {@attach node => node.focus()}>
        <DataGrid rows={runs} columns={historyColumns} rowKey={row => row.id} rowHeight={32}
          loading={busy} emptyText={en ? "No runs yet" : "暂无执行记录"} />
      </div>
    </FormModal>
  </div>

  <FormModal open={mode !== null && mode !== "history"} saving={busy} maximizable={mode !== "delete"}
    title={t(mode === "delete" ? "common.delete" : mode === "edit" ? "tasks.edit" : "tasks.create")}
    cancelLabel={t("common.cancel")} confirmLabel={t(mode === "delete" ? "common.delete" : "common.save")}
    onclose={close} onconfirm={() => perform(save)}>
    {#if error}<p role="alert">{error}</p>{/if}
    {#if mode === "delete"}
      <strong>{en ? `Delete scheduled task “${name}”?` : `确认删除计划任务“${name}”？`}</strong>
    {:else}
      <fieldset disabled={busy}>
        <label>{t("tasks.name")}<input required bind:value={name} /></label>
        <Switch bind:checked={enabled} label={t("common.enabled")} disabled={busy} />
        <label>{en ? "Schedule preset" : "快捷预设"}
          <select value={presets.some(([cron]) => cron === cronExpression) ? cronExpression : ""}
            onchange={event => cronExpression = event.currentTarget.value}>
            <option value="">{en ? "Custom" : "自定义"}</option>
            {#each presets as [cron, title]}<option value={cron}>{title}</option>{/each}
          </select>
        </label>
        <label>{t("tasks.cron")}<input class="cron" required bind:value={cronExpression} /></label>
        <label class="wide">{t("tasks.target")}
          <select bind:value={target}>
            <option value={cleanup}>{en ? "Clean up sessions" : "清理会话"} · {cleanup}</option>
            <option value={heartbeat}>{en ? "Inbox heartbeat" : "收件箱心跳"} · {heartbeat}</option>
            <option value="custom">{en ? "Custom Webhook URL" : "自定义 Webhook 地址"}</option>
          </select>
        </label>
        {#if target === "custom"}
          <label class="wide">{en ? "Webhook URL" : "Webhook 地址"}<input type="url" required bind:value={webhook} /></label>
        {/if}
        <label class="wide">{t("tasks.payload")}<textarea rows="4" spellcheck={false} bind:value={payload}></textarea></label>
      </fieldset>
    {/if}
  </FormModal>
</div>

<style>
  .scheduler, .jobs { position: relative; height: 100%; min-height: 0; }
  .jobs :global(.grid-toolbar) { flex-wrap: wrap; }
  .jobs :global(.harbor-grid) { min-width: 1220px; }
  .jobs :global(td:nth-child(2)), .cron, textarea { font-family: ui-monospace, monospace; }
  .scheduler :global(.modal-backdrop) { position: absolute; padding: 12px; }
  .scheduler :global(.modal-panel) { max-width: 100%; max-height: 100%; }
  .viewer :global(.footer-right button[type="button"]) { display: none; }
  .history { height: min(42vh, 360px); }
  .history :global(.harbor-grid) { min-width: 710px; }
  fieldset { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(240px, 100%), 1fr)); gap: 12px; align-items: end; min-width: 0; border: none; padding: 0; margin: 0; }
  label { display: grid; gap: 5px; min-width: 0; }
  .wide { grid-column: 1 / -1; }
  [role=alert] { color: var(--danger); overflow-wrap: anywhere; }
</style>
