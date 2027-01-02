<script setup lang="ts">
import { operationMessage, type OperationMessageKey } from "./operationMessages";
import {
  AppSidebarLayout,
  AppSinglePageLayout,
  EmptyState,
  createDesktopClient,
  formatBytes,
  useAppFeedback,
  useAppLoading,
  useMistyBerryDesktop,
  useNavigationHistory,
  type AppNavItem,
  type DesktopStorageBucket,
  type DesktopStorageBucketCreate,
  type DesktopStorageBucketUpdate,
  type DesktopStorageProfile,
  type DesktopStorageProvider,
  type DesktopStorageProviderCreate,
  type DesktopStorageProviderUpdate,
} from "@mistyberry/desktop-sdk";
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import EnumTag from "@mistyberry/desktop-sdk/ui/EnumTag.vue";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { useWindowSettings } from "@mistyberry/desktop-sdk/ui/useWindowSettings";
import { Plus, RefreshCw, Search, X } from "lucide-vue-next";
import { computed, onMounted, reactive, ref } from "vue";
import BucketEditorModal from "./components/BucketEditorModal.vue";
import BucketPermissionsModal from "./components/BucketPermissionsModal.vue";
import ProviderEditorModal from "./components/ProviderEditorModal.vue";
import StorageSettingsModal from "./components/StorageSettingsModal.vue";
import { defaultAccessLabel, providerLocationSummary } from "./format";

type StorageTab = "buckets" | "providers";

const client = createDesktopClient();
const desktop = useMistyBerryDesktop({ client, destroyOnDispose: true });
const feedback = useAppFeedback(client);
const loading = useAppLoading({ delayMs: 100 });

const ready = ref(false);
const activeTab = ref<StorageTab>("buckets");
const navCollapsed = ref(false);
const bucketSearch = ref("");
const providerSearch = ref("");

// Settings modal (cache status + cleanup policy)
const settingsOpen = ref(false);

// Bucket modals
const profiles = ref<DesktopStorageProfile[]>([]);
const bucketEditorOpen = ref(false);
const editingBucket = ref<DesktopStorageBucket | null>(null);
const bucketEditorBusy = ref(false);

const aclModalOpen = ref(false);
const aclBucket = ref<DesktopStorageBucket | null>(null);

const deleteBusy = ref(false);

// Provider modals
const secretRecords = ref<string[]>([]);
const providerEditorOpen = ref(false);
const editingProvider = ref<DesktopStorageProvider | null>(null);
const providerEditorBusy = ref(false);
const testingProviderId = ref<string | null>(null);

const tabHistory = useNavigationHistory<StorageTab>({
  source: () => activeTab.value,
  client,
  enabled: () =>
    ready.value &&
    !settingsOpen.value &&
    !bucketEditorOpen.value &&
    !aclModalOpen.value &&
    !providerEditorOpen.value &&
    !deleteBusy.value,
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

useWindowSettings(client, {
  enabled: () => ready.value && (perms.bucketRead || perms.fileRead),
  open: settingsOpen,
  label: operationMessage("settingsLabel"),
});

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
          try {
            const res = await client.storageAdmin.buckets({
              page: page?.currentPage ?? 1,
              pageSize: page?.pageSize ?? 20,
              search: bucketSearch.value.trim() || undefined,
            });
            return { result: res.items, page: { total: res.total } };
          } catch (reason) {
            await feedback.notifyError(reason, operationMessage("loadFailed"));
            return { result: [], page: { total: 0 } };
          }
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
          try {
            const res = await client.storageAdmin.providers({
              page: page?.currentPage ?? 1,
              pageSize: page?.pageSize ?? 20,
              search: providerSearch.value.trim() || undefined,
            });
            return { result: res.items, page: { total: res.total } };
          } catch (reason) {
            await feedback.notifyError(reason, operationMessage("loadFailed"));
            return { result: [], page: { total: 0 } };
          }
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

const navItems = computed<readonly AppNavItem[]>(() => {
  const items: AppNavItem[] = [];
  if (perms.bucketRead) {
    items.push({
      id: "buckets",
      label: operationMessage("tabBuckets"),
      icon: "lucide:database",
    });
  }
  if (perms.providerRead) {
    items.push({
      id: "providers",
      label: operationMessage("tabProviders"),
      icon: "lucide:cloud-cog",
    });
  }
  return items;
});

function onSelectTab(nextId: string) {
  activeTab.value = nextId === "providers" ? "providers" : "buckets";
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
  await loading.withLoading(async () => {
    if (activeTab.value === "buckets" && perms.bucketRead && bucketGridApi.isMounted) {
      if (reset) await bucketGridApi.reload();
      else await bucketGridApi.query();
    } else if (activeTab.value === "providers" && perms.providerRead && providerGridApi.isMounted) {
      if (reset) await providerGridApi.reload();
      else await providerGridApi.query();
    }
  });
}

async function openCreateBucket() {
  editingBucket.value = null;
  profiles.value = await client.storageAdmin.profiles().catch(() => []);
  bucketEditorOpen.value = true;
}

async function openEditBucket(row: DesktopStorageBucket) {
  editingBucket.value = row;
  profiles.value = await client.storageAdmin.profiles().catch(() => []);
  bucketEditorOpen.value = true;
}

async function handleCreateBucket(input: DesktopStorageBucketCreate) {
  bucketEditorBusy.value = true;
  try {
    await client.storageAdmin.createBucket(input);
    bucketEditorOpen.value = false;
    await feedback.tip.success(operationMessage("bucketCreated"));
    await reloadCurrentTab(true);
  } catch (reason) {
    await feedback.notifyError(reason, operationMessage("bucketCreateFailed"));
  } finally {
    bucketEditorBusy.value = false;
  }
}

async function handleUpdateBucket(id: string, input: DesktopStorageBucketUpdate) {
  bucketEditorBusy.value = true;
  try {
    await client.storageAdmin.updateBucket(id, input);
    bucketEditorOpen.value = false;
    await feedback.tip.success(operationMessage("bucketUpdated"));
    await reloadCurrentTab(false);
  } catch (reason) {
    await feedback.notifyError(reason, operationMessage("bucketUpdateFailed"));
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
  await feedback.tip.success(operationMessage("bucketGrants"));
  await reloadCurrentTab(false);
}

async function onModalError(reason: unknown, fallbackKey: OperationMessageKey) {
  await feedback.notifyError(reason, operationMessage(fallbackKey));
}

async function onSettingsSuccess(message: string) {
  await feedback.tip.success(message);
}

async function openCreateProvider() {
  editingProvider.value = null;
  if (perms.secretRead) {
    secretRecords.value = await client.storageAdmin.providerSecretRecords().catch(() => []);
  }
  providerEditorOpen.value = true;
}

async function openEditProvider(row: DesktopStorageProvider) {
  editingProvider.value = row;
  if (perms.secretRead) {
    secretRecords.value = await client.storageAdmin.providerSecretRecords().catch(() => []);
  }
  providerEditorOpen.value = true;
}

async function handleCreateProvider(input: DesktopStorageProviderCreate) {
  providerEditorBusy.value = true;
  try {
    await client.storageAdmin.createProvider(input);
    providerEditorOpen.value = false;
    await feedback.tip.success(operationMessage("providerCreated"));
    await reloadCurrentTab(true);
  } catch (reason) {
    await feedback.notifyError(reason, operationMessage("providerCreateFailed"));
  } finally {
    providerEditorBusy.value = false;
  }
}

async function handleUpdateProvider(id: string, input: DesktopStorageProviderUpdate) {
  providerEditorBusy.value = true;
  try {
    await client.storageAdmin.updateProvider(id, input);
    providerEditorOpen.value = false;
    await feedback.tip.success(operationMessage("providerUpdated"));
    await reloadCurrentTab(false);
  } catch (reason) {
    await feedback.notifyError(reason, operationMessage("providerUpdateFailed"));
  } finally {
    providerEditorBusy.value = false;
  }
}

async function handleTestProvider(row: DesktopStorageProvider) {
  testingProviderId.value = row.id;
  try {
    await client.storageAdmin.testProvider(row.id);
    await feedback.tip.success(operationMessage("connected", row.name));
  } catch (reason) {
    await feedback.notifyError(reason, operationMessage("providerTestFailed"));
  } finally {
    testingProviderId.value = null;
  }
}

async function promptDelete(target: {
  kind: "bucket" | "provider";
  id: string;
  name: string;
  version: string;
}) {
  if (deleteBusy.value) return;
  const result = await feedback.message.confirm({
    type: "warning",
    title: operationMessage(target.kind === "bucket" ? "deleteBucketTitle" : "deleteProviderTitle"),
    content: operationMessage("deleteConfirmContent", target.name),
    buttons: [
      {
        id: "cancel",
        label: operationMessage("cancelBtn"),
        variant: "secondary",
        autofocus: true,
      },
      {
        id: "delete",
        label: operationMessage("confirmDeleteBtn"),
        variant: "danger",
      },
    ],
  });
  if (result.buttonId !== "delete") return;
  deleteBusy.value = true;
  try {
    if (target.kind === "bucket") {
      await client.storageAdmin.deleteBucket(target.id, target.version);
      await feedback.tip.success(operationMessage("bucketDeleted", target.name));
    } else {
      await client.storageAdmin.deleteProvider(target.id, target.version);
      await feedback.tip.success(operationMessage("providerDeleted", target.name));
    }
    await reloadCurrentTab(false);
  } catch (reason) {
    await feedback.notifyError(reason, operationMessage("deleteFailed"));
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
    await loading.withLoading(async () => {
      await desktop.readyPromise;
      await refreshPermissions();
      ready.value = true;
    });
  } catch (reason) {
    await feedback.notifyError(reason, operationMessage("initFailed"));
  }
});
</script>

<template>
  <AppSidebarLayout
    v-if="ready && hasAnyTab"
    :model-value="activeTab"
    v-model:collapsed="navCollapsed"
    :items="navItems"
    :loading="loading.visible.value"
    :content-padding="false"
    persistence-key="object-storage.sidebar"
    :aria-label="operationMessage('navRailLabel')"
    data-testid="object-storage-app"
    @update:model-value="onSelectTab"
  >
    <template #toolbar>
      <div class="os-stage-heading">
        <strong class="os-stage-title">{{
          operationMessage(activeTab === "providers" ? "tabProviders" : "tabBuckets")
        }}</strong>
        <span class="os-stage-meta">{{ operationMessage("mountHint") }}</span>
      </div>
    </template>

    <div class="os-body">
      <div v-if="activeTab === 'buckets' && perms.bucketRead" class="os-grid-shell">
        <BucketGrid @vue:mounted="reloadCurrentTab(true)">
          <template #toolbar-actions>
            <button
              v-if="perms.bucketCreate"
              type="button"
              class="button primary"
              data-testid="bucket-create"
              @click="openCreateBucket"
            >
              <Plus :size="16" />{{ operationMessage("createBucketBtn") }}
            </button>
          </template>
          <template #toolbar-tools>
            <form class="os-inline-search" role="search" @submit.prevent="reloadCurrentTab(true)">
              <Search :size="14" aria-hidden="true" />
              <input
                v-model="bucketSearch"
                type="search"
                :placeholder="operationMessage('searchBucketsPlaceholder')"
                :aria-label="operationMessage('searchBucketsAria')"
                data-testid="bucket-search"
              />
              <button
                v-if="bucketSearch"
                type="button"
                class="table-row-action"
                :aria-label="operationMessage('clearSearchAria')"
                @click="
                  bucketSearch = '';
                  reloadCurrentTab(true);
                "
              >
                <X :size="14" />
              </button>
            </form>
            <button type="button" class="button" @click="reloadCurrentTab(false)">
              <RefreshCw :size="14" />{{ operationMessage("refreshBtn") }}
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
            <span class="os-num">{{ operationMessage("peopleCount", row.permissionCount) }}</span>
          </template>
          <template #backup="{ row }">
            <span
              class="os-pill"
              :class="{ accent: row.allowBackupTarget, muted: !row.allowBackupTarget }"
            >
              {{ operationMessage(row.allowBackupTarget ? "backupAllowed" : "backupDisabled") }}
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
                {{ operationMessage("actionPermissions") }}
              </button>
              <button
                v-if="perms.bucketEdit"
                type="button"
                class="table-row-action"
                @click="openEditBucket(row)"
              >
                {{ operationMessage("actionEdit") }}
              </button>
              <button
                v-if="perms.bucketDelete"
                type="button"
                class="table-row-action danger"
                :disabled="deleteBusy"
                @click="
                  promptDelete({
                    kind: 'bucket',
                    id: row.id,
                    name: row.name,
                    version: row.version,
                  })
                "
              >
                {{ operationMessage("actionDelete") }}
              </button>
            </div>
          </template>
        </BucketGrid>
      </div>

      <div v-else-if="activeTab === 'providers' && perms.providerRead" class="os-grid-shell">
        <ProviderGrid @vue:mounted="reloadCurrentTab(true)">
          <template #toolbar-actions>
            <button
              v-if="perms.providerCreate"
              type="button"
              class="button primary"
              data-testid="provider-create"
              @click="openCreateProvider"
            >
              <Plus :size="16" />{{ operationMessage("createProviderBtn") }}
            </button>
          </template>
          <template #toolbar-tools>
            <form class="os-inline-search" role="search" @submit.prevent="reloadCurrentTab(true)">
              <Search :size="14" aria-hidden="true" />
              <input
                v-model="providerSearch"
                type="search"
                :placeholder="operationMessage('searchProvidersPlaceholder')"
                :aria-label="operationMessage('searchProvidersAria')"
                data-testid="provider-search"
              />
              <button
                v-if="providerSearch"
                type="button"
                class="table-row-action"
                :aria-label="operationMessage('clearSearchAria')"
                @click="
                  providerSearch = '';
                  reloadCurrentTab(true);
                "
              >
                <X :size="14" />
              </button>
            </form>
            <button type="button" class="button" @click="reloadCurrentTab(false)">
              <RefreshCw :size="14" />{{ operationMessage("refreshBtn") }}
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
            <span v-if="row.kind === 'local'" class="os-pill muted">{{
              operationMessage("localNoCredentials")
            }}</span>
            <span v-else-if="row.secretReference" class="os-mono">{{ row.secretReference }}</span>
            <span v-else class="os-pill muted">{{ operationMessage("unboundSecret") }}</span>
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
                {{
                  operationMessage(testingProviderId === row.id ? "actionTesting" : "actionTest")
                }}
              </button>
              <button
                v-if="perms.providerEdit"
                type="button"
                class="table-row-action"
                @click="openEditProvider(row)"
              >
                {{ operationMessage("actionEdit") }}
              </button>
              <button
                v-if="perms.providerDelete"
                type="button"
                class="table-row-action danger"
                :disabled="deleteBusy"
                @click="
                  promptDelete({
                    kind: 'provider',
                    id: row.id,
                    name: row.name,
                    version: row.version,
                  })
                "
              >
                {{ operationMessage("actionDelete") }}
              </button>
            </div>
          </template>
        </ProviderGrid>
      </div>
    </div>

    <BucketEditorModal
      :open="bucketEditorOpen"
      :editing="editingBucket"
      :profiles="profiles"
      :busy="bucketEditorBusy"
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
      @error="onModalError"
    />

    <ProviderEditorModal
      :open="providerEditorOpen"
      :editing="editingProvider"
      :secret-records="secretRecords"
      :can-read-secrets="perms.secretRead"
      :busy="providerEditorBusy"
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
      @notify-success="onSettingsSuccess"
      @notify-error="onModalError"
    />
  </AppSidebarLayout>

  <AppSinglePageLayout v-else :loading="loading.visible.value" data-testid="object-storage-app">
    <EmptyState
      v-if="ready"
      icon="lucide:database"
      :title="operationMessage('noAccessTitle')"
      :description="operationMessage('noAccessDescription')"
    />
  </AppSinglePageLayout>
</template>
