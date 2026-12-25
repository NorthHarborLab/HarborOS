<script lang="ts">
  import { untrack } from "svelte";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, Switch, type DataGridColumn } from "@harbor/ui";
  import { Activity, Disc, HardDrive, History, Lock, RefreshCw } from "@lucide/svelte";
  import {
    m2cApi,
    type HostBlockNodeSnapshot,
    type HostDiskOperationExecutionResult,
    type HostLuksVolumeSnapshot,
    type HostMdRaidArraySnapshot,
    type HostSmartDeviceReport,
    type HostSmartRawAttribute,
    type HostStorageTopologySnapshot,
  } from "../../core/m2cApi";
  import { t } from "../../i18n/messages";

  let {}: Record<string, never> = $props();

  interface FlatDiskRow {
    readonly key: string;
    readonly displayPath: string;
    readonly modelSerial: string;
    readonly kindBus: string;
    readonly fsInfo: string;
    readonly sizeBytes: number;
    readonly mountsSummary: string;
    readonly safety: string;
  }

  const en = $derived(harborEnv.locale === "en-US");
  let activeTab = $state<"topology" | "smart" | "raid" | "luks" | "journal">("topology");
  let topology = $state<HostStorageTopologySnapshot | null>(null);
  let smartReports = $state.raw<HostSmartDeviceReport[]>([]);
  let selectedSmartIdx = $state(0);
  let includeStandby = $state(false);
  let journal = $state.raw<HostDiskOperationExecutionResult[]>([]);
  let busy = $state(false);
  let error = $state("");

  const SMART_BILINGUAL_DICT: Record<string, { zh: string; en: string }> = {
    "1": { zh: "底层读取错误率", en: "Raw Read Error Rate" },
    "5": { zh: "重映射扇区计数 (坏块替换)", en: "Reallocated Sectors Count" },
    "9": { zh: "累计通电运行小时数", en: "Power-On Hours" },
    "12": { zh: "电源开关循环次数", en: "Power Cycle Count" },
    "177": { zh: "闪存磨损均衡度", en: "Wear Leveling Count" },
    "187": { zh: "不可纠正ECC错误计数", en: "Reported Uncorrectable Errors" },
    "190": { zh: "气流摄氏温度", en: "Airflow Temperature" },
    "194": { zh: "盘体摄氏温度", en: "Device Temperature" },
    "197": { zh: "待重映射不稳定扇区计数", en: "Current Pending Sector Count" },
    "198": { zh: "脱机不可纠正扇区数", en: "Offline Uncorrectable Sectors" },
    "199": { zh: "CRC 接口传输错误计数", en: "UDMA CRC Error Count" },
    "241": { zh: "主机累计逻辑写入总量", en: "Total LBAs Written" },
    "242": { zh: "主机累计逻辑读取总量", en: "Total LBAs Read" },
    data_units_read: { zh: "NVMe 累计读取数据单元", en: "NVMe Data Units Read" },
    data_units_written: { zh: "NVMe 累计写入数据单元", en: "NVMe Data Units Written" },
    host_read_commands: { zh: "NVMe 主机读命令总数", en: "NVMe Host Read Commands" },
    host_write_commands: { zh: "NVMe 主机写命令总数", en: "NVMe Host Write Commands" },
    controller_busy_time: { zh: "控制器繁忙分钟数", en: "Controller Busy Time (min)" },
    power_cycles: { zh: "电源通断循环次数", en: "Power Cycles" },
    power_on_hours: { zh: "累计通电小时数", en: "Power-On Hours" },
    unsafe_shutdowns: { zh: "非正常断电次数", en: "Unsafe Shutdowns" },
    media_errors: { zh: "介质与数据完整性错误数", en: "Media and Data Integrity Errors" },
    num_err_log_entries: { zh: "错误日志条目累计数量", en: "Error Information Log Entries" },
  };

  function formatSize(bytes: number): string {
    if (bytes <= 0) return "0 B";
    const units = ["B", "KB", "MB", "GB", "TB", "PB"];
    const idx = Math.min(units.length - 1, Math.floor(Math.log(bytes) / Math.log(1024)));
    return `${(bytes / 1024 ** idx).toFixed(idx >= 3 ? 2 : 0)} ${units[idx]}`;
  }

  function formatSafety(val: string | number): string {
    const text = String(val);
    if (text === "1" || text === "Protected") return en ? "OS Protected" : "系统核心保护";
    if (text === "4" || text === "InUse") return en ? "Mounted / In Use" : "挂载使用中";
    if (text === "3" || text === "Available") return en ? "Available" : "空闲可用";
    if (text === "2" || text === "Reserved") return en ? "Reserved" : "已保留";
    return text;
  }

  function formatAssessment(val: string | number): string {
    const text = String(val);
    if (text === "0" || text === "Passed") return en ? "Healthy (PASSED)" : "健康通过";
    if (text === "1" || text === "Warning") return en ? "Warning" : "预警关注";
    if (text === "2" || text === "Failed") return en ? "CRITICAL FAIL" : "高危故障";
    if (text === "3" || text === "SkippedSleeping") return en ? "Standby Skipped" : "休眠跳过";
    return text;
  }

  function flattenNodes(nodes: readonly HostBlockNodeSnapshot[], depth = 0): FlatDiskRow[] {
    const out: FlatDiskRow[] = [];
    for (const node of nodes) {
      const indent = depth > 0 ? `${"  ".repeat(depth - 1)}└─ ` : "";
      const media = node.nodeType === "disk" ? (node.isRotational ? "HDD" : "SSD/NVMe") : node.nodeType;
      const bus = node.transport ? `${media} (${node.transport.toUpperCase()})` : media;
      const fs = node.fileSystemType || node.partitionTableType || "—";
      const mounts =
        node.mounts
          .map((m) => `${m.mountPoint} (${m.usagePercent.toFixed(0)}%)`)
          .join(", ") || "—";
      out.push({
        key: `${depth}:${node.identity.devicePath}`,
        displayPath: `${indent}${node.identity.devicePath}`,
        modelSerial: [node.model, node.serial].filter(Boolean).join(" · ") || "—",
        kindBus: bus,
        fsInfo: node.fileSystemLabel ? `${fs} [${node.fileSystemLabel}]` : fs,
        sizeBytes: node.sizeBytes,
        mountsSummary: mounts,
        safety: formatSafety(node.safetyState),
      });
      if (node.children?.length) {
        out.push(...flattenNodes(node.children, depth + 1));
      }
    }
    return out;
  }

  const flatTopologyRows = $derived(topology ? flattenNodes(topology.disks) : []);
  const activeSmart = $derived(smartReports[selectedSmartIdx] ?? smartReports[0] ?? null);

  const diskCols = $derived<DataGridColumn<FlatDiskRow>[]>([
    { key: "displayPath", title: t("disks.col.device"), width: "175px" },
    { key: "modelSerial", title: t("disks.col.model") },
    { key: "kindBus", title: t("disks.col.type"), width: "130px" },
    { key: "fsInfo", title: t("disks.col.fs"), width: "135px" },
    {
      key: "sizeBytes",
      title: t("disks.col.size"),
      width: "110px",
      align: "right",
      render: (r) => formatSize(r.sizeBytes),
    },
    { key: "mountsSummary", title: t("disks.col.mounts") },
    { key: "safety", title: t("disks.col.safety"), width: "125px" },
  ]);

  const smartAttrCols = $derived<DataGridColumn<HostSmartRawAttribute>[]>([
    {
      key: "attributeId",
      title: "ID",
      width: "65px",
      render: (r) => (r.attributeId !== null ? String(r.attributeId) : "NVMe"),
    },
    { key: "name", title: en ? "Attribute Key" : "指标键名", width: "190px" },
    {
      key: "meaning",
      title: en ? "Bilingual Diagnostic Meaning" : "SMART 指标语义解释",
      render: (r) => {
        const byId = r.attributeId !== null ? SMART_BILINGUAL_DICT[String(r.attributeId)] : undefined;
        const byName = SMART_BILINGUAL_DICT[r.name.toLowerCase()];
        const hit = byId ?? byName;
        return hit ? (en ? hit.en : hit.zh) : r.name;
      },
    },
    {
      key: "currentValue",
      title: en ? "Cur / Worst / Thresh" : "当前 / 最差 / 阈值",
      width: "145px",
      render: (r) =>
        r.currentValue !== null
          ? `${r.currentValue} / ${r.worstValue ?? "—"} / ${r.thresholdValue ?? "—"}`
          : "—",
    },
    { key: "rawDecimal", title: en ? "Raw Counter" : "原始计数值", width: "155px", align: "right" },
  ]);

  const raidCols = $derived<DataGridColumn<HostMdRaidArraySnapshot>[]>([
    { key: "mdDevicePath", title: t("disks.col.device"), width: "140px" },
    { key: "raidLevel", title: "RAID", width: "90px" },
    { key: "arrayState", title: en ? "State" : "阵列状态", width: "120px" },
    {
      key: "activeDevices",
      title: en ? "Members" : "在线成员盘",
      width: "120px",
      render: (r) => `${r.activeDevices}/${r.totalDevices} (fail:${r.failedDevices})`,
    },
    {
      key: "sizeBytes",
      title: t("disks.col.size"),
      width: "120px",
      align: "right",
      render: (r) => formatSize(r.sizeBytes),
    },
    {
      key: "members",
      title: en ? "Member Devices" : "成员设备明细",
      render: (r) => r.members.map((m) => `${m.devicePath}[${m.state}]`).join(", ") || "—",
    },
  ]);

  const luksCols = $derived<DataGridColumn<HostLuksVolumeSnapshot>[]>([
    { key: "backingDevicePath", title: t("disks.col.device"), width: "160px" },
    { key: "version", title: "LUKS", width: "85px" },
    { key: "luksUuid", title: "UUID", width: "260px" },
    { key: "cipher", title: en ? "Cipher" : "加密套件", width: "150px", render: (r) => r.cipher || "—" },
    {
      key: "isUnlocked",
      title: en ? "Lock Status" : "解锁状态",
      render: (r) =>
        r.isUnlocked
          ? `${en ? "Unlocked" : "已解锁"} (${r.mapperDevicePath ?? ""})`
          : en
            ? "Locked"
            : "已锁定",
    },
  ]);

  const journalCols = $derived<DataGridColumn<HostDiskOperationExecutionResult>[]>([
    { key: "startedAt", title: t("audit.col.time"), width: "195px" },
    { key: "kind", title: t("audit.col.action"), width: "150px", render: (r) => String(r.kind) },
    { key: "targetDevicePath", title: t("disks.col.device"), width: "145px" },
    { key: "state", title: t("audit.col.outcome"), width: "110px", render: (r) => String(r.state) },
    {
      key: "summary",
      title: en ? "Summary" : "执行摘要",
      render: (r) => r.errorMessage || r.summary,
    },
  ]);

  $effect(() => {
    untrack(() => {
      void refreshAll();
    });
  });

  async function refreshAll() {
    if (busy) return;
    busy = true;
    error = "";
    try {
      const [topo, smart, logs] = await Promise.all([
        m2cApi.getDiskTopology(),
        m2cApi.getDiskSmart(undefined, includeStandby),
        m2cApi.getDiskJournal(),
      ]);
      topology = topo;
      smartReports = smart.items;
      journal = logs.items;
      if (selectedSmartIdx >= smart.items.length) {
        selectedSmartIdx = 0;
      }
    } catch (err) {
      error = err instanceof Error ? err.message : en ? "Failed to inspect host storage" : "读取宿主机磁盘存储拓扑失败";
    } finally {
      busy = false;
    }
  }
</script>

<div class="disks-layout">
  <div class="disks-toolbar">
    <div class="tab-group">
      <button
        type="button"
        class={["tab-btn", { active: activeTab === "topology" }]}
        onclick={() => (activeTab = "topology")}
      >
        <HardDrive size={14} />
        <span>{t("disks.tab.topology")}</span>
      </button>
      <button
        type="button"
        class={["tab-btn", { active: activeTab === "smart" }]}
        onclick={() => (activeTab = "smart")}
      >
        <Activity size={14} />
        <span>{t("disks.tab.smart")}</span>
      </button>
      <button
        type="button"
        class={["tab-btn", { active: activeTab === "raid" }]}
        onclick={() => (activeTab = "raid")}
      >
        <Disc size={14} />
        <span>{t("disks.tab.raid")}</span>
      </button>
      <button
        type="button"
        class={["tab-btn", { active: activeTab === "luks" }]}
        onclick={() => (activeTab = "luks")}
      >
        <Lock size={14} />
        <span>{t("disks.tab.luks")}</span>
      </button>
      <button
        type="button"
        class={["tab-btn", { active: activeTab === "journal" }]}
        onclick={() => (activeTab = "journal")}
      >
        <History size={14} />
        <span>{t("disks.tab.journal")}</span>
      </button>
    </div>

    <div class="toolbar-right">
      {#if activeTab === "smart"}
        <Switch
          checked={includeStandby}
          onchange={(v) => {
            includeStandby = v;
            void refreshAll();
          }}
          label={t("disks.includeStandby")}
        />
      {/if}
      <button type="button" class="btn" disabled={busy} onclick={() => void refreshAll()}>
        <RefreshCw size={14} />
        <span>{t("common.refresh")}</span>
      </button>
    </div>
  </div>

  {#if topology}
    <div class="cap-strip">
      <span class={["cap-pill", { ok: topology.capabilities.hostAgentConnected }]}>
        HostAgent: {topology.capabilities.hostAgentConnected ? "Root UDS" : "Read-Only"}
      </span>
      <span class={["cap-pill", { ok: topology.capabilities.nvmeIoctlSupported }]}>NVMe ioctl</span>
      <span class={["cap-pill", { ok: topology.capabilities.sgIoSupported }]}>SCSI SG_IO</span>
      <span class={["cap-pill", { ok: topology.capabilities.sfdiskAvailable }]}>sfdisk</span>
      <span class={["cap-pill", { ok: topology.capabilities.mkfsExt4Available }]}>ext4</span>
      <span class={["cap-pill", { ok: topology.capabilities.mkfsXfsAvailable }]}>xfs</span>
      <span class={["cap-pill", { ok: topology.capabilities.mdadmAvailable }]}>mdadm</span>
      <span class={["cap-pill", { ok: topology.capabilities.cryptsetupAvailable }]}>LUKS2</span>
    </div>
  {/if}

  {#if error}
    <div class="error-banner">{error}</div>
  {/if}

  {#if activeTab === "topology"}
    <div class="grid-region">
      <DataGrid
        columns={diskCols}
        rows={flatTopologyRows}
        rowKey={(r) => r.key}
        loading={busy}
        emptyText={en ? "No block devices discovered" : "未发现物理块设备或分区"}
      />
    </div>
  {:else if activeTab === "smart"}
    {#if smartReports.length === 0}
      <div class="empty-box">
        {en
          ? "No physical NVMe/SATA/SAS SMART devices reported (virtual block devices such as virtio/loop do not expose hardware SMART logs)."
          : "当前宿主机未暴露物理 NVMe/SATA/SAS 硬件 SMART 页面（如云主机 virtio/loop 虚拟块设备不含物理 SMART 寄存器）。"}
      </div>
    {:else}
      <div class="smart-cards">
        {#each smartReports as rep, idx (rep.devicePath)}
          <button
            type="button"
            class={["smart-card", { selected: idx === selectedSmartIdx }]}
            onclick={() => (selectedSmartIdx = idx)}
          >
            <div class="smart-card-top">
              <strong>{rep.devicePath}</strong>
              <span class="proto-tag">{rep.protocol}</span>
            </div>
            <div class="smart-model">{rep.model || "Physical Drive"}</div>
            <div class="smart-kpis">
              <span>{t("disks.smart.status")}: {formatAssessment(rep.assessment)}</span>
              <span>{t("disks.smart.temp")}: {rep.temperatureCelsius !== null ? `${rep.temperatureCelsius}°C` : "—"}</span>
              <span>{t("disks.smart.life")}: {rep.lifeUsedPercent !== null ? `${rep.lifeUsedPercent}%` : "—"}</span>
              <span>{t("disks.smart.poh")}: {rep.powerOnHours ?? "—"}</span>
            </div>
          </button>
        {/each}
      </div>

      {#if activeSmart}
        <div class="grid-region">
          <DataGrid
            columns={smartAttrCols}
            rows={activeSmart.attributes}
            rowKey={(r) => `${r.attributeId ?? "nvme"}:${r.name}`}
            emptyText={activeSmart.assessmentReason}
          />
        </div>
      {/if}
    {/if}
  {:else if activeTab === "raid"}
    <div class="grid-region">
      <DataGrid
        columns={raidCols}
        rows={topology?.raidArrays ?? []}
        rowKey={(r) => r.mdDevicePath}
        emptyText={en ? "No active Linux MD RAID arrays" : "当前无活动 Linux MD RAID 软阵列"}
      />
    </div>
  {:else if activeTab === "luks"}
    <div class="grid-region">
      <DataGrid
        columns={luksCols}
        rows={topology?.luksVolumes ?? []}
        rowKey={(r) => r.backingDevicePath}
        emptyText={en ? "No LUKS encrypted volumes detected" : "未检测到 LUKS 加密卷"}
      />
    </div>
  {:else}
    <div class="grid-region">
      <DataGrid
        columns={journalCols}
        rows={journal}
        rowKey={(r) => r.operationId}
        emptyText={en ? "No disk mutation operations recorded" : "暂无磁盘分区或存储变更记录"}
      />
    </div>
  {/if}
</div>

<style>
  .disks-layout {
    display: flex;
    flex-direction: column;
    height: 100%;
    min-height: 0;
    gap: 8px;
    padding: 10px 12px;
    font-variant-numeric: tabular-nums;
  }

  .disks-toolbar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
    flex-wrap: wrap;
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
    padding: 0 11px;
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
    cursor: pointer;
  }

  .btn:disabled {
    opacity: 0.45;
    cursor: not-allowed;
  }

  .cap-strip {
    display: flex;
    align-items: center;
    gap: 6px;
    flex-wrap: wrap;
  }

  .cap-pill {
    padding: 2px 8px;
    border-radius: 999px;
    border: 1px solid var(--border-subtle);
    background: var(--surface-card);
    color: var(--text-muted);
    font-size: 11px;
    font-family: var(--font-mono);
  }

  .cap-pill.ok {
    color: var(--success, #16a34a);
    border-color: color-mix(in srgb, var(--success, #16a34a) 40%, var(--border-subtle));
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

  .empty-box {
    padding: 24px;
    border-radius: 8px;
    border: 1px solid var(--border-subtle);
    background: var(--surface-card);
    color: var(--text-secondary);
    font-size: 13px;
    text-align: center;
  }

  .smart-cards {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(240px, 1fr));
    gap: 8px;
  }

  .smart-card {
    display: flex;
    flex-direction: column;
    gap: 5px;
    padding: 10px;
    border-radius: 8px;
    border: 1px solid var(--border-subtle);
    background: var(--surface-card);
    color: var(--text-primary);
    text-align: left;
    cursor: pointer;
  }

  .smart-card.selected {
    border-color: var(--accent);
    background: color-mix(in srgb, var(--accent) 10%, var(--surface-card));
  }

  .smart-card-top {
    display: flex;
    align-items: center;
    justify-content: space-between;
    font-family: var(--font-mono);
    font-size: 13px;
  }

  .proto-tag {
    padding: 1px 6px;
    border-radius: 4px;
    background: var(--surface-elevated, var(--surface-card));
    border: 1px solid var(--border-subtle);
    font-size: 11px;
  }

  .smart-model {
    font-size: 12px;
    color: var(--text-secondary);
  }

  .smart-kpis {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 4px;
    font-size: 11.5px;
    color: var(--text-muted);
  }
</style>
