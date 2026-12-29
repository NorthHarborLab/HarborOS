<script setup lang="ts">
import { operationMessage } from "./operationMessages";
import {
  createDesktopClient,
  formatBytes,
  useNavigationHistory,
  type DesktopStorageBucket,
  type DesktopStorageBucketCreate,
  type DesktopStorageBucketUpdate,
  type DesktopStorageProfile,
  type DesktopStorageProvider,
  type DesktopStorageProviderCreate,
  type DesktopStorageProviderUpdate,
} from "@harbor/desktop-sdk";
import { formatDesktopDateTime } from "@harbor/desktop-sdk/ui/dateTime";
import EnumTag from "@harbor/desktop-sdk/ui/EnumTag.vue";
import FeedbackToast from "@harbor/desktop-sdk/ui/FeedbackToast.vue";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { useVbenVxeGrid } from "@harbor/desktop-sdk/ui/grid";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";
import { useWindowSettings } from "@harbor/desktop-sdk/ui/useWindowSettings";
import {
  CloudCog,
  Database,
  PanelLeftClose,
  PanelLeftOpen,
  Plus,
  RefreshCw,
  Search,
  ShieldCheck,
  TestTube2,
  X,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref, watch } from "vue";
import BucketEditorModal from "./components/BucketEditorModal.vue";
import BucketPermissionsModal from "./components/BucketPermissionsModal.vue";
import ProviderEditorModal from "./components/ProviderEditorModal.vue";
import StorageSettingsModal from "./components/StorageSettingsModal.vue";
import { defaultAccessLabel, errorMessage, providerLocationSummary } from "./format";

const client = createDesktopClient();
const theme = bindModuleTheme(client);

const ready = ref(false);
const activeTab = ref<"buckets" | "providers">("buckets");
const navCollapsed = ref(false);
const bucketSearch = ref("");
const providerSearch = ref("");

const tabHistory = useNavigationHistory<"buckets" | "providers">({
  source: () => activeTab.value,
  client,
  enabled: () =>
    ready.value &&
    !settingsOpen.value &&
    !bucketEditorOpen.value &&
    !aclModalOpen.value &&
    !providerEditorOpen.value &&
    deleteTarget.value === null,
  apply: (next) => {
    activeTab.value = next;
  },
});

const perms = reactive({
  bucketRead: false,
  bucketCreate: false,
  bucketEdit: false,
  bucketDelete: false,
  providerRead: false,
  providerCreate: false,
  providerEdit: false,
  providerDelete: false,
  providerTest: false,
  secretRead: false,
  fileRead: false,
  fileEdit: false,
});

const toast = ref<{ id: number; type: "success" | "error"; message: string } | undefined>();
let toastSeq = 0;
let toastTimer: number | undefined;
function notify(message: string, type: "success" | "error" = "success") {
  toast.value = { id: ++toastSeq, type, message };
  if (toastTimer !== undefined) window.clearTimeout(toastTimer);
  toastTimer = window.setTimeout(() => {
    toast.value = undefined;
  }, 4000);
}

// Settings modal (cache status + cleanup policy)
const settingsOpen = ref(false);
useWindowSettings(client, {
  enabled: () => ready.value && (perms.bucketRead || perms.fileRead),
  open: settingsOpen,
  label: "缓存与清理设置",
});

// Bucket modals
const profiles = ref<DesktopStorageProfile[]>([]);
const bucketEditorOpen = ref(false);
const editingBucket = ref<DesktopStorageBucket | null>(null);
const bucketEditorBusy = ref(false);
const bucketEditorError = ref("");

const aclModalOpen = ref(false);
const aclBucket = ref<DesktopStorageBucket | null>(null);

const deleteTarget = ref<{
  kind: "bucket" | "provider";
  id: string;
  name: string;
  version: string;
} | null>(null);
const deleteBusy = ref(false);

// Provider modals
const secretRecords = ref<string[]>([]);
const providerEditorOpen = ref(false);
const editingProvider = ref<DesktopStorageProvider | null>(null);
const providerEditorBusy = ref(false);
const providerEditorError = ref("");
const testingProviderId = ref<string | null>(null);

const [BucketGrid, bucketGridApi] = useVbenVxeGrid<DesktopStorageBucket>({
  dataResources: ["storage.bucket"],
  persistenceKey: "object-storage-buckets-v1",
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    height: "100%",
    rowConfig: { isHover: true, keyField: "id" },
    pagerConfig: { enabled: true, pageSize: 20 },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { custom: true },
    proxyConfig: {
      autoLoad: false,
      ajax: {
        query: async ({ page }) => {
          const res = await client.storageAdmin.buckets({
            page: page?.currentPage ?? 1,
            pageSize: page?.pageSize ?? 20,
            search: bucketSearch.value.trim() || undefined,
          });
          return { result: res.items, page: { total: res.total } };
        },
      },
    },
    columns: [
      { field: "name", title: "逻辑桶", minWidth: 106, slots: { default: "name" } },
      { field: "description", title: "用途说明", minWidth: 92, slots: { default: "description" } },
      { field: "profileName", title: "存储供应商", width: 96, slots: { default: "profile" } },
      {
        field: "maxFileBytes",
        title: "单文件上限",
        width: 80,
        align: "right",
        slots: { default: "maxFile" },
      },
      {
        field: "defaultAccess",
        title: "默认访问",
        width: 88,
        slots: { default: "defaultAccess" },
      },
      {
        field: "permissionCount",
        title: "授权用户",
        width: 68,
        align: "right",
        slots: { default: "permissions" },
      },
      {
        field: "allowBackupTarget",
        title: "备份目标",
        width: 68,
        slots: { default: "backup" },
      },
      { field: "enabled", title: "状态", width: 62, slots: { default: "enabled" } },
      { field: "updatedAt", title: "更新时间", width: 132, slots: { default: "updatedAt" } },
      {
        field: "id",
        title: "操作",
        width: 132,
        align: "right",
        fixed: "right",
        slots: { default: "actions" },
      },
    ],
  },
});

const [ProviderGrid, providerGridApi] = useVbenVxeGrid<DesktopStorageProvider>({
  dataResources: ["storage.provider"],
  persistenceKey: "object-storage-providers-v1",
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    height: "100%",
    rowConfig: { isHover: true, keyField: "id" },
    pagerConfig: { enabled: true, pageSize: 20 },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { custom: true },
    proxyConfig: {
      autoLoad: false,
      ajax: {
        query: async ({ page }) => {
          const res = await client.storageAdmin.providers({
            page: page?.currentPage ?? 1,
            pageSize: page?.pageSize ?? 20,
            search: providerSearch.value.trim() || undefined,
          });
          return { result: res.items, page: { total: res.total } };
        },
      },
    },
    columns: [
      { field: "name", title: "供应商", minWidth: 124, slots: { default: "name" } },
      { field: "kind", title: "类型", width: 96, slots: { default: "kind" } },
      { field: "bucket", title: "存储位置", minWidth: 140, slots: { default: "location" } },
      { field: "secretReference", title: "凭据引用", minWidth: 112, slots: { default: "secret" } },
      { field: "accessMode", title: "访问模式", width: 88, slots: { default: "accessMode" } },
      { field: "enabled", title: "状态", width: 64, slots: { default: "enabled" } },
      { field: "updatedAt", title: "更新时间", width: 132, slots: { default: "updatedAt" } },
      {
        field: "id",
        title: "操作",
        width: 140,
        align: "right",
        fixed: "right",
        slots: { default: "actions" },
      },
    ],
  },
});

const hasAnyTab = computed(() => perms.bucketRead || perms.providerRead);

const visibleTabs = computed(() => {
  const items: Array<{
    id: "buckets" | "providers";
    labelKey: "tabBuckets" | "tabProviders";
    icon: typeof Database;
    testId: string;
  }> = [];
  if (perms.bucketRead) {
    items.push({
      id: "buckets",
      labelKey: "tabBuckets",
      icon: Database,
      testId: "tab-buckets",
    });
  }
  if (perms.providerRead) {
    items.push({
      id: "providers",
      labelKey: "tabProviders",
      icon: CloudCog,
      testId: "tab-providers",
    });
  }
  return items;
});

function navigateTabs(event: KeyboardEvent) {
  const tabs = visibleTabs.value;
  if (tabs.length <= 1) return;
  const index = tabs.findIndex((tab) => tab.id === activeTab.value);
  const targets: Record<string, number> = {
    ArrowUp: index <= 0 ? tabs.length - 1 : index - 1,
    ArrowDown: index < 0 || index === tabs.length - 1 ? 0 : index + 1,
    Home: 0,
    End: tabs.length - 1,
  };
  const targetIndex = targets[event.key];
  if (targetIndex === undefined) return;
  const target = tabs[targetIndex];
  if (!target) return;
  event.preventDefault();
  activeTab.value = target.id;
  document.getElementById(`os-nav-${target.id}`)?.focus();
}

async function refreshPermissions() {
  const [
    bucketRead,
    bucketCreate,
    bucketEdit,
    bucketDelete,
    providerRead,
    providerCreate,
    providerEdit,
    providerDelete,
    providerTest,
    secretRead,
    fileRead,
    fileEdit,
  ] = await Promise.all([
    client.permissions.can("storage.bucket", "read"),
    client.permissions.can("storage.bucket", "create"),
    client.permissions.can("storage.bucket", "edit"),
    client.permissions.can("storage.bucket", "delete"),
    client.permissions.can("storage.provider", "read"),
    client.permissions.can("storage.provider", "create"),
    client.permissions.can("storage.provider", "edit"),
    client.permissions.can("storage.provider", "delete"),
    client.permissions.can("storage.provider", "test"),
    client.permissions.can("secret.vault", "read"),
    client.permissions.can("storage.file", "read"),
    client.permissions.can("storage.file", "edit"),
  ]);
  perms.bucketRead = bucketRead;
  perms.bucketCreate = bucketCreate;
  perms.bucketEdit = bucketEdit;
  perms.bucketDelete = bucketDelete;
  perms.providerRead = providerRead;
  perms.providerCreate = providerCreate;
  perms.providerEdit = providerEdit;
  perms.providerDelete = providerDelete;
  perms.providerTest = providerTest;
  perms.secretRead = secretRead;
  perms.fileRead = fileRead;
  perms.fileEdit = fileEdit;

  if (!perms.bucketRead && perms.providerRead) {
    activeTab.value = "providers";
  } else if (perms.bucketRead && !perms.providerRead) {
    activeTab.value = "buckets";
  }
  tabHistory.reset(activeTab.value);
}

async function reloadCurrentTab(reset = false) {
  await nextTick();
  if (activeTab.value === "buckets" && perms.bucketRead && bucketGridApi.isMounted) {
    if (reset) await bucketGridApi.reload();
    else await bucketGridApi.query();
  } else if (activeTab.value === "providers" && perms.providerRead && providerGridApi.isMounted) {
    if (reset) await providerGridApi.reload();
    else await providerGridApi.query();
  }
}

watch(activeTab, () => {
  if (ready.value) void reloadCurrentTab(true);
});

async function openCreateBucket() {
  bucketEditorError.value = "";
  editingBucket.value = null;
  profiles.value = await client.storageAdmin.profiles().catch(() => []);
  bucketEditorOpen.value = true;
}

async function openEditBucket(row: DesktopStorageBucket) {
  bucketEditorError.value = "";
  editingBucket.value = row;
  profiles.value = await client.storageAdmin.profiles().catch(() => []);
  bucketEditorOpen.value = true;
}

async function handleCreateBucket(input: DesktopStorageBucketCreate) {
  bucketEditorBusy.value = true;
  bucketEditorError.value = "";
  try {
    await client.storageAdmin.createBucket(input);
    bucketEditorOpen.value = false;
    notify(operationMessage("bucketCreated"));
    await reloadCurrentTab(true);
  } catch (reason) {
    bucketEditorError.value = errorMessage(reason, "创建逻辑桶失败");
  } finally {
    bucketEditorBusy.value = false;
  }
}

async function handleUpdateBucket(id: string, input: DesktopStorageBucketUpdate) {
  bucketEditorBusy.value = true;
  bucketEditorError.value = "";
  try {
    await client.storageAdmin.updateBucket(id, input);
    bucketEditorOpen.value = false;
    notify(operationMessage("bucketUpdated"));
    await reloadCurrentTab(false);
  } catch (reason) {
    bucketEditorError.value = errorMessage(reason, "更新逻辑桶失败");
  } finally {
    bucketEditorBusy.value = false;
  }
}

function openBucketAcl(row: DesktopStorageBucket) {
  aclBucket.value = row;
  aclModalOpen.value = true;
}

async function onBucketAclSaved() {
  aclModalOpen.value = false;
  notify(operationMessage("bucketGrants"));
  await reloadCurrentTab(false);
}

async function openCreateProvider() {
  providerEditorError.value = "";
  editingProvider.value = null;
  if (perms.secretRead) {
    secretRecords.value = await client.storageAdmin.providerSecretRecords().catch(() => []);
  }
  providerEditorOpen.value = true;
}

async function openEditProvider(row: DesktopStorageProvider) {
  providerEditorError.value = "";
  editingProvider.value = row;
  if (perms.secretRead) {
    secretRecords.value = await client.storageAdmin.providerSecretRecords().catch(() => []);
  }
  providerEditorOpen.value = true;
}

async function handleCreateProvider(input: DesktopStorageProviderCreate) {
  providerEditorBusy.value = true;
  providerEditorError.value = "";
  try {
    await client.storageAdmin.createProvider(input);
    providerEditorOpen.value = false;
    notify(operationMessage("providerCreated"));
    await reloadCurrentTab(true);
  } catch (reason) {
    providerEditorError.value = errorMessage(reason, "创建存储供应商失败");
  } finally {
    providerEditorBusy.value = false;
  }
}

async function handleUpdateProvider(id: string, input: DesktopStorageProviderUpdate) {
  providerEditorBusy.value = true;
  providerEditorError.value = "";
  try {
    await client.storageAdmin.updateProvider(id, input);
    providerEditorOpen.value = false;
    notify(operationMessage("providerUpdated"));
    await reloadCurrentTab(false);
  } catch (reason) {
    providerEditorError.value = errorMessage(reason, "更新存储供应商失败");
  } finally {
    providerEditorBusy.value = false;
  }
}

async function handleTestProvider(row: DesktopStorageProvider) {
  testingProviderId.value = row.id;
  try {
    await client.storageAdmin.testProvider(row.id);
    notify(operationMessage("connected", row.name));
  } catch (reason) {
    notify(errorMessage(reason, "连接测试失败"), "error");
  } finally {
    testingProviderId.value = null;
  }
}

async function confirmDelete() {
  const target = deleteTarget.value;
  if (!target || deleteBusy.value) return;
  deleteBusy.value = true;
  try {
    if (target.kind === "bucket") {
      await client.storageAdmin.deleteBucket(target.id, target.version);
      notify(operationMessage("bucketDeleted", target.name));
    } else {
      await client.storageAdmin.deleteProvider(target.id, target.version);
      notify(operationMessage("providerDeleted", target.name));
    }
    deleteTarget.value = null;
    await reloadCurrentTab(false);
  } catch (reason) {
    notify(errorMessage(reason, "删除失败"), "error");
  } finally {
    deleteBusy.value = false;
  }
}

function formatDate(value?: string): string {
  if (!value) return "—";
  return formatDesktopDateTime(value, { includeZoneLabel: false });
}

onMounted(async () => {
  try {
    const context = await client.ready();
    theme.initialize(context);
    await refreshPermissions();
    ready.value = true;
    await reloadCurrentTab(true);
  } catch (reason) {
    notify(errorMessage(reason, "初始化对象存储应用失败"), "error");
  }
});

onBeforeUnmount(() => {
  if (toastTimer !== undefined) window.clearTimeout(toastTimer);
  theme.stop();
});
</script>

<template>
  <main class="os-app" data-testid="object-storage-app">
    <FeedbackToast :notice="toast" @dismiss="toast = undefined" />

    <aside
      v-if="hasAnyTab"
      class="os-nav-rail"
      :class="{ collapsed: navCollapsed }"
      :aria-label="operationMessage('navRailLabel')"
    >
      <nav
        class="os-nav-list"
        role="tablist"
        aria-orientation="vertical"
        :aria-label="operationMessage('tabListLabel')"
        @keydown="navigateTabs"
      >
        <button
          v-for="tab in visibleTabs"
          :id="`os-nav-${tab.id}`"
          :key="tab.id"
          type="button"
          role="tab"
          class="os-nav-item"
          :class="{ active: activeTab === tab.id }"
          :aria-selected="activeTab === tab.id"
          :aria-label="operationMessage(tab.labelKey)"
          :title="navCollapsed ? operationMessage(tab.labelKey) : undefined"
          :tabindex="activeTab === tab.id ? 0 : -1"
          aria-controls="os-tabpanel"
          :data-testid="tab.testId"
          @click="activeTab = tab.id"
        >
          <span class="os-nav-indicator" aria-hidden="true" />
          <component :is="tab.icon" :size="16" aria-hidden="true" />
          <span v-if="!navCollapsed" class="os-nav-label">{{
            operationMessage(tab.labelKey)
          }}</span>
        </button>
      </nav>

      <div class="os-nav-footer">
        <button
          type="button"
          class="os-rail-toggle"
          :aria-label="
            navCollapsed ? operationMessage('expandNavLabel') : operationMessage('collapseNavLabel')
          "
          :title="
            navCollapsed ? operationMessage('expandNavLabel') : operationMessage('collapseNavLabel')
          "
          :aria-expanded="!navCollapsed"
          @click="navCollapsed = !navCollapsed"
        >
          <PanelLeftOpen v-if="navCollapsed" :size="16" aria-hidden="true" />
          <PanelLeftClose v-else :size="16" aria-hidden="true" />
          <span v-if="!navCollapsed">{{ operationMessage("collapseNav") }}</span>
        </button>
      </div>
    </aside>

    <section
      id="os-tabpanel"
      class="os-stage"
      :role="hasAnyTab ? 'tabpanel' : undefined"
      :aria-labelledby="hasAnyTab ? `os-nav-${activeTab}` : undefined"
    >
      <header v-if="hasAnyTab" class="os-stage-header">
        <div class="os-stage-heading">
          <strong class="os-stage-title">{{
            operationMessage(activeTab === "providers" ? "tabProviders" : "tabBuckets")
          }}</strong>
          <span class="os-stage-meta">{{ operationMessage("mountHint") }}</span>
        </div>
      </header>

      <div class="os-body">
        <div v-if="!hasAnyTab && ready" class="os-empty">
          当前账号没有查看对象存储逻辑桶或存储供应商的权限。
        </div>

        <div v-else-if="activeTab === 'buckets' && perms.bucketRead" class="os-grid-shell">
          <BucketGrid>
            <template #toolbar-actions>
              <button
                v-if="perms.bucketCreate"
                type="button"
                class="button primary"
                data-testid="bucket-create"
                @click="openCreateBucket"
              >
                <Plus :size="16" />新建逻辑桶
              </button>
            </template>
            <template #toolbar-tools>
              <form class="os-inline-search" role="search" @submit.prevent="reloadCurrentTab(true)">
                <Search :size="14" aria-hidden="true" />
                <input
                  v-model="bucketSearch"
                  type="search"
                  placeholder="搜索桶名称、代码或用途…"
                  aria-label="搜索逻辑桶"
                  data-testid="bucket-search"
                />
                <button
                  v-if="bucketSearch"
                  type="button"
                  class="table-row-action"
                  aria-label="清空搜索"
                  @click="
                    bucketSearch = '';
                    reloadCurrentTab(true);
                  "
                >
                  <X :size="13" />
                </button>
              </form>
              <button type="button" class="button" @click="reloadCurrentTab(false)">
                <RefreshCw :size="14" />刷新
              </button>
            </template>
            <template #name="{ row }">
              <div class="os-cell-primary">
                <strong>{{ row.name }}</strong>
                <span class="os-cell-sub">{{ row.key }}</span>
              </div>
            </template>
            <template #description="{ row }">
              <span class="os-hint">{{ row.description || "—" }}</span>
            </template>
            <template #profile="{ row }">
              <div class="os-cell-primary">
                <span class="os-mono">{{ row.profileName }}</span>
                <span v-if="row.provider" class="os-cell-sub">{{ row.provider }}</span>
              </div>
            </template>
            <template #maxFile="{ row }">
              <span class="os-num">{{ formatBytes(Number(row.maxFileBytes) || 0) }}</span>
            </template>
            <template #defaultAccess="{ row }">
              <span class="os-pill" :class="{ accent: row.defaultAccess === 'all-users-read' }">
                {{ defaultAccessLabel(row.defaultAccess) }}
              </span>
            </template>
            <template #permissions="{ row }">
              <span class="os-num">{{ row.permissionCount }} 人</span>
            </template>
            <template #backup="{ row }">
              <span
                class="os-pill"
                :class="{ accent: row.allowBackupTarget, muted: !row.allowBackupTarget }"
              >
                {{ row.allowBackupTarget ? "允许" : "关闭" }}
              </span>
            </template>
            <template #enabled="{ row }">
              <EnumTag dictionary="enum.activation-state" :value="row.enabled" />
            </template>
            <template #updatedAt="{ row }">
              <span class="os-num">{{ formatDate(row.updatedAt) }}</span>
            </template>
            <template #actions="{ row }">
              <div class="table-row-actions">
                <button
                  type="button"
                  class="table-row-action"
                  :data-testid="`bucket-acl-${row.key}`"
                  @click="openBucketAcl(row)"
                >
                  <ShieldCheck :size="13" />权限
                </button>
                <button
                  v-if="perms.bucketEdit"
                  type="button"
                  class="table-row-action"
                  @click="openEditBucket(row)"
                >
                  编辑
                </button>
                <button
                  v-if="perms.bucketDelete"
                  type="button"
                  class="table-row-action danger"
                  @click="
                    deleteTarget = {
                      kind: 'bucket',
                      id: row.id,
                      name: row.name,
                      version: row.version,
                    }
                  "
                >
                  删除
                </button>
              </div>
            </template>
          </BucketGrid>
        </div>

        <div v-else-if="activeTab === 'providers' && perms.providerRead" class="os-grid-shell">
          <ProviderGrid>
            <template #toolbar-actions>
              <button
                v-if="perms.providerCreate"
                type="button"
                class="button primary"
                data-testid="provider-create"
                @click="openCreateProvider"
              >
                <Plus :size="16" />新增供应商
              </button>
            </template>
            <template #toolbar-tools>
              <form class="os-inline-search" role="search" @submit.prevent="reloadCurrentTab(true)">
                <Search :size="14" aria-hidden="true" />
                <input
                  v-model="providerSearch"
                  type="search"
                  placeholder="搜索供应商名称、代码或物理桶…"
                  aria-label="搜索存储供应商"
                  data-testid="provider-search"
                />
                <button
                  v-if="providerSearch"
                  type="button"
                  class="table-row-action"
                  aria-label="清空搜索"
                  @click="
                    providerSearch = '';
                    reloadCurrentTab(true);
                  "
                >
                  <X :size="13" />
                </button>
              </form>
              <button type="button" class="button" @click="reloadCurrentTab(false)">
                <RefreshCw :size="14" />刷新
              </button>
            </template>
            <template #name="{ row }">
              <div class="os-cell-primary">
                <strong>{{ row.name }}</strong>
                <span class="os-cell-sub">{{ row.key }}</span>
              </div>
            </template>
            <template #kind="{ row }">
              <EnumTag dictionary="enum.storage-provider-kind" :value="row.kind" />
            </template>
            <template #location="{ row }">
              <span class="os-mono">{{ providerLocationSummary(row) }}</span>
            </template>
            <template #secret="{ row }">
              <span v-if="row.kind === 'local'" class="os-pill muted">本地免凭据</span>
              <span v-else-if="row.secretReference" class="os-mono">{{ row.secretReference }}</span>
              <span v-else class="os-pill muted">未绑定密钥</span>
            </template>
            <template #accessMode="{ row }">
              <EnumTag dictionary="enum.storage-access-mode" :value="row.accessMode" />
            </template>
            <template #enabled="{ row }">
              <EnumTag dictionary="enum.activation-state" :value="row.enabled" />
            </template>
            <template #updatedAt="{ row }">
              <span class="os-num">{{ formatDate(row.updatedAt) }}</span>
            </template>
            <template #actions="{ row }">
              <div class="table-row-actions">
                <button
                  v-if="perms.providerTest"
                  type="button"
                  class="table-row-action"
                  :disabled="testingProviderId === row.id || !row.enabled"
                  @click="handleTestProvider(row)"
                >
                  <TestTube2 :size="13" />{{ testingProviderId === row.id ? "测试中" : "测试" }}
                </button>
                <button
                  v-if="perms.providerEdit"
                  type="button"
                  class="table-row-action"
                  @click="openEditProvider(row)"
                >
                  编辑
                </button>
                <button
                  v-if="perms.providerDelete"
                  type="button"
                  class="table-row-action danger"
                  @click="
                    deleteTarget = {
                      kind: 'provider',
                      id: row.id,
                      name: row.name,
                      version: row.version,
                    }
                  "
                >
                  删除
                </button>
              </div>
            </template>
          </ProviderGrid>
        </div>
      </div>
    </section>

    <BucketEditorModal
      :open="bucketEditorOpen"
      :editing="editingBucket"
      :profiles="profiles"
      :busy="bucketEditorBusy"
      :error="bucketEditorError"
      @cancel="bucketEditorOpen = false"
      @save-create="handleCreateBucket"
      @save-update="handleUpdateBucket"
    />

    <BucketPermissionsModal
      :open="aclModalOpen"
      :bucket="aclBucket"
      :api="client.storageAdmin"
      :can-edit="perms.bucketEdit"
      @cancel="aclModalOpen = false"
      @saved="onBucketAclSaved"
    />

    <ProviderEditorModal
      :open="providerEditorOpen"
      :editing="editingProvider"
      :secret-records="secretRecords"
      :can-read-secrets="perms.secretRead"
      :busy="providerEditorBusy"
      :error="providerEditorError"
      @cancel="providerEditorOpen = false"
      @save-create="handleCreateProvider"
      @save-update="handleUpdateProvider"
    />

    <StorageSettingsModal
      :open="settingsOpen"
      :api="client.storageAdmin"
      :can-view-cache="perms.bucketRead"
      :can-clear-cache="perms.bucketEdit"
      :can-read-policy="perms.fileRead"
      :can-edit-policy="perms.fileEdit"
      @close="settingsOpen = false"
      @notify="notify"
    />

    <FormModal
      class="narrow-modal delete-modal"
      :open="deleteTarget !== null"
      :title="deleteTarget?.kind === 'bucket' ? '删除逻辑桶' : '删除存储供应商'"
      :busy="deleteBusy"
      :show-reset="false"
      :maximizable="false"
      initial-focus="cancel"
      confirm-text="确认删除"
      @cancel="deleteTarget = null"
      @confirm="confirmDelete"
    >
      <p style="margin: 0; font-size: 13px">
        确认删除「<strong>{{ deleteTarget?.name }}</strong
        >」？该操作不可恢复。
      </p>
    </FormModal>
  </main>
</template>
