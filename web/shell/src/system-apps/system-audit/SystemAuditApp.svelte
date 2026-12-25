<script lang="ts">
  import { untrack } from "svelte";
  import { formatDesktopDateTime } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, type DataGridColumn } from "@harbor/ui";
  import { Download, RefreshCw } from "@lucide/svelte";
  import { systemApi, type AuditEventDto } from "../../core/systemApi";
  import { t } from "../../i18n/messages";

  let {}: Record<string, never> = $props();
  type Row = { [K in keyof AuditEventDto]: AuditEventDto[K] };
  const en = $derived(harborEnv.locale === "en-US");
  const categories = $derived<Record<string, string>>({
    auth: en ? "Authentication" : "身份验证", sudo: en ? "Elevation" : "提权",
    users: en ? "Users" : "用户", secrets: en ? "Secrets" : "密钥",
    tasks: en ? "Tasks" : "任务", notifications: en ? "Notifications" : "通知", ai: "AI",
  });
  let rows = $state.raw<Row[]>([]);
  let months = $state.raw<string[]>([]);
  let month = $state("");
  let category = $state("all");
  let search = $state("");
  let loading = $state(true);
  let error = $state("");
  let monthError = $state("");
  let requestId = 0;
  let monthRequest = 0;
  let timer: ReturnType<typeof setTimeout>;
  const columns = $derived<DataGridColumn<Row>[]>([
    { key: "createdAtMs", title: t("audit.col.time"), width: "185px", numeric: true, align: "left",
      render: row => formatDesktopDateTime(row.createdAtMs, harborEnv.locale, harborEnv.timeZoneId) },
    { key: "actorUsername", title: t("audit.col.actor"), width: "122px" },
    { key: "category", title: t("audit.category"), width: "128px", render: row => categories[row.category] ?? row.category },
    { key: "action", title: t("audit.col.action"), width: "160px" },
    { key: "target", title: t("audit.col.target"), width: "160px" },
    { key: "clientIp", title: t("audit.col.ip"), width: "145px" },
    { key: "detail", title: en ? "Details" : "详情" },
  ]);

  $effect(() => {
    untrack(refresh);
    return () => {
      clearTimeout(timer);
      requestId++;
      monthRequest++;
    };
  });

  function refresh() {
    void loadMonths();
    query();
  }

  async function loadMonths() {
    const current = ++monthRequest;
    monthError = "";
    try {
      const result = await systemApi.listAuditMonths();
      if (current === monthRequest) months = result.months;
    } catch (cause) {
      if (current === monthRequest) monthError = cause instanceof Error ? cause.message : t("audit.month");
    }
  }

  function query(delay = 0) {
    clearTimeout(timer);
    const current = ++requestId;
    loading = true;
    error = "";
    rows = [];
    if (delay) timer = setTimeout(() => loadRows(current), delay);
    else void loadRows(current);
  }

  async function loadRows(current: number) {
    try {
      const params: Parameters<typeof systemApi.queryAudits>[0] = {};
      if (month) params.month = month;
      if (category !== "all") params.category = category;
      if (search.trim()) params.search = search.trim();
      const result = await systemApi.queryAudits(params);
      if (current !== requestId) return;
      rows = result.items;
      month = result.activeMonth;
    } catch (cause) {
      if (current === requestId) error = cause instanceof Error ? cause.message : (en ? "Query failed" : "查询失败");
    } finally {
      if (current === requestId) loading = false;
    }
  }

  function download() {
    const blob = new Blob([JSON.stringify(rows, null, 2)], { type: "application/json;charset=utf-8" });
    const link = document.createElement("a");
    link.href = URL.createObjectURL(blob);
    link.download = `os_audit_${month}.json`;
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href), 1000);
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

<div class="audit" {@attach cellTitles}>
  <DataGrid {rows} {columns} {loading} rowKey={row => row.id} rowHeight={36}
    emptyText={en ? "No matching events" : "暂无匹配的审计记录"} actionsTitle={t("audit.col.outcome")} actionsWidth="106px">
    {#snippet toolbar()}
      <select aria-label={t("audit.month")} title={t("audit.month")} value={month}
        onchange={event => { month = event.currentTarget.value; query(); }}>
        {#if !month}<option value="">{t("audit.month")}</option>{/if}
        {#each month && !months.includes(month) ? [month, ...months] : months as item}
          <option value={item}>{item}</option>
        {/each}
      </select>
      <select aria-label={t("audit.category")} value={category}
        onchange={event => { category = event.currentTarget.value; query(); }}>
        <option value="all">{t("audit.allCategories")}</option>
        {#each Object.entries(categories) as [key, title]}<option value={key}>{title}</option>{/each}
      </select>
      <input type="search" aria-label={t("audit.search")} placeholder={t("audit.search")} value={search}
        oninput={event => { search = event.currentTarget.value; query(250); }}
        onkeydown={event => { if (event.key === "Enter" && !event.isComposing) query(); }} />
      <button class="button" onclick={refresh}><RefreshCw size={14} />{t("common.refresh")}</button>
      <button class="button" disabled={loading || !!error} onclick={download}>
        <Download size={14} />{en ? "Export JSON" : "导出 JSON"}
      </button>
      {#if error || monthError}<span role="alert">{error || monthError}</span>{/if}
    {/snippet}
    {#snippet actions(row)}
      {#if ["success", "ok", "succeeded"].includes(row.outcome.toLowerCase())}
        <span class="success">{en ? "Success" : "成功"}</span>
      {:else if ["failure", "failed", "error", "fail", "denied"].includes(row.outcome.toLowerCase())}
        <span class="failure">{en ? "Failed" : "失败"}</span>
      {:else}
        {row.outcome}
      {/if}
    {/snippet}
  </DataGrid>
</div>

<style>
  .audit { height: 100%; min-height: 0; }
  .audit :global(.grid-toolbar) { flex-wrap: wrap; gap: 8px; }
  .audit :global(.harbor-grid) { min-width: 1230px; }
  select { width: auto; }
  input { flex: 1 1 190px; min-width: 0; }
  .success { color: var(--success); }
  .failure, [role=alert] { color: var(--danger); overflow-wrap: anywhere; }
</style>
