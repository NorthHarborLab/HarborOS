<script setup lang="ts">
import {
  AppIcon,
  AppSidebarLayout,
  EmptyState,
  SearchBox,
  useAppFeedback,
  useAppLoading,
  type AppNavItem,
  type createDesktopClient,
  type DesktopCreateHostBackupInput,
  type DesktopHostBackupItem,
  type DesktopHostBackupPlan,
  type DesktopHostBackupTargets,
  type DesktopSaveHostBackupPlanInput,
} from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { computed, nextTick, onMounted, ref, watch } from "vue";
import { downloadBackup, loadBackups, resource } from "../api";
import { backupLocale, t } from "../backupMessages";
import {
  destinationLabel,
  encryptionLabel,
  formatBackupDateTime,
  formatBytes,
  getBackupColumns,
  getPlanColumns,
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
const feedback = useAppFeedback(client);
const loading = useAppLoading({ delayMs: 100 });

const activeTab = ref<WorkspaceTab>("packages");
const navCollapsed = ref(false);
const searchQuery = ref("");
const summary = ref<BackupSummary>();
const targets = ref<DesktopHostBackupTargets>();
const plans = ref<DesktopHostBackupPlan[]>([]);
const allItems = ref<DesktopHostBackupItem[]>([]);

const creatingBackup = ref(false);
const detailItem = ref<DesktopHostBackupItem>();
const planModalOpen = ref(false);
const editingPlan = ref<DesktopHostBackupPlan>();
const secretPrompt = ref<DesktopHostBackupItem>();

const busy = ref(false);
const verifyingId = ref<string>();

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
const navItems = computed<readonly AppNavItem[]>(() => [
  {
    id: "packages",
    label: t("navPackages"),
    icon: "lucide:archive-restore",
    badge: summary.value?.total,
  },
  {
    id: "plans",
    label: t("navPlans"),
    icon: "lucide:calendar-clock",
    badge: summary.value?.plansCount ?? (plans.value.length || undefined),
  },
  {
    id: "targets",
    label: t("navTargets"),
    icon: "lucide:hard-drive",
    badge: targetCount.value,
  },
]);

const [BackupGrid, backupGrid] = useVbenVxeGrid<DesktopHostBackupItem>({
  permissionResource: resource,
  persistenceKey: "host-backup-grid-v2",
  dataRefreshBlocked: () => busy.value || creatingBackup.value,
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridOptions: {
    columns: getBackupColumns(),
    height: "100%",
    rowConfig: { keyField: "id", isHover: true },
    showOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      autoLoad: false,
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
            await feedback.notifyError(error, t("loadBackupsFailed"));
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
  dataRefreshBlocked: () => busy.value || planModalOpen.value,
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridOptions: {
    columns: getPlanColumns(),
    height: "100%",
    rowConfig: { keyField: "id", isHover: true },
    showOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      autoLoad: false,
      response: { list: "result" },
      ajax: {
        query: async () => {
          try {
            const list = await api.listPlans();
            plans.value = list;
            const filtered = filterPlans(list, searchQuery.value);
            return { result: filtered, page: { total: filtered.length } };
          } catch (error) {
            await feedback.notifyError(error, t("loadPlansFailed"));
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});

watch(backupLocale, () => {
  backupGrid.setGridOptions({ columns: getBackupColumns() });
  planGrid.setGridOptions({ columns: getPlanColumns() });
});

function onSelectTab(id: string) {
  if (id === "packages" || id === "plans" || id === "targets") {
    activeTab.value = id;
  }
}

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
    await feedback.notifyError(error, t("loadTargetsFailed"));
  }
}

async function refreshAll() {
  await refreshTargets();
  if (activeTab.value === "packages" && backupGrid.isMounted) await backupGrid.query();
  if (activeTab.value === "plans" && planGrid.isMounted) await planGrid.query();
}

watch(activeTab, async (tab) => {
  if (tab === "targets") {
    await loading.withLoading(() => refreshTargets(), t("loadingWorkspace"));
  }
});

watch(searchQuery, () => {
  if (activeTab.value === "packages" && backupGrid.isMounted) void backupGrid.query();
  if (activeTab.value === "plans" && planGrid.isMounted) void planGrid.query();
});

onMounted(async () => {
  await loading.withLoading(async () => {
    await nextTick();
    await refreshTargets();
  }, t("loadingWorkspace"));
});

async function openApp(appId: string) {
  try {
    await client.window.open(appId);
  } catch (error) {
    await feedback.notifyError(error, t("openAppFailed", { appId }));
  }
}

function closeDialogs() {
  creatingBackup.value = false;
  detailItem.value = undefined;
  planModalOpen.value = false;
  editingPlan.value = undefined;
  secretPrompt.value = undefined;
}

async function createBackup(input: DesktopCreateHostBackupInput) {
  if (busy.value || !canManage.value) return;
  busy.value = true;
  try {
    await api.create(input);
    await feedback.tip.success(t("backupCreatedSuccess"));
    closeDialogs();
    if (backupGrid.isMounted) await backupGrid.query();
  } catch (error) {
    await feedback.notifyError(error, t("createBackupFailed"));
  } finally {
    busy.value = false;
  }
}

async function promptDeleteItem(row: DesktopHostBackupItem) {
  if (busy.value || !canManage.value) return;
  const label = client.permissions.canView(resource, "name")
    ? t("backupItemNamed", { name: row.name })
    : t("backupItemSelected");
  const decision = await feedback.message.confirm({
    type: "warning",
    title: t("deleteBackupTitle"),
    content: t("deleteBackupConfirm", { label }),
    buttons: [
      { id: "cancel", label: t("cancel"), variant: "secondary", autofocus: true },
      { id: "confirm", label: t("confirmDelete"), variant: "danger" },
    ],
  });
  if (decision.buttonId !== "confirm" || busy.value || !canManage.value) return;
  busy.value = true;
  try {
    await api.delete(row.id);
    await feedback.tip.success(t("backupDeleted"));
    if (backupGrid.isMounted) await backupGrid.query();
  } catch (error) {
    await feedback.notifyError(error, t("deleteBackupFailed"));
  } finally {
    busy.value = false;
  }
}

async function verifyItem(row: DesktopHostBackupItem, password?: string) {
  if (busy.value) return;
  busy.value = true;
  verifyingId.value = row.id;
  try {
    const result = await api.verify(row.id, password ? { password } : undefined);
    closeDialogs();
    if (result.valid) {
      await feedback.tip.success(t("verifyPassed", { count: result.entryCount }));
    } else {
      await feedback.tip.error(result.message || t("verifyFailedMsg"));
    }
  } catch (error) {
    await feedback.notifyError(error, t("verifyBackupFailed"));
  } finally {
    verifyingId.value = undefined;
    busy.value = false;
  }
}

async function downloadItem(row: DesktopHostBackupItem) {
  if (busy.value) return;
  busy.value = true;
  try {
    await downloadBackup(api, row.id);
    await feedback.tip.success(t("downloadStarted"));
  } catch (error) {
    await feedback.notifyError(error, t("downloadBackupFailed"));
  } finally {
    busy.value = false;
  }
}

function requestVerify(row: DesktopHostBackupItem) {
  if (row.encryptionMode === "password") {
    secretPrompt.value = row;
    return;
  }
  void verifyItem(row);
}

function onSecretConfirmed(password: string) {
  if (secretPrompt.value) void verifyItem(secretPrompt.value, password);
}

function openCreatePlan() {
  editingPlan.value = undefined;
  planModalOpen.value = true;
}

function openEditPlan(plan: DesktopHostBackupPlan) {
  editingPlan.value = plan;
  planModalOpen.value = true;
}

async function savePlan(input: DesktopSaveHostBackupPlanInput, planId: string | null) {
  if (busy.value || !canManage.value) return;
  busy.value = true;
  try {
    if (planId) {
      await api.updatePlan(planId, input);
      await feedback.tip.success(t("planUpdated"));
    } else {
      await api.createPlan(input);
      await feedback.tip.success(t("planCreated"));
    }
    closeDialogs();
    if (activeTab.value !== "plans") {
      activeTab.value = "plans";
      await nextTick();
    } else if (planGrid.isMounted) {
      await planGrid.query();
    }
    const latest = await loadBackups(api, client.permissions);
    summary.value = latest.summary;
    allItems.value = latest.page.result;
  } catch (error) {
    await feedback.notifyError(error, t("savePlanFailed"));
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
    await feedback.tip.success(plan.enabled ? t("planPaused") : t("planResumed"));
    if (planGrid.isMounted) await planGrid.query();
    const latest = await loadBackups(api, client.permissions);
    summary.value = latest.summary;
    allItems.value = latest.page.result;
  } catch (error) {
    await feedback.notifyError(error, t("togglePlanFailed"));
  } finally {
    busy.value = false;
  }
}

async function runPlanNow(plan: DesktopHostBackupPlan) {
  if (busy.value || !canManage.value) return;
  busy.value = true;
  try {
    const created = await api.runPlan(plan.id);
    await feedback.tip.success(t("planRunSucceeded", { fileName: created.fileName }));
    if (planGrid.isMounted) await planGrid.query();
    const latest = await loadBackups(api, client.permissions);
    summary.value = latest.summary;
    allItems.value = latest.page.result;
  } catch (error) {
    await feedback.notifyError(error, t("runPlanFailed"));
  } finally {
    busy.value = false;
  }
}

async function promptDeletePlan(plan: DesktopHostBackupPlan) {
  if (busy.value || !canManage.value) return;
  const decision = await feedback.message.confirm({
    type: "warning",
    title: t("deletePlanTitle"),
    content: t("deletePlanConfirm", { name: plan.name }),
    buttons: [
      { id: "cancel", label: t("cancel"), variant: "secondary", autofocus: true },
      { id: "confirm", label: t("confirmDelete"), variant: "danger" },
    ],
  });
  if (decision.buttonId !== "confirm" || busy.value || !canManage.value) return;
  busy.value = true;
  try {
    await api.deletePlan(plan.id);
    await feedback.tip.success(t("planDeleted"));
    if (planGrid.isMounted) await planGrid.query();
    const latest = await loadBackups(api, client.permissions);
    summary.value = latest.summary;
    allItems.value = latest.page.result;
  } catch (error) {
    await feedback.notifyError(error, t("deletePlanFailed"));
  } finally {
    busy.value = false;
  }
}

async function copyText(text: string, label: string) {
  try {
    await client.clipboard.writeText(text);
    await feedback.tip.success(t("copiedLabel", { label }));
  } catch {
    await feedback.tip.error(t("clipboardDenied"));
  }
}
</script>

<template>
  <AppSidebarLayout
    v-model:collapsed="navCollapsed"
    class="backup-workspace"
    :model-value="activeTab"
    :items="navItems"
    :loading="loading.visible.value"
    :loading-text="loading.text.value ?? t('loadingWorkspace')"
    :content-padding="false"
    :aria-label="t('sidebarAriaLabel')"
    persistence-key="host-backup.sidebar"
    @update:model-value="onSelectTab"
  >
    <template #sidebar-footer="{ collapsed }">
      <div
        class="backup-status-row"
        :class="{ 'is-collapsed': collapsed }"
        :data-ready="tpmReady"
        :title="tpmReady ? t('tpmReady') : t('tpmUnavailable')"
        :aria-label="collapsed ? (tpmReady ? t('tpmReady') : t('tpmUnavailable')) : undefined"
      >
        <AppIcon name="lucide:shield-check" :size="16" />
        <span v-if="!collapsed" class="backup-status-label">
          {{ tpmReady ? t("tpmReady") : t("tpmUnavailable") }}
        </span>
      </div>
    </template>

    <template #toolbar>
      <SearchBox
        v-if="activeTab !== 'targets'"
        v-model="searchQuery"
        class="backup-toolbar-search"
        :placeholder="
          activeTab === 'packages' ? t('searchPackagesPlaceholder') : t('searchPlansPlaceholder')
        "
        :aria-label="activeTab === 'packages' ? t('searchPackagesAria') : t('searchPlansAria')"
      />
      <span v-else class="toolbar-context">{{ t("targetsContext") }}</span>
      <div class="toolbar-spacer" />
      <button
        v-if="canManage && activeTab === 'packages'"
        type="button"
        class="button primary"
        :disabled="busy"
        @click="creatingBackup = true"
      >
        <AppIcon name="lucide:plus" :size="14" />{{ t("backupNow") }}
      </button>
      <button
        v-if="canManage && activeTab === 'plans'"
        type="button"
        class="button primary"
        :disabled="busy"
        @click="openCreatePlan()"
      >
        <AppIcon name="lucide:plus" :size="14" />{{ t("createPlan") }}
      </button>
      <button type="button" class="button" :disabled="busy" @click="refreshAll">
        <AppIcon name="lucide:refresh-cw" :size="14" />{{ t("refresh") }}
      </button>
    </template>

    <div class="backup-page">
      <dl class="backup-metrics">
        <div>
          <dt>{{ t("metricTotalPackages") }}</dt>
          <dd>{{ summary?.total ?? "—" }}</dd>
        </div>
        <div>
          <dt>{{ t("metricTotalSize") }}</dt>
          <dd>{{ summary ? formatBytes(summary.totalSizeBytes) : "—" }}</dd>
        </div>
        <div>
          <dt>{{ t("metricPlansRatio") }}</dt>
          <dd>
            {{
              summary
                ? `${summary.enabledPlansCount ?? 0} / ${summary.plansCount ?? plans.length}`
                : "—"
            }}
          </dd>
        </div>
        <div>
          <dt>{{ t("metricTpmHardware") }}</dt>
          <dd>
            <span class="pill" :class="tpmReady ? 'ok' : 'warn'">
              <AppIcon name="lucide:shield-check" :size="14" />
              {{ tpmReady ? t("hardwareReady") : t("unavailable") }}
            </span>
          </dd>
        </div>
        <div>
          <dt>{{ t("metricLocalRoot") }}</dt>
          <dd class="storage-path">
            {{ summary?.backupRootPath ?? "—" }}
          </dd>
        </div>
      </dl>

      <section
        v-if="activeTab === 'packages'"
        class="snapshot-list"
        :aria-label="t('packagesListAria')"
      >
        <BackupGrid @vue:mounted="backupGrid.query()">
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
                {{ verifyingId === row.id ? t("verifying") : t("verifyAction") }}
              </button>
              <button
                type="button"
                class="table-row-action"
                :disabled="busy"
                @click="downloadItem(row)"
              >
                {{ t("download") }}
              </button>
              <button
                type="button"
                class="table-row-action"
                :disabled="busy"
                @click="detailItem = row"
              >
                {{ t("details") }}
              </button>
              <button
                v-if="canManage"
                type="button"
                class="table-row-action"
                data-danger="true"
                :disabled="busy"
                @click="promptDeleteItem(row)"
              >
                {{ t("deleteAction") }}
              </button>
            </div>
          </template>
        </BackupGrid>
      </section>

      <section
        v-else-if="activeTab === 'plans'"
        class="snapshot-list"
        :aria-label="t('plansListAria')"
      >
        <PlanGrid @vue:mounted="planGrid.query()">
          <template #enabled="{ row }">
            <span class="pill" :class="row.enabled ? 'ok' : ''">{{
              row.enabled ? t("enabled") : t("disabled")
            }}</span>
          </template>
          <template #target="{ row }">
            <div class="pill-group">
              <span class="pill">{{ destinationLabel(row.destinationKind) }}</span>
              <span class="pill">{{ encryptionLabel(row.encryptionMode) }}</span>
            </div>
          </template>
          <template #triggers="{ row }">
            <div class="pill-group">
              <span v-if="row.scheduleEnabled" class="pill accent">
                {{
                  row.scheduleKind === "cron"
                    ? row.cronExpression
                    : t("everyMinutes", { minutes: row.intervalMinutes })
                }}
              </span>
              <span v-if="row.deviceTriggerEnabled" class="pill warn">
                {{ t("trigDeviceAttached") }}
              </span>
              <span v-if="row.pathChangeTriggerEnabled" class="pill">
                {{ t("trigPathChanged") }}
              </span>
            </div>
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
                {{ t("runNow") }}
              </button>
              <button
                v-if="canManage"
                type="button"
                class="table-row-action"
                :disabled="busy"
                @click="openEditPlan(row)"
              >
                {{ t("editAction") }}
              </button>
              <button
                v-if="canManage"
                type="button"
                class="table-row-action"
                :disabled="busy"
                @click="togglePlan(row)"
              >
                {{ row.enabled ? t("disableAction") : t("enableAction") }}
              </button>
              <button
                v-if="canManage"
                type="button"
                class="table-row-action"
                data-danger="true"
                :disabled="busy"
                @click="promptDeletePlan(row)"
              >
                {{ t("deleteAction") }}
              </button>
            </div>
          </template>
        </PlanGrid>
      </section>

      <section v-else class="targets-panel" :aria-label="t('navTargets')">
        <div class="target-section">
          <div class="target-section-head">
            <span>{{ t("blockDevicesTitle", { count: targets?.blockDevices.length ?? 0 }) }}</span>
          </div>
          <EmptyState
            v-if="!targets?.blockDevices.length"
            compact
            icon="lucide:hard-drive"
            :title="t('noBlockDevices')"
          />
          <div v-else class="target-grid">
            <div v-for="dev in targets.blockDevices" :key="dev.devicePath" class="target-card">
              <div class="target-card-title">
                <span class="mono">{{ dev.label || dev.model || dev.devicePath }}</span>
                <span class="pill" :class="dev.isRemovable ? 'warn' : ''">
                  {{ dev.isRemovable ? t("removableUsb") : dev.transport.toUpperCase() }}
                </span>
              </div>
              <div class="target-meta mono">
                {{
                  t("devicePathAndCapacity", {
                    path: dev.devicePath,
                    size: formatBytes(dev.sizeBytes),
                  })
                }}
              </div>
              <div class="target-meta mono">
                {{ t("deviceMount", { mount: dev.mountPoint || t("unmounted") }) }}
              </div>
              <div v-if="dev.usbId" class="target-meta mono">
                {{ t("usbIdLabel", { id: dev.usbId }) }}
              </div>
              <div v-if="dev.filesystemUuid" class="target-meta mono">
                {{ t("uuidLabel", { id: dev.filesystemUuid }) }}
              </div>
              <div v-if="dev.deviceIds[0]" class="target-meta mono">
                {{ t("byIdLabel", { id: dev.deviceIds[0] }) }}
              </div>
              <div class="target-actions">
                <button
                  v-if="dev.deviceIds[0] || dev.usbId || dev.filesystemUuid"
                  type="button"
                  class="button compact"
                  @click="
                    copyText(
                      dev.deviceIds[0] || dev.usbId || dev.filesystemUuid || '',
                      t('deviceIdentifierLabel'),
                    )
                  "
                >
                  <AppIcon name="lucide:copy" :size="14" />{{ t("copyId") }}
                </button>
              </div>
            </div>
          </div>
        </div>

        <div class="target-section">
          <div class="target-section-head">
            <span>{{ t("ossBucketsTitle", { count: targets?.ossBuckets.length ?? 0 }) }}</span>
            <button type="button" class="button compact" @click="openApp('object-storage')">
              <AppIcon name="lucide:cloud" :size="14" />{{ t("openObjectStorage") }}
            </button>
          </div>
          <EmptyState
            v-if="!targets?.ossBuckets.length"
            compact
            icon="lucide:cloud"
            :title="t('noOssBuckets')"
          />
          <div v-else class="target-grid">
            <div v-for="bucket in targets.ossBuckets" :key="bucket.bucketKey" class="target-card">
              <div class="target-card-title">
                <span>{{ bucket.name }}</span>
                <span class="pill accent">{{ bucket.providerKind }}</span>
              </div>
              <div class="target-meta mono">
                {{ t("bucketKeyMeta", { key: bucket.bucketKey }) }}
              </div>
              <div class="target-meta">
                {{ t("bucketProviderMeta", { name: bucket.profileName }) }}
              </div>
              <div class="target-meta">
                {{ t("bucketMaxSizeMeta", { size: formatBytes(bucket.maxFileBytes) }) }}
              </div>
            </div>
          </div>
        </div>

        <div class="target-section">
          <div class="target-section-head">
            <span>{{ t("sftpHostsTitle", { count: targets?.sftpHosts.length ?? 0 }) }}</span>
            <div class="target-head-actions">
              <button type="button" class="button compact" @click="openApp('host-terminal')">
                <AppIcon name="lucide:terminal" :size="14" />{{ t("openTerminal") }}
              </button>
            </div>
          </div>
          <EmptyState
            v-if="!targets?.sftpHosts.length"
            compact
            icon="lucide:terminal"
            :title="t('noSftpHosts')"
          />
          <div v-else class="target-grid">
            <div v-for="host in targets.sftpHosts" :key="host.id" class="target-card">
              <div class="target-card-title">
                <span>{{ host.name }}</span>
                <span class="pill" :class="host.fingerprintPinned ? 'ok' : 'danger'">
                  {{ host.fingerprintPinned ? t("fingerprintPinned") : t("fingerprintUnpinned") }}
                </span>
              </div>
              <div class="target-meta mono">
                {{ host.username }}@{{ host.host }}:{{ host.port }}
              </div>
              <div class="target-meta mono">
                {{ t("defaultRemoteDir", { path: host.defaultPath || "/var/backups/mistyberry" }) }}
              </div>
            </div>
          </div>
        </div>
      </section>
    </div>
  </AppSidebarLayout>

  <CreateBackupModal
    :open="creatingBackup"
    :busy="busy"
    :api="api"
    :feedback="feedback"
    :databases="databaseList"
    :max-source-bytes="maxSourceBytes"
    @cancel="closeDialogs"
    @submit="createBackup"
  />

  <BackupPlanModal
    :open="planModalOpen"
    :busy="busy"
    :api="api"
    :feedback="feedback"
    :databases="databaseList"
    :targets="targets"
    :editing-plan="editingPlan"
    @cancel="closeDialogs"
    @submit="savePlan"
  />

  <PackageDetailModal :open="!!detailItem" :item="detailItem" @cancel="closeDialogs" />

  <PackageSecretModal
    :open="!!secretPrompt"
    :title="t('verifyTitle')"
    :description="t('verifyDescription')"
    :confirm-text="t('verify')"
    :busy="busy"
    @cancel="closeDialogs"
    @confirm="onSecretConfirmed"
  />
</template>
