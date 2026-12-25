<script lang="ts">
  import { untrack } from "svelte";
  import { generateSafeId, formatDesktopDateTime } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, FormModal, Switch, type DataGridColumn } from "@harbor/ui";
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
    readonly node: HostBlockNodeSnapshot;
    readonly allocated?: number;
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
  let activeTab = $state<"topology" | "smart" | "raid" | "luks">("topology");
  let historyOpen = $state(false);
  let dictionary = $state<string>();
  const tabs = $derived([
    { id: "topology", label: en ? "Disks & partitions" : "磁盘与分区", icon: HardDrive },
    { id: "luks", label: en ? "LUKS2 volumes" : "LUKS2 加密卷", icon: Lock },
    { id: "raid", label: en ? "MD RAID arrays" : "MD RAID 阵列", icon: Disc },
    { id: "smart", label: en ? "SMART health" : "SMART 健康监测", icon: Activity },
  ] as const);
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
    "188": { zh: "命令超时", en: "Command Timeout" },
    percentage_used: { zh: "NVMe 已用寿命百分比", en: "NVMe Percentage Used" },
    temperature: { zh: "NVMe 综合温度", en: "NVMe Composite Temperature" },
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

  const explanations: Record<string, [string, string]> = {
    "5": ["已被备用扇区替换的扇区数。持续增加时请备份数据。", "Sectors replaced by spares. Back up data if this count keeps rising."],
    "9": ["设备累计运行时间，单位通常为小时。", "Cumulative powered time, usually measured in hours."],
    "12": ["设备经历的通电循环总次数。", "Number of times the drive has been powered on."],
    "187": ["硬盘无法纠正并报告给主机的错误。", "Errors the drive could not correct and reported to the host."],
    "188": ["命令未能及时完成。检查供电、连接和控制器日志。", "Commands that timed out. Check power, connections and controller logs."],
    "194": ["硬盘内部温度。请对照厂商的工作温度范围。", "Internal drive temperature. Compare with the vendor operating range."],
    "197": ["读取不稳定，等待复查或重映射的扇区。", "Unstable sectors awaiting another read or remapping."],
    "198": ["离线扫描中发现的无法修复的扇区。", "Sectors that could not be corrected during an offline scan."],
    "199": ["数据传输校验失败。持续增长时检查线缆和接口。", "Link checksum errors. Check cables and connectors if the count rises."],
    percentage_used: ["已消耗的估计写入寿命。100% 表示达到额定耐久度。", "Estimated endurance consumed. 100% means rated endurance has been reached."],
    media_errors: ["控制器检测到的不可恢复数据完整性错误。", "Unrecoverable data integrity errors detected by the controller."],
    temperature: ["控制器报告的综合温度。高温可能触发限速。", "Composite temperature reported by the controller. Heat may trigger throttling."],
  };

  function formatSize(bytes: number): string {
    if (bytes <= 0) return "0 B";
    const units = ["B", "KiB", "MiB", "GiB", "TiB", "PiB"];
    const idx = Math.min(units.length - 1, Math.floor(Math.log(bytes) / Math.log(1024)));
    return `${(bytes / 1024 ** idx).toFixed(idx >= 3 ? 2 : 0)} ${units[idx]}`;
  }

  function formatSafety(val: string | number): string {
    const text = String(val);
    if (text === "1" || text === "Protected") return en ? "OS Protected" : "系统核心保护";
    if (text === "2" || text === "InUse") return en ? "Mounted / In Use" : "挂载使用中";
    if (text === "4" || text === "Available") return en ? "Available" : "空闲可用";
    if (text === "3" || text === "Reserved") return en ? "Reserved" : "已保留";
    return text;
  }

  function formatAssessment(val: string | number): string {
    const text = String(val);
    const labels = en
      ? ["Unknown", "Passed", "Failed", "Unsupported", "Standby skipped", "Timed out", "Invalid data", "Unavailable"]
      : ["未知", "健康通过", "故障", "不支持", "休眠跳过", "超时", "数据异常", "不可用"];
    const names = ["Unknown", "Passed", "Failed", "Unsupported", "SkippedSleeping", "TimedOut", "InvalidData", "Unavailable"];
    return labels[Number(text)] ?? labels[names.indexOf(text)] ?? (text === "Warning" && !en ? "预警" : text);
  }

  // HostBridge returns native field names in addition to the SDK variants used by older snapshots.
  function normalizeSmart(report: HostSmartDeviceReport & { statusMessage?: string }) {
    return { ...report, assessmentReason: report.assessmentReason ?? report.statusMessage ?? "",
      attributes: report.attributes.map((a: HostSmartRawAttribute & {
        key?: string; rawValueDecimalString?: string; threshold?: number;
      }) => ({ ...a, attributeId: a.attributeId ?? null, name: a.name ?? a.key ?? "—",
        rawDecimal: a.rawDecimal ?? a.rawValueDecimalString ?? "—", currentValue: a.currentValue ?? null,
        thresholdValue: a.thresholdValue ?? a.threshold ?? null })),
    };
  }

  function normalizeRaid(r: HostMdRaidArraySnapshot & {
    devicePath?: string; level?: string; activeDisks?: number; raidDisks?: number; failedDisks?: number; capacityBytes?: number;
  }) {
    return { ...r, mdDevicePath: r.mdDevicePath ?? r.devicePath ?? "—", raidLevel: r.raidLevel ?? r.level ?? "—",
      activeDevices: r.activeDevices ?? r.activeDisks ?? 0, totalDevices: r.totalDevices ?? r.raidDisks ?? 0,
      failedDevices: r.failedDevices ?? r.failedDisks ?? 0, sizeBytes: r.sizeBytes ?? r.capacityBytes ?? 0,
      members: r.members.map((m: typeof r.members[number] & { stateText?: string }) => ({ ...m, state: m.state ?? m.stateText ?? "—" })),
    };
  }

  function flattenNodes(nodes: readonly HostBlockNodeSnapshot[], depth = 0): FlatDiskRow[] {
    const out: FlatDiskRow[] = [];
    for (const node of nodes) {
      const indent = depth > 0 ? `${"  ".repeat(depth - 1)}└─ ` : "";
      const native = node as HostBlockNodeSnapshot & {
        kind?: string; protocol?: string; mediaKind?: string; capacityBytes?: number; allocatedBytes?: number; label?: string; readOnly?: boolean;
      };
      const media = native.mediaKind || (node.nodeType === "disk" ? (node.isRotational ? "HDD" : "SSD/NVMe") : node.nodeType ?? native.kind);
      const protocol = node.transport || native.protocol;
      const bus = protocol ? `${media} (${protocol.toUpperCase()})` : media || "—";
      const label = node.fileSystemLabel ?? native.label;
      const fs = node.fileSystemType || node.partitionTableType || "—";
      const mounts =
        node.mounts
          .map((m) => `${m.mountPoint} (${m.usagePercent.toFixed(0)}%)`)
          .join(", ") || "—";
      out.push({
        node: { ...node, isReadOnly: node.isReadOnly ?? native.readOnly ?? false },
        allocated: native.allocatedBytes ?? (node.children.length ? node.children.reduce((sum, child) => sum + child.sizeBytes, 0) : undefined),
        key: `${depth}:${node.identity.devicePath}`,
        displayPath: `${indent}${node.identity.devicePath}`,
        modelSerial: [node.model, node.serial].filter(Boolean).join(" · ") || "—",
        kindBus: bus,
        fsInfo: label ? `${fs} [${label}]` : fs,
        sizeBytes: node.sizeBytes ?? native.capacityBytes ?? 0,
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
      render: (r) => `${r.activeDevices}/${r.totalDevices} (${en ? "failed" : "故障"} ${r.failedDevices})`,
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
    { key: "startedAt", title: t("audit.col.time"), width: "195px", render: r => formatDesktopDateTime(Date.parse(r.startedAt), harborEnv.locale, harborEnv.timeZoneId) },
    { key: "operationId", title: "ID", width: "145px" },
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
      topology = { ...topo, raidArrays: topo.raidArrays.map(normalizeRaid),
        luksVolumes: topo.luksVolumes.map((v: HostLuksVolumeSnapshot & { activeMapperPath?: string }) =>
          ({ ...v, mapperDevicePath: v.mapperDevicePath ?? v.activeMapperPath ?? null })),
      };
      smartReports = smart.items.map(normalizeSmart);
      journal = logs.items.map((item: HostDiskOperationExecutionResult & {
        startedAtUtc?: string; message?: string; createdDeviceOrPath?: string;
      }) => ({ ...item, operationId: String(item.operationId), startedAt: item.startedAt ?? item.startedAtUtc ?? "",
        summary: item.summary ?? item.message ?? "", targetDevicePath: item.targetDevicePath ?? item.createdDeviceOrPath ?? "—" }));
      if (selectedSmartIdx >= smart.items.length) {
        selectedSmartIdx = 0;
      }
    } catch (err) {
      error = err instanceof Error ? err.message : en ? "Failed to inspect host storage" : "读取宿主机磁盘存储拓扑失败";
    } finally {
      busy = false;
    }
  }
  type Operation = 1 | 2 | 20;
  interface Review {
    payload: Record<string, unknown>;
    code: string;
    expires: number;
    affected: string[];
    warnings: string[];
  }

  let device = $state.raw<FlatDiskRow>();
  let operation = $state<Operation>(1);
  let mountPoint = $state("");
  let filesystem = $state("ext4");
  let overwrite = $state(false);
  let review = $state.raw<Review>();
  let typed = $state("");
  let problem = $state("");
  let outcome = $state("");
  const operationLabel = $derived(operation === 20 ? (en ? "Format" : "格式化")
    : operation === 2 ? (en ? "Unmount" : "卸载") : (en ? "Mount" : "挂载"));

  function canManage(row: FlatDiskRow) {
    return !row.node.isReadOnly && !row.node.children.length &&
      (row.node.mounts.length ? ["2", "InUse"] : ["4", "Available"]).includes(String(row.node.safetyState));
  }

  function configure(row: FlatDiskRow) {
    device = row;
    operation = row.node.mounts.length ? 2 : 1;
    mountPoint = row.node.mounts[0]?.mountPoint ?? "/mnt/harbor/";
    filesystem = "ext4";
    overwrite = false;
    review = undefined;
    problem = typed = outcome = "";
  }

  function strings(value: unknown) {
    return Array.isArray(value) ? value.filter((v): v is string => typeof v === "string") : [];
  }

  async function proceed() {
    if (busy || !device || !canManage(device)) return;
    problem = "";
    busy = true;
    try {
      if (!review) {
        const targetDevicePath = device.node.identity.devicePath;
        const payload = { kind: operation, targetDevicePath,
          ...(operation === 20 ? { fileSystemType: filesystem, allowOverwriteExistingSignatures: overwrite } : { mountPoint }),
        };
        const plan = await m2cApi.previewDiskOperation(payload);
        const expires = Date.parse(String(plan.expiresAtUtc));
        if (plan.canExecute !== true || plan.targetDevicePath !== targetDevicePath || plan.kind !== operation ||
            typeof plan.confirmationCode !== "string" || !plan.confirmationCode.trim() ||
            typeof plan.targetIdentityDigest !== "string" || !plan.targetIdentityDigest ||
            typeof plan.topologyVersion !== "string" || !plan.topologyVersion ||
            !Number.isFinite(expires) || expires <= Date.now() || strings(plan.blockingReasons).length) {
          problem = strings(plan.blockingReasons).join(" · ") || (en ? "Preview rejected or expired." : "预检被拒绝或已过期。");
          return;
        }
        review = {
          code: plan.confirmationCode, expires,
          affected: [...strings(plan.affectedDevices), ...strings(plan.affectedMounts)],
          warnings: strings(plan.warnings),
          payload: { ...payload, operationId: parseInt(generateSafeId(6), 16) + 1, idempotencyKey: generateSafeId(),
            expectedIdentityDigest: plan.targetIdentityDigest, expectedTopologyVersion: plan.topologyVersion,
            expectedSecondaryDigests: plan.secondaryIdentityDigests },
        };
        return;
      }
      if (Date.now() >= review.expires) {
        review = undefined;
        typed = "";
        problem = en ? "Preview expired. Preview again." : "预检已过期，请重新预检。";
        return;
      }
      if (typed !== review.code) {
        problem = en ? "Enter the exact confirmation code." : "请输入完全一致的确认码。";
        return;
      }
      const result: HostDiskOperationExecutionResult & { message?: string } =
        await m2cApi.submitDiskOperation({ ...review.payload, confirmationCode: typed });
      outcome = result.errorMessage || result.message || result.summary || String(result.state);
      device = undefined;
      review = undefined;
      typed = "";
    } catch (cause) {
      problem = cause instanceof Error ? cause.message : (en ? "Operation failed" : "操作失败");
    } finally {
      busy = false;
    }
    if (!device) await refreshAll();
  }
</script>

<div class="app">
  <div class="disks-layout" inert={dictionary !== undefined || !!device || historyOpen}>
    <div class="disks-toolbar">
      <div class="tab-group">
        {#each tabs as tab}
          <button type="button" class={["tab-btn", { active: activeTab === tab.id }]} aria-pressed={activeTab === tab.id}
            onclick={() => activeTab = tab.id}><tab.icon size={15} />{tab.label}</button>
        {/each}
      </div>

      <div class="toolbar-right">
        <button class="btn" onclick={() => historyOpen = true}><History size={14} />{t("disks.tab.journal")}</button>
        {#if activeTab === "smart"}
          <button class="btn" onclick={() => dictionary = ""}>{en ? "Attribute dictionary" : "属性字典"}</button>
          <Switch
            disabled={busy} checked={includeStandby}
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
          HostAgent: {topology.capabilities.hostAgentConnected ? (en ? "Connected" : "在线") : (en ? "Read-only" : "只读")}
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

    {#if outcome}<div class="result" role="status">{outcome}</div>{/if}
    {#if error}
      <div class="error-banner">{error}</div>
    {/if}

    {#if activeTab === "topology"}
      <div class="usage">
        {#each flatTopologyRows as row}
          {#if row.allocated != null && row.sizeBytes > 0}
            {@render bar(row.node.identity.devicePath + " · " + (en ? "Allocated" : "已分配"), row.allocated, row.sizeBytes)}
          {/if}
          {#each row.node.mounts as mount}
            {@render bar(mount.mountPoint + " · " + row.node.identity.devicePath, mount.usedBytes, mount.totalBytes)}
          {/each}
        {/each}
      </div>
      <div class="grid-region">
        <DataGrid
          columns={diskCols}
          rows={flatTopologyRows}
          rowKey={(r) => r.key}
          loading={busy}
          emptyText={en ? "No block devices discovered" : "未发现物理块设备或分区"}
          actionsTitle={t("common.actions")} actionsWidth="94px">
          {#snippet actions(row)}
            <button class="table-row-action" disabled={busy || !topology?.capabilities.hostAgentConnected || !canManage(row)}
              title={row.node.protectionReasons?.join(" · ")} onclick={() => configure(row)}>{en ? "Manage" : "管理"}</button>
          {/snippet}
        </DataGrid>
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
              <div class="smart-model">{rep.model || (en ? "Physical drive" : "物理磁盘")}</div>
              <div class="smart-kpis">
                <span>{t("disks.smart.status")}: {formatAssessment(rep.assessment)}</span>
                <span>{t("disks.smart.temp")}: {rep.temperatureCelsius != null ? `${rep.temperatureCelsius}°C` : "—"}</span>
                <span>{t("disks.smart.life")}: {rep.lifeUsedPercent != null ? `${rep.lifeUsedPercent}%` : "—"}</span>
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
              actionsTitle={en ? "Dictionary" : "字典"} actionsWidth="95px">
              {#snippet actions(row)}
                <button class="table-row-action" onclick={() => dictionary = String(row.attributeId ?? row.name.toLowerCase())}>
                  {en ? "Explain" : "解释"}
                </button>
              {/snippet}
            </DataGrid>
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
    {/if}
  </div>
  {#snippet bar(label: string, used: number, total: number)}
    <section>
      <strong>{label}</strong>
      <progress value={total ? used / total : 0} max="1" aria-label={label}></progress>
      <small>{formatSize(used)} / {formatSize(total)} · {total ? (100 * used / total).toFixed(1) + "%" : "—"}</small>
    </section>
  {/snippet}
  {#if dictionary !== undefined}
    <div class="drawer" role="dialog" tabindex="-1" aria-label={en ? "SMART dictionary" : "SMART 字典"}
      {@attach node => { node.focus(); }} onkeydown={event => { if (event.key === "Escape") dictionary = undefined; }}>
      <header><strong>{en ? "SMART dictionary" : "SMART 属性字典"}</strong>
        <button class="btn" onclick={() => dictionary = undefined}>{en ? "Close" : "关闭"}</button>
      </header>
      {#if dictionary && !Object.hasOwn(SMART_BILINGUAL_DICT, dictionary)}
        <p>{dictionary} · {en ? "Vendor-specific attribute. Consult the device documentation." : "厂商专用属性，请查阅设备文档。"}</p>
      {/if}
      {#each Object.entries(SMART_BILINGUAL_DICT).sort(([a], [b]) => Number(b === dictionary) - Number(a === dictionary)) as [id, item]}
        <section class={[{ highlighted: id === dictionary }]}>
          <strong>{id} · {en ? item.en : item.zh}</strong>
          <small>{en ? item.zh : item.en}</small>
          {#if explanations[id]}<span>{explanations[id][en ? 1 : 0]}</span>{/if}
        </section>
      {/each}
    </div>
  {/if}
  <FormModal open={historyOpen} title={t("disks.tab.journal")} cancelLabel={en ? "Close" : "关闭"}
    confirmLabel={t("common.refresh")} onclose={() => historyOpen = false} onconfirm={refreshAll}>
    <div class="journal">
      <DataGrid
        columns={journalCols}
        rows={journal}
        rowKey={(r) => r.operationId}
        emptyText={en ? "No disk mutation operations recorded" : "暂无磁盘分区或存储变更记录"}
      />
    </div>
  </FormModal>
  <FormModal open={!!device} title={en ? "Disk operation" : "磁盘操作"} maximizable={false} saving={busy}
    cancelLabel={t("common.cancel")} confirmLabel={review ? (en ? "Execute" : "确认执行") : (en ? "Preview" : "预检")}
    onclose={() => { device = undefined; review = undefined; typed = ""; }} onconfirm={proceed}>
    {#if device}
      <div class="fields">
        <strong>{device.node.identity.devicePath} · {device.modelSerial} · {formatSize(device.sizeBytes)}</strong>
        {#if review}
          <strong>{operationLabel} · {operation === 20 ? filesystem : mountPoint}</strong>
          <span>{en ? "Affected devices and mounts" : "受影响的设备和挂载点"} · {review.affected.join(", ")}</span>
          {#each review.warnings as warning}
            <span role="alert">{en && warning === "操作可能导致数据永久丢失" ? "Data may be permanently lost." : warning}</span>
          {/each}
          <small>{en ? "Expires" : "有效期至"} · {formatDesktopDateTime(review.expires, harborEnv.locale, harborEnv.timeZoneId)}</small>
          <label>{en ? "Type the exact code" : "请完整输入确认码"} <code>{review.code}</code>
            <input required autocomplete="off" spellcheck="false" bind:value={typed} />
          </label>
        {:else}
          <small>{en ? "Requires an active sudo session." : "需要已激活的 Sudo 短时提权会话。"}</small>
          {#if operation === 2}
            <label>{operationLabel}
              <select disabled={busy} bind:value={mountPoint}>{#each device.node.mounts as mount}<option value={mount.mountPoint}>{mount.mountPoint}</option>{/each}</select>
            </label>
          {:else}
            <select aria-label={t("common.actions")} bind:value={operation} disabled={busy}>
              <option value={1}>{en ? "Mount" : "挂载"}</option>
              <option value={20}>{en ? "Format filesystem" : "格式化文件系统"}</option>
            </select>
            {#if operation === 20}
              <span role="alert">{en ? "Formatting destroys existing data." : "格式化将销毁现有数据。"}</span>
              <select aria-label={t("disks.col.fs")} bind:value={filesystem} disabled={busy}>
                {#each ["ext4", "xfs", "vfat"] as fs}<option value={fs}>{fs}</option>{/each}
              </select>
              <Switch bind:checked={overwrite} disabled={busy} label={en ? "Allow overwriting existing signatures" : "允许覆盖已有文件系统签名"} />
            {:else}
              <label>{en ? "Mount point" : "挂载点"}<input required disabled={busy} bind:value={mountPoint} placeholder="/mnt/harbor/data" /></label>
            {/if}
          {/if}
        {/if}
        {#if problem}<span role="alert">{problem}</span>{/if}
      </div>
    {/if}
  </FormModal>
</div>

<style>
  .app { position: relative; height: 100%; font-variant-numeric: tabular-nums; }
  .app :global(.modal-backdrop) { position: absolute; padding: 12px; }
  .app :global(.modal-panel) { max-height: 100%; }
  .app :global(.harbor-grid) { min-width: 920px; }
  .usage { display: flex; overflow-x: auto; gap: 8px; flex: none; }
  section { display: grid; gap: 6px; padding: 12px; border: 1px solid var(--border); border-radius: 8px; background: var(--surface); }
  .usage section { min-width: 230px; flex: 1; }
  .usage strong { text-overflow: ellipsis; white-space: nowrap; overflow: hidden; }
  progress { width: 100%; height: 8px; accent-color: var(--accent); }
  .journal { height: 320px; }
  .fields { display: grid; gap: 14px; overflow-wrap: anywhere; }
  .fields input { width: 100%; margin-top: 6px; }
  [role=alert], code { color: var(--danger); }
  small { color: var(--text-muted); }
  .drawer section { margin-top: 10px; }
  .highlighted { border-color: var(--accent); }
  .result { padding: 10px; background: var(--surface); border-radius: 6px; }
  .drawer { position: absolute; inset: 0 0 0 auto; width: min(430px, 100%); box-sizing: border-box; z-index: 5;
    background: var(--surface-elevated); border-left: 1px solid var(--border); box-shadow: var(--shadow-elevated);
    padding: 18px; overflow: auto; overflow-wrap: anywhere; }
  .drawer header { display: flex; align-items: center; justify-content: space-between; gap: 10px; font-size: 16px; }

  .disks-layout {
    box-sizing: border-box;
    overflow: auto;
    display: flex;
    flex-direction: column;
    height: 100%;
    min-height: 0;
    gap: 8px;
    padding: 10px 12px;
    font-variant-numeric: tabular-nums;
  }

  .disks-toolbar, .cap-strip { flex: none; }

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
    border: 1px solid var(--border);
    background: var(--surface);
    color: var(--text-muted);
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
    border: 1px solid var(--border);
    background: var(--surface);
    color: var(--text);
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
    border: 1px solid var(--border);
    background: var(--surface);
    color: var(--text-muted);
    font-size: 11px;
    font-family: var(--font-mono);
  }

  .cap-pill.ok {
    color: var(--success, #16a34a);
    border-color: color-mix(in srgb, var(--success, #16a34a) 40%, var(--border));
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
    flex: 1 0 180px;
  }

  .empty-box {
    padding: 24px;
    border-radius: 8px;
    border: 1px solid var(--border);
    background: var(--surface);
    color: var(--text-muted);
    font-size: 13px;
    text-align: center;
  }

  .smart-cards {
    flex: none;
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
    border: 1px solid var(--border);
    background: var(--surface);
    color: var(--text);
    text-align: left;
    cursor: pointer;
  }

  .btn:hover:not(:disabled), .tab-btn:not(.active):hover, .smart-card:hover { background: var(--control-hover); }

  .smart-card.selected {
    border-color: var(--accent);
    background: color-mix(in srgb, var(--accent) 10%, var(--surface));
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
    background: var(--surface-elevated, var(--surface));
    border: 1px solid var(--border);
    font-size: 11px;
  }

  .smart-model {
    font-size: 12px;
    color: var(--text-muted);
  }

  .smart-kpis {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 4px;
    font-size: 11.5px;
    color: var(--text-muted);
  }
</style>
