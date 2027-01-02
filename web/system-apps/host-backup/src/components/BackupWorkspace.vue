<script setup lang="ts">
import type {
  createDesktopClient,
  DesktopCreateHostBackupInput,
  DesktopHostBackupItem,
  DesktopHostBackupPlan,
  DesktopHostBackupTargets,
  DesktopSaveHostBackupPlanInput,
} from "@mistyberry/desktop-sdk";
import FeedbackToast from "@mistyberry/desktop-sdk/ui/FeedbackToast.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { useToastFeedback } from "@mistyberry/desktop-sdk/ui/useToastFeedback";
import {
  ArchiveRestore,
  CalendarClock,
  Cloud,
  Copy,
  HardDrive,
  PanelLeftClose,
  PanelLeftOpen,
  Plus,
  RefreshCw,
  Search,
  ShieldCheck,
  Terminal,
  X,
} from "lucide-vue-next";
import { computed, nextTick, onMounted, ref, watch } from "vue";
import { downloadBackup, errorMessage, loadBackups, resource } from "../api";
import {
  backupColumns,
  destinationLabel,
  encryptionLabel,
  formatBackupDateTime,
  formatBytes,
  planColumns,
  planStatusLabel,
  triggerLabel,
} from "../definitions/columns";
import type { BackupSummary, WorkspaceTab } from "../definitions/types";
import BackupPlanModal from "./BackupPlanModal.vue";
import CreateBackupModal from "./CreateBackupModal.vue";
import PackageDetailModal from "./PackageDetailModal.vue";
import PackageSecretModal from "./PackageSecretModal.vue";

const { client } = defineProps<{ client: ReturnType<typeof createDesktopClient> }>();
const api = client.hostBackup;

const activeTab = ref<WorkspaceTab>("packages");
const navCollapsed = ref(false);
const searchQuery = ref("");
const summary = ref<BackupSummary>();
const targets = ref<DesktopHostBackupTargets>();
const plans = ref<DesktopHostBackupPlan[]>([]);
const allItems = ref<DesktopHostBackupItem[]>([]);

const creatingBackup = ref(false);
const deletingItem = ref<DesktopHostBackupItem>();
const detailItem = ref<DesktopHostBackupItem>();
const planModalOpen = ref(false);
const editingPlan = ref<DesktopHostBackupPlan>();
const presetTriggerDeviceId = ref<string>();
const deletingPlan = ref<DesktopHostBackupPlan>();
const secretPrompt = ref<{
  item: DesktopHostBackupItem;
  action: "verify" | "decrypt-download";
}>();

const dialogError = ref("");
const busy = ref(false);
const verifyingId = ref<string>();
const { notice, dismiss, feedback } = useToastFeedback();
const success = feedback("success");
const failure = feedback();

const databaseList = computed(() => summary.value?.detectedSqliteDatabases ?? []);
const maxSourceBytes = computed(() => summary.value?.maxSourceBytes ?? 512 * 1024 * 1024);
const canManage = computed(() => !!summary.value?.canManage);
const tpmReady = computed(() =>
  Boolean(summary.value?.tpmAvailable || targets.value?.tpmAvailable),
);
const targetCount = computed(() =>
  targets.value
    ? targets.value.blockDevices.length +
      targets.value.ossBuckets.length +
      targets.value.sftpHosts.length
    : undefined,
);
const navItems = computed(() => [
  {
    id: "packages" as const,
    label: "备份包仓库",
    icon: ArchiveRestore,
    count: summary.value?.total,
  },
  {
    id: "plans" as const,
    label: "定时与条件方案",
    icon: CalendarClock,
    count: summary.value?.plansCount ?? (plans.value.length || undefined),
  },
  {
    id: "targets" as const,
    label: "存储目标与设备",
    icon: HardDrive,
    count: targetCount.value,
  },
]);

const deleteItemLabel = computed(() =>
  deletingItem.value && client.permissions.canView(resource, "name")
    ? `备份包“${deletingItem.value.name}”`
    : "所选备份包",
);

const [BackupGrid, backupGrid] = useVbenVxeGrid<DesktopHostBackupItem>({
  permissionResource: resource,
  persistenceKey: "host-backup-grid-v2",
  dataRefreshBlocked: () => busy.value || creatingBackup.value || !!deletingItem.value,
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridOptions: {
    columns: backupColumns,
    height: "100%",
    rowConfig: { keyField: "id", isHover: true },
    showOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: async () => {
          try {
            const data = await loadBackups(api, client.permissions);
            summary.value = data.summary;
            allItems.value = data.page.result;
            const filtered = filterItems(allItems.value, searchQuery.value);
            return { result: filtered, page: { total: filtered.length } };
          } catch (error) {
            summary.value = undefined;
            failure.value = errorMessage(error, "无法加载备份仓库");
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});

const [PlanGrid, planGrid] = useVbenVxeGrid<DesktopHostBackupPlan>({
  permissionResource: resource,
  persistenceKey: "host-backup-plans-v2",
  dataRefreshBlocked: () => busy.value || planModalOpen.value || !!deletingPlan.value,
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridOptions: {
    columns: planColumns,
    height: "100%",
    rowConfig: { keyField: "id", isHover: true },
    showOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: async () => {
          try {
            const list = await api.listPlans();
            plans.value = list;
            const filtered = filterPlans(list, searchQuery.value);
            return { result: filtered, page: { total: filtered.length } };
          } catch (error) {
            failure.value = errorMessage(error, "无法加载自动备份方案");
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});

function filterItems(items: DesktopHostBackupItem[], keyword: string) {
  const q = keyword.trim().toLowerCase();
  if (!q) return items;
  return items.filter(
    (x) =>
      x.name.toLowerCase().includes(q) ||
      x.id.toLowerCase().includes(q) ||
      (x.destinationTarget ?? "").toLowerCase().includes(q) ||
      destinationLabel(x.destinationKind).toLowerCase().includes(q),
  );
}

function filterPlans(list: DesktopHostBackupPlan[], keyword: string) {
  const q = keyword.trim().toLowerCase();
  if (!q) return list;
  return list.filter(
    (x) =>
      x.name.toLowerCase().includes(q) ||
      (x.triggerDeviceId ?? "").toLowerCase().includes(q) ||
      (x.ossBucketKey ?? "").toLowerCase().includes(q),
  );
}

async function refreshTargets() {
  try {
    targets.value = await api.listTargets();
  } catch (error) {
    failure.value = errorMessage(error, "无法读取存储目标与设备状态");
  }
}

async function refreshAll() {
  await refreshTargets();
  if (activeTab.value === "packages" && backupGrid.isMounted) await backupGrid.query();
  if (activeTab.value === "plans" && planGrid.isMounted) await planGrid.query();
}

watch(activeTab, async (tab) => {
  await nextTick();
  if (tab === "packages" && backupGrid.isMounted) await backupGrid.query();
  if (tab === "plans" && planGrid.isMounted) await planGrid.query();
  if (tab === "targets") await refreshTargets();
});

watch(searchQuery, () => {
  if (activeTab.value === "packages" && backupGrid.isMounted) void backupGrid.query();
  if (activeTab.value === "plans" && planGrid.isMounted) void planGrid.query();
});

onMounted(async () => {
  await nextTick();
  await Promise.all([
    backupGrid.isMounted ? backupGrid.reload() : Promise.resolve(),
    refreshTargets(),
  ]);
});

async function openApp(appId: string) {
  try {
    await client.window.open(appId);
  } catch (error) {
    failure.value = errorMessage(error, `无法打开应用 ${appId}`);
  }
}

function closeDialogs() {
  creatingBackup.value = false;
  deletingItem.value = undefined;
  detailItem.value = undefined;
  planModalOpen.value = false;
  editingPlan.value = undefined;
  presetTriggerDeviceId.value = undefined;
  deletingPlan.value = undefined;
  secretPrompt.value = undefined;
  dialogError.value = "";
}

async function createBackup(input: DesktopCreateHostBackupInput) {
  if (busy.value || !canManage.value) return;
  busy.value = true;
  dialogError.value = "";
  try {
    await api.create(input);
    success.value = "备份包已创建并通过完整性自检";
    closeDialogs();
    if (backupGrid.isMounted) await backupGrid.query();
  } catch (error) {
    dialogError.value = errorMessage(error, "创建备份包失败");
  } finally {
    busy.value = false;
  }
}

async function confirmDeleteItem() {
  if (busy.value || !canManage.value || !deletingItem.value) return;
  busy.value = true;
  dialogError.value = "";
  try {
    await api.delete(deletingItem.value.id);
    success.value = "已删除备份包";
    closeDialogs();
    if (backupGrid.isMounted) await backupGrid.query();
  } catch (error) {
    dialogError.value = errorMessage(error, "删除备份包失败");
  } finally {
    busy.value = false;
  }
}

async function verifyItem(row: DesktopHostBackupItem, password?: string) {
  if (busy.value) return;
  busy.value = true;
  verifyingId.value = row.id;
  dialogError.value = "";
  try {
    const result = await api.verify(row.id, password ? { password } : undefined);
    closeDialogs();
    if (result.valid) success.value = `完整性校验通过（${result.entryCount} 条目）`;
    else failure.value = result.message || "备份包完整性校验未通过";
  } catch (error) {
    const msg = errorMessage(error, "校验备份包失败");
    if (secretPrompt.value) dialogError.value = msg;
    else failure.value = msg;
  } finally {
    verifyingId.value = undefined;
    busy.value = false;
  }
}

async function downloadItem(row: DesktopHostBackupItem, decrypt: boolean, password?: string) {
  if (busy.value) return;
  busy.value = true;
  dialogError.value = "";
  try {
    await downloadBackup(api, row.id, decrypt ? { decrypt: true, password } : undefined);
    closeDialogs();
    success.value = decrypt ? "已发起流式解密下载" : "已发起备份包下载";
  } catch (error) {
    const msg = errorMessage(error, "下载备份包失败");
    if (secretPrompt.value) dialogError.value = msg;
    else failure.value = msg;
  } finally {
    busy.value = false;
  }
}

function requestVerify(row: DesktopHostBackupItem) {
  if (row.encryptionMode === "password") {
    dialogError.value = "";
    secretPrompt.value = { item: row, action: "verify" };
    return;
  }
  void verifyItem(row);
}

function requestDecryptDownload(row: DesktopHostBackupItem) {
  if (row.encryptionMode === "password") {
    dialogError.value = "";
    secretPrompt.value = { item: row, action: "decrypt-download" };
    return;
  }
  void downloadItem(row, true);
}

function onSecretConfirmed(password: string) {
  const prompt = secretPrompt.value;
  if (!prompt) return;
  if (prompt.action === "verify") void verifyItem(prompt.item, password);
  else void downloadItem(prompt.item, true, password);
}

function openCreatePlan(deviceSelector?: string) {
  editingPlan.value = undefined;
  presetTriggerDeviceId.value = deviceSelector;
  dialogError.value = "";
  planModalOpen.value = true;
}

function openEditPlan(plan: DesktopHostBackupPlan) {
  editingPlan.value = plan;
  presetTriggerDeviceId.value = undefined;
  dialogError.value = "";
  planModalOpen.value = true;
}

async function savePlan(input: DesktopSaveHostBackupPlanInput, planId: string | null) {
  if (busy.value || !canManage.value) return;
  busy.value = true;
  dialogError.value = "";
  try {
    if (planId) {
      await api.updatePlan(planId, input);
      success.value = "备份方案已更新";
    } else {
      await api.createPlan(input);
      success.value = "已创建自动备份方案";
    }
    closeDialogs();
    activeTab.value = "plans";
    await nextTick();
    if (planGrid.isMounted) await planGrid.query();
    if (backupGrid.isMounted) await backupGrid.query();
  } catch (error) {
    dialogError.value = errorMessage(error, "保存备份方案失败");
  } finally {
    busy.value = false;
  }
}

async function togglePlan(plan: DesktopHostBackupPlan) {
  if (busy.value || !canManage.value) return;
  busy.value = true;
  try {
    await api.updatePlan(plan.id, {
      name: plan.name,
      enabled: !plan.enabled,
      includeDatabases: plan.includeDatabases,
      selectedDatabases: [...plan.selectedDatabases],
      customPaths: [...plan.customPaths],
      excludePatterns: [...plan.excludePatterns],
      symlinkPolicy: plan.symlinkPolicy,
      destinationKind: plan.destinationKind,
      targetPath: plan.targetPath,
      targetDeviceId: plan.targetDeviceId,
      ossBucketKey: plan.ossBucketKey,
      sftpRemoteHostId: plan.sftpRemoteHostId,
      retentionKeepLatest: plan.retentionKeepLatest,
      encryptionMode: plan.encryptionMode,
      passwordSecretReference: plan.passwordSecretReference,
      scheduleEnabled: plan.scheduleEnabled,
      scheduleKind: plan.scheduleKind,
      cronExpression: plan.cronExpression,
      intervalMinutes: plan.intervalMinutes,
      timeZoneId: plan.timeZoneId,
      deviceTriggerEnabled: plan.deviceTriggerEnabled,
      triggerDeviceId: plan.triggerDeviceId,
      pathChangeTriggerEnabled: plan.pathChangeTriggerEnabled,
      quietWindowSeconds: plan.quietWindowSeconds,
      cooldownSeconds: plan.cooldownSeconds,
      guardRequireDeviceOnline: plan.guardRequireDeviceOnline,
      guardMaxCpuPercent: plan.guardMaxCpuPercent,
      guardMinFreeSpaceMiB: plan.guardMinFreeSpaceMiB,
      version: plan.version,
    });
    success.value = plan.enabled ? "已暂停该备份方案" : "已启用该备份方案";
    if (planGrid.isMounted) await planGrid.query();
  } catch (error) {
    failure.value = errorMessage(error, "更新方案状态失败");
  } finally {
    busy.value = false;
  }
}

async function runPlanNow(plan: DesktopHostBackupPlan) {
  if (busy.value || !canManage.value) return;
  busy.value = true;
  try {
    const created = await api.runPlan(plan.id);
    success.value = `方案执行成功：${created.fileName}`;
    if (planGrid.isMounted) await planGrid.query();
  } catch (error) {
    failure.value = errorMessage(error, "立即执行备份方案失败");
  } finally {
    busy.value = false;
  }
}

async function confirmDeletePlan() {
  if (busy.value || !canManage.value || !deletingPlan.value) return;
  busy.value = true;
  dialogError.value = "";
  try {
    await api.deletePlan(deletingPlan.value.id);
    success.value = "已删除备份方案";
    closeDialogs();
    if (planGrid.isMounted) await planGrid.query();
  } catch (error) {
    dialogError.value = errorMessage(error, "删除备份方案失败");
  } finally {
    busy.value = false;
  }
}

async function copyText(text: string, label: string) {
  try {
    await navigator.clipboard.writeText(text);
    success.value = `已复制${label}`;
  } catch {
    failure.value = "浏览器未允许访问剪贴板";
  }
}
</script>

<template>
  <main class="backup-workspace">
    <FeedbackToast :notice="notice" @dismiss="dismiss" />
    <aside
      class="backup-nav-rail"
      :class="{ collapsed: navCollapsed }"
      aria-label="MistyBerry Backup 功能导航"
    >
      <nav
        class="backup-nav-list"
        role="tablist"
        aria-orientation="vertical"
        aria-label="MistyBerry Backup 视图"
      >
        <button
          v-for="item in navItems"
          :key="item.id"
          type="button"
          role="tab"
          class="backup-nav-item"
          :aria-selected="activeTab === item.id"
          :aria-description="item.label"
          @click="activeTab = item.id"
        >
          <span class="backup-nav-indicator" aria-hidden="true" />
          <component :is="item.icon" :size="16" aria-hidden="true" />
          <span v-if="!navCollapsed" class="backup-nav-label">{{ item.label }}</span>
          <span v-if="!navCollapsed && item.count !== undefined" class="backup-nav-count">
            {{ item.count }}
          </span>
        </button>
      </nav>
      <div class="backup-nav-footer">
        <div class="backup-status-row" :data-ready="tpmReady">
          <ShieldCheck :size="14" aria-hidden="true" />
          <span v-if="!navCollapsed" class="backup-status-label">
            {{ tpmReady ? "TPM 2.0 就绪" : "TPM 2.0 不可用" }}
          </span>
        </div>
        <button
          type="button"
          class="backup-rail-toggle"
          :aria-label="navCollapsed ? '展开左侧导航栏' : '收起左侧导航栏'"
          :aria-expanded="!navCollapsed"
          @click="navCollapsed = !navCollapsed"
        >
          <PanelLeftOpen v-if="navCollapsed" :size="16" aria-hidden="true" />
          <PanelLeftClose v-else :size="16" aria-hidden="true" />
          <span v-if="!navCollapsed">收起导航</span>
        </button>
      </div>
    </aside>
    <div class="backup-main-stage">
      <header class="backup-toolbar">
        <form
          v-if="activeTab !== 'targets'"
          class="backup-search-form"
          role="search"
          @submit.prevent
        >
          <Search :size="14" aria-hidden="true" />
          <input
            v-model="searchQuery"
            type="search"
            :placeholder="
              activeTab === 'packages' ? '搜索名称 / 目标 / ID' : '搜索方案 / 设备 / 桶'
            "
            :aria-label="activeTab === 'packages' ? '搜索备份包' : '搜索自动备份方案'"
          />
          <button
            v-if="searchQuery"
            type="button"
            class="backup-clear-btn"
            aria-label="清空搜索"
            @click="searchQuery = ''"
          >
            <X :size="14" aria-hidden="true" />
          </button>
        </form>
        <span v-else class="toolbar-context">物理块设备、对象存储逻辑桶与 SFTP 远端目标</span>
        <div class="toolbar-spacer" />
        <button
          v-if="canManage && activeTab === 'packages'"
          type="button"
          class="button primary"
          :disabled="busy"
          @click="creatingBackup = true"
        >
          <Plus :size="14" />立即备份
        </button>
        <button
          v-if="canManage && activeTab === 'plans'"
          type="button"
          class="button primary"
          :disabled="busy"
          @click="openCreatePlan()"
        >
          <Plus :size="14" />新建方案
        </button>
        <button type="button" class="button" :disabled="busy" @click="refreshAll">
          <RefreshCw :size="14" />刷新
        </button>
      </header>

      <dl class="backup-metrics">
        <div>
          <dt>备份包总数</dt>
          <dd>{{ summary?.total ?? "—" }}</dd>
        </div>
        <div>
          <dt>总占用空间</dt>
          <dd>{{ summary ? formatBytes(summary.totalSizeBytes) : "—" }}</dd>
        </div>
        <div>
          <dt>启用方案 / 总数</dt>
          <dd>
            {{
              summary
                ? `${summary.enabledPlansCount ?? 0} / ${summary.plansCount ?? plans.length}`
                : "—"
            }}
          </dd>
        </div>
        <div>
          <dt>TPM 2.0 硬件</dt>
          <dd>
            <span
              class="pill"
              :class="summary?.tpmAvailable || targets?.tpmAvailable ? 'ok' : 'warn'"
            >
              <ShieldCheck :size="12" />
              {{ summary?.tpmAvailable || targets?.tpmAvailable ? "硬件就绪" : "不可用" }}
            </span>
          </dd>
        </div>
        <div>
          <dt>本地仓库路径</dt>
          <dd class="storage-path">
            {{ summary?.backupRootPath ?? "—" }}
          </dd>
        </div>
      </dl>

      <section v-show="activeTab === 'packages'" class="snapshot-list" aria-label="备份包列表">
        <BackupGrid>
          <template #destination="{ row }">
            <span class="pill">
              {{ destinationLabel(row.destinationKind) }}
            </span>
          </template>
          <template #encryption="{ row }">
            <span
              class="pill"
              :class="
                row.encryptionMode === 'tpm2'
                  ? 'ok'
                  : row.encryptionMode === 'password'
                    ? 'accent'
                    : ''
              "
            >
              {{ encryptionLabel(row.encryptionMode) }}
            </span>
          </template>
          <template #trigger="{ row }">
            <span>{{ triggerLabel(row.triggerKind) }}</span>
          </template>
          <template #sources="{ row }">
            <span> {{ row.includedDatabases.length }} / {{ row.includedPaths.length }} </span>
          </template>
          <template #size="{ row }">{{ formatBytes(row.sizeBytes) }}</template>
          <template #hash="{ row }">
            <code>{{ row.sha256 }}</code>
          </template>
          <template #created="{ row }">{{ formatBackupDateTime(row.createdAt) }}</template>
          <template #actions="{ row }">
            <div class="table-row-actions">
              <button
                type="button"
                class="table-row-action"
                :disabled="busy"
                @click="requestVerify(row)"
              >
                {{ verifyingId === row.id ? "校验中…" : "核验" }}
              </button>
              <button
                type="button"
                class="table-row-action"
                :disabled="busy"
                @click="downloadItem(row, false)"
              >
                {{ row.encryptionMode && row.encryptionMode !== "none" ? "原包" : "下载" }}
              </button>
              <button
                v-if="
                  row.encryptionMode &&
                  row.encryptionMode !== 'none' &&
                  (row.encryptionMode !== 'tpm2' || canManage)
                "
                type="button"
                class="table-row-action"
                :disabled="busy"
                @click="requestDecryptDownload(row)"
              >
                解密下载
              </button>
              <button
                type="button"
                class="table-row-action"
                :disabled="busy"
                @click="detailItem = row"
              >
                详情
              </button>
              <button
                v-if="canManage"
                type="button"
                class="table-row-action"
                data-danger="true"
                :disabled="busy"
                @click="deletingItem = row"
              >
                删除
              </button>
            </div>
          </template>
        </BackupGrid>
      </section>

      <section v-show="activeTab === 'plans'" class="snapshot-list" aria-label="自动与条件备份方案">
        <PlanGrid>
          <template #enabled="{ row }">
            <span class="pill" :class="row.enabled ? 'ok' : ''">{{
              row.enabled ? "启用" : "停用"
            }}</span>
          </template>
          <template #target="{ row }">
            <span class="pill">{{ destinationLabel(row.destinationKind) }}</span>
            <span class="pill" style="margin-left: 4px">{{
              encryptionLabel(row.encryptionMode)
            }}</span>
          </template>
          <template #triggers="{ row }">
            <span v-if="row.scheduleEnabled" class="pill accent" style="margin-right: 4px">
              {{
                row.scheduleKind === "cron" ? row.cronExpression : `每 ${row.intervalMinutes} 分钟`
              }}
            </span>
            <span v-if="row.deviceTriggerEnabled" class="pill warn" style="margin-right: 4px">
              设备插入
            </span>
            <span v-if="row.pathChangeTriggerEnabled" class="pill" style="margin-right: 4px">
              路径变更
            </span>
          </template>
          <template #status="{ row }">
            <span
              class="pill"
              :class="
                row.lastStatus === 'succeeded'
                  ? 'ok'
                  : row.lastStatus === 'failed'
                    ? 'danger'
                    : row.lastStatus === 'skipped'
                      ? 'warn'
                      : ''
              "
            >
              {{ planStatusLabel(row.lastStatus) }}
            </span>
          </template>
          <template #nextRun="{ row }">
            {{ formatBackupDateTime(row.nextRunAt) }}
          </template>
          <template #planActions="{ row }">
            <div class="table-row-actions">
              <button
                v-if="canManage"
                type="button"
                class="table-row-action"
                :disabled="busy"
                @click="runPlanNow(row)"
              >
                立即执行
              </button>
              <button
                v-if="canManage"
                type="button"
                class="table-row-action"
                :disabled="busy"
                @click="openEditPlan(row)"
              >
                编辑
              </button>
              <button
                v-if="canManage"
                type="button"
                class="table-row-action"
                :disabled="busy"
                @click="togglePlan(row)"
              >
                {{ row.enabled ? "停用" : "启用" }}
              </button>
              <button
                v-if="canManage"
                type="button"
                class="table-row-action"
                data-danger="true"
                :disabled="busy"
                @click="deletingPlan = row"
              >
                删除
              </button>
            </div>
          </template>
        </PlanGrid>
      </section>

      <section v-show="activeTab === 'targets'" class="targets-panel" aria-label="存储目标与设备">
        <div class="target-section">
          <div class="target-section-head">
            <span>宿主机块设备与可移动 U 盘（{{ targets?.blockDevices.length ?? 0 }}）</span>
            <small>支持按 by-id、UUID、USB VID:PID(:Serial) 匹配插入触发</small>
          </div>
          <div v-if="!targets?.blockDevices.length" class="empty-note">
            暂未检测到物理块设备或 U 盘
          </div>
          <div v-else class="target-grid">
            <div v-for="dev in targets.blockDevices" :key="dev.devicePath" class="target-card">
              <div class="target-card-title">
                <span class="mono">{{ dev.label || dev.model || dev.devicePath }}</span>
                <span class="pill" :class="dev.isRemovable ? 'warn' : ''">
                  {{ dev.isRemovable ? "可移动 / USB" : dev.transport.toUpperCase() }}
                </span>
              </div>
              <div class="target-meta mono">
                路径：{{ dev.devicePath }} · 容量：{{ formatBytes(dev.sizeBytes) }}
              </div>
              <div class="target-meta mono">挂载：{{ dev.mountPoint || "未挂载" }}</div>
              <div v-if="dev.usbId" class="target-meta mono">USB ID：{{ dev.usbId }}</div>
              <div v-if="dev.filesystemUuid" class="target-meta mono">
                UUID：{{ dev.filesystemUuid }}
              </div>
              <div v-if="dev.deviceIds[0]" class="target-meta mono">
                by-id：{{ dev.deviceIds[0] }}
              </div>
              <div class="target-actions">
                <button
                  v-if="dev.deviceIds[0] || dev.usbId || dev.filesystemUuid"
                  type="button"
                  class="button compact"
                  @click="
                    copyText(dev.deviceIds[0] || dev.usbId || dev.filesystemUuid || '', '设备标识')
                  "
                >
                  <Copy :size="12" />复制 ID
                </button>
                <button
                  v-if="canManage && (dev.deviceIds[0] || dev.usbId || dev.filesystemUuid)"
                  type="button"
                  class="button compact"
                  @click="openCreatePlan(dev.deviceIds[0] || dev.usbId || dev.filesystemUuid || '')"
                >
                  <Plus :size="12" />插入自动备份
                </button>
              </div>
            </div>
          </div>
        </div>

        <div class="target-section">
          <div class="target-section-head">
            <span>对象存储逻辑桶（{{ targets?.ossBuckets.length ?? 0 }}）</span>
            <button type="button" class="button compact" @click="openApp('object-storage')">
              <Cloud :size="12" />前往逻辑桶管理
            </button>
          </div>
          <div v-if="!targets?.ossBuckets.length" class="empty-note">
            当前未启用可用于备份的逻辑桶
          </div>
          <div v-else class="target-grid">
            <div v-for="bucket in targets.ossBuckets" :key="bucket.bucketKey" class="target-card">
              <div class="target-card-title">
                <span>{{ bucket.name }}</span>
                <span class="pill accent">{{ bucket.providerKind }}</span>
              </div>
              <div class="target-meta mono">代码：{{ bucket.bucketKey }}</div>
              <div class="target-meta">供应商：{{ bucket.profileName }}</div>
              <div class="target-meta">单包上限：{{ formatBytes(bucket.maxFileBytes) }}</div>
            </div>
          </div>
        </div>

        <div class="target-section">
          <div class="target-section-head">
            <span>SFTP 远程主机（{{ targets?.sftpHosts.length ?? 0 }}）</span>
            <div style="display: flex; gap: 6px">
              <button type="button" class="button compact" @click="openApp('host-terminal')">
                <Terminal :size="12" />打开 MistyBerry Terminal
              </button>
            </div>
          </div>
          <div v-if="!targets?.sftpHosts.length" class="empty-note">
            尚未配置远程 Linux 主机档案
          </div>
          <div v-else class="target-grid">
            <div v-for="host in targets.sftpHosts" :key="host.id" class="target-card">
              <div class="target-card-title">
                <span>{{ host.name }}</span>
                <span class="pill" :class="host.fingerprintPinned ? 'ok' : 'danger'">
                  {{ host.fingerprintPinned ? "指纹已钉扎" : "未钉扎指纹" }}
                </span>
              </div>
              <div class="target-meta mono">
                {{ host.username }}@{{ host.host }}:{{ host.port }}
              </div>
              <div class="target-meta mono">
                默认目录：{{ host.defaultPath || "/var/backups/mistyberry" }}
              </div>
            </div>
          </div>
        </div>
      </section>
    </div>

    <CreateBackupModal
      :open="creatingBackup"
      :busy="busy"
      :api="api"
      :databases="databaseList"
      :targets="targets"
      :max-source-bytes="maxSourceBytes"
      :error="dialogError"
      @cancel="closeDialogs"
      @reset="dialogError = ''"
      @submit="createBackup"
    />

    <BackupPlanModal
      :open="planModalOpen"
      :busy="busy"
      :api="api"
      :databases="databaseList"
      :targets="targets"
      :editing-plan="editingPlan"
      :preset-trigger-device-id="presetTriggerDeviceId"
      :error="dialogError"
      @cancel="closeDialogs"
      @submit="savePlan"
    />

    <PackageDetailModal :open="!!detailItem" :item="detailItem" @cancel="closeDialogs" />

    <PackageSecretModal
      :open="!!secretPrompt"
      :title="secretPrompt?.action === 'verify' ? '输入口令核验备份包' : '输入口令解密下载'"
      :description="
        secretPrompt?.action === 'verify'
          ? '服务端将在内存中流式解密并核对内层 tar.gz 结构，不会保存您的密码。'
          : '服务端校验密码后将签发 15 分钟限时流式解密票据，全程不落盘。'
      "
      :confirm-text="secretPrompt?.action === 'verify' ? '开始核验' : '获取解密下载'"
      :busy="busy"
      :error="dialogError"
      @cancel="closeDialogs"
      @confirm="onSecretConfirmed"
    />

    <FormModal
      :open="!!deletingItem"
      title="删除备份包"
      class="delete-modal narrow-modal"
      confirm-text="确认删除"
      initial-focus="cancel"
      :maximizable="false"
      :show-reset="false"
      :busy="busy"
      @cancel="closeDialogs"
      @confirm="confirmDeleteItem"
    >
      <div>确定删除{{ deleteItemLabel }}及其底层对象吗？删除后无法恢复。</div>
      <div v-if="dialogError" role="alert">{{ dialogError }}</div>
    </FormModal>

    <FormModal
      :open="!!deletingPlan"
      title="删除备份方案"
      class="delete-modal narrow-modal"
      confirm-text="确认删除"
      initial-focus="cancel"
      :maximizable="false"
      :show-reset="false"
      :busy="busy"
      @cancel="closeDialogs"
      @confirm="confirmDeletePlan"
    >
      <div>确定删除方案“{{ deletingPlan?.name }}”吗？已产出的备份包不会被删除。</div>
      <div v-if="dialogError" role="alert">{{ dialogError }}</div>
    </FormModal>
  </main>
</template>
