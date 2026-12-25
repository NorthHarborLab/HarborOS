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
  let tab = $state(0);
  let actor = $state("");
  let action = $state("");
  let detail = $state<Row>();
  const filtered = $derived(rows.filter(row => (!actor || actor === row.actorUsername) && (!action || action === row.action)));
  const day = $derived(new Intl.DateTimeFormat(harborEnv.locale, { timeZone: harborEnv.timeZoneId, month:"short", day:"numeric" }));
  function counts(key: "action" | "actorUsername" | "outcome" | "createdAtMs") {
    const grouped = new Map<string, number>();
    for (const row of filtered) {
      const name = key === "createdAtMs" ? day.format(row.createdAtMs) : row[key];
      grouped.set(name, (grouped.get(name) ?? 0) + 1);
    }
    const values = [...grouped];
    return key === "createdAtMs" ? values.reverse() : values.sort((a,b) => b[1]-a[1]).slice(0,8);
  }
  const daily = $derived(counts("createdAtMs"));
  const peak = $derived(Math.max(1, ...daily.map(([,count]) => count)));
  function structured(row: Row) {
    try { return JSON.stringify({...row, detail:JSON.parse(row.detail)}, null, 2); }
    catch { return JSON.stringify(row, null, 2); }
  }
  function selectRow(node: HTMLElement) {
    function click(event: MouseEvent) {
      if (!(event.target instanceof Element) || event.target.closest("button,input,label") || window.getSelection()?.toString()) return;
      event.target.closest("tbody tr")?.querySelector<HTMLButtonElement>("[data-detail]")?.click();
    }
    node.addEventListener("click", click);
    return () => node.removeEventListener("click", click);
  }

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
    detail = undefined;
    actor = action = "";
    rows = [];
    if (delay) timer = setTimeout(() => loadRows(current), delay);
    else void loadRows(current);
  }

  async function loadRows(current: number) {
    try {
      const params: Parameters<typeof systemApi.queryAudits>[0] = { limit: 1000 };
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
    const blob = new Blob([JSON.stringify(filtered, null, 2)], { type: "application/json;charset=utf-8" });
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

{#snippet chart(title: string, data: [string,number][])}
  <article>
    <strong>{title}</strong>
    {#each data as [label, value]}
      <div class="bar">
        <span title={label}>{label || "—"}</span>
        <svg height="12" width="100%" aria-label={label}>
          <rect width="100%" height="12" rx="4" fill="var(--surface-muted)" />
          <rect width={100*value/Math.max(1,...data.map(item => item[1])) + "%"} height="12" rx="4" fill="var(--accent)" />
        </svg>
        {value.toLocaleString(harborEnv.locale)}
      </div>
    {:else}—{/each}
  </article>
{/snippet}

<div class="audit workspace tabular-nums" {@attach cellTitles}>
  <nav>
    {#each [en ? "Events" : "事件明细", en ? "Analytics" : "统计分析", en ? "Retention" : "归档保留"] as label, i}
      <button aria-pressed={tab === i} onclick={() => { tab = i; detail = undefined; }}>{label}</button>
    {/each}
  </nav>
  {#if error || monthError}<span role="alert">{error || monthError}</span>{/if}
  {#if tab === 0}
  <div class="grid" {@attach selectRow}>
  <DataGrid rows={filtered} {columns} {loading} rowKey={row => row.id} rowHeight={36}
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
      <select aria-label={t("audit.col.actor")} bind:value={actor}>
        <option value="">{en ? "All actors" : "全部操作者"}</option>
        {#each [...new Set(rows.map(r => r.actorUsername))].filter(Boolean) as value}<option>{value}</option>{/each}
      </select>
      <select aria-label={t("audit.col.action")} bind:value={action}>
        <option value="">{en ? "All actions" : "全部操作"}</option>
        {#each [...new Set(rows.map(r => r.action))] as value}<option>{value}</option>{/each}
      </select>
      <input type="search" aria-label={t("audit.search")} placeholder={t("audit.search")} value={search}
        oninput={event => { search = event.currentTarget.value; query(250); }}
        onkeydown={event => { if (event.key === "Enter" && !event.isComposing) query(); }} />
      <button class="button" onclick={refresh}><RefreshCw size={14} />{t("common.refresh")}</button>
      <button class="button" disabled={loading || !!error} onclick={download}>
        <Download size={14} />{en ? "Export JSON" : "导出 JSON"}
      </button>
      <small>{filtered.length} / {rows.length}</small>
    {/snippet}
    {#snippet actions(row)}
      <button class="table-row-action" data-detail onclick={() => detail = row}>
      {#if ["success", "ok", "succeeded"].includes(row.outcome.toLowerCase())}
        <span class="success">{en ? "Success" : "成功"}</span>
      {:else if ["failure", "failed", "error", "fail", "denied"].includes(row.outcome.toLowerCase())}
        <span class="failure">{en ? "Failed" : "失败"}</span>
      {:else}
        {row.outcome}
      {/if}
      </button>
    {/snippet}
  </DataGrid>
  </div>
  {#if detail}
    <aside>
      <button class="button" onclick={() => detail = undefined}>{en ? "Close" : "关闭"}</button>
      <h3>{detail.action}</h3><pre>{structured(detail)}</pre>
    </aside>
  {/if}
  {:else if tab === 1}
    <small>{month} · {en ? "Filtered events from up to 1,000 latest matches" : "最近最多 1,000 条匹配记录中的筛选结果"} · {filtered.length}</small>
    <div class="cards">
      {@render chart(t("audit.col.action"),counts("action"))}
      {@render chart(t("audit.col.actor"),counts("actorUsername"))}
      {@render chart(t("audit.col.outcome"),counts("outcome"))}
      <article class="timeline">
        <strong>{en ? "Daily events · days with matches" : "每日事件 · 仅显示有匹配记录的日期"}</strong>
        <svg width="100%" height="104" role="img" aria-label={en ? "Events by day" : "每日事件趋势"}>
          {#each daily as [label,count],i}
            <rect x={(i + 0.1)*100/daily.length+"%"} width={80/daily.length+"%"}
              y={104-100*count/peak} height={100*count/peak} fill="var(--accent)" rx="3">
              <title>{label} · {count}</title>
            </rect>
          {/each}
        </svg>
        <div class="line"><small>{daily[0]?.[0] ?? "—"}</small>
          <small>{en ? "Peak" : "峰值"} · {daily.length ? peak : 0}</small>
          <small>{daily.at(-1)?.[0] ?? "—"}</small></div>
      </article>
    </div>
  {:else}
    <div class="cards">
      <article>{en ? "Monthly databases" : "月度数据库"}<strong>{months.length}</strong></article>
      <article>{en ? "Oldest" : "最早月份"}<strong>{[...months].sort()[0] ?? "—"}</strong></article>
      <article>{en ? "Latest" : "最新月份"}<strong>{[...months].sort().at(-1) ?? "—"}</strong></article>
    </div>
    <div class="line"><strong>{en ? "Monthly partitions" : "月度分区"}</strong><button class="button" onclick={loadMonths}>{t("common.refresh")}</button></div>
    {#each months as item}
      <button class="button" onclick={() => { month = item; search = ""; category = "all"; tab = 0; query(); }}>
        {item} · os_audit_{item.replace("-", "_")}.db →
      </button>
    {/each}
  {/if}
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

  .timeline { grid-column:1 / -1; }
  .timeline .line { justify-content:space-between; }
  .bar { display:grid; grid-template-columns:42% 1fr 40px; gap:8px; align-items:center; font-size:12px; }
  .bar span { overflow:hidden; text-overflow:ellipsis; white-space:nowrap; }
  aside { position:absolute; inset:44px 0 0 auto; z-index:3; box-shadow:0 6px 24px #0002; }
  pre { white-space:pre-wrap; user-select:text; }
  .grid :global(tbody tr) { cursor:pointer; }
  .audit { height: 100%; min-height: 0; }
  .audit :global(.grid-toolbar) { flex-wrap: wrap; gap: 8px; }
  .audit :global(.harbor-grid) { min-width: 1230px; }
  select { max-width:170px; width: auto; }
  input { flex: 1 1 190px; min-width: 0; }
  .success { color: var(--success); }
  .failure, [role=alert] { color: var(--danger); overflow-wrap: anywhere; }
</style>
