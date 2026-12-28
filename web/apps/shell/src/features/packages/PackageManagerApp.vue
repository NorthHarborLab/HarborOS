<script setup lang="ts">
import { computed, onMounted, ref, shallowRef, watch } from "vue";
import {
  ArrowDown,
  ArrowUp,
  ChevronLeft,
  ChevronRight,
  LockKeyhole,
  LockKeyholeOpen,
  CheckCircle2,
  Download,
  Globe,
  HardDrive,
  KeyRound,
  Package,
  PackageOpen,
  Play,
  Plus,
  RefreshCw,
  RotateCcw,
  Search,
  ShieldCheck,
  Square,
  Trash2,
  Upload,
  AlertTriangle,
} from "lucide-vue-next";
import type { StorageService } from "@desktop/contracts";
import { formatDesktopDateTime } from "@desktop/ui/dateTime";
import type { AppManifest } from "@desktop/core";
import FormModal from "@desktop/ui/FormModal.vue";
import AppIcon from "@desktop/ui/AppIcon.vue";
import { useAuthStore } from "../auth/store";
import { useDesktopFeedbackStore } from "../feedback/store";
import { useSudoStore } from "../sudo/store";
import {
  fileToBase64,
  packageStoreApi,
  type AppStoreOverviewDto,
  type HpkgPreflightDto,
  type InstalledAppDto,
  type PackageSourceDto,
} from "./api";
import { packageChanges, releaseAction, type CatalogEntry } from "./catalog";
import { useCatalog } from "./useCatalog";
import PackageChanges from "./PackageChanges.vue";
import PackageHistory from "./PackageHistory.vue";
import PackageQueue from "./PackageQueue.vue";
import { validatePackageFile } from "./fileValidation";
import { packageIconUrl } from "./packageIcons";
import CatalogIcon from "./CatalogIcon.vue";
import { catalogLabels } from "./catalogMessages";

const props = defineProps<{
  storage: StorageService;
  apps?: readonly AppManifest[];
  initialIntent?: string;
  initialFilePath?: string;
}>();
const emit = defineEmits<{ dirty: [value: boolean]; catalogChanged: [] }>();

const auth = useAuthStore();
function t(key: keyof (typeof catalogLabels)["zh-CN"]) {
  return catalogLabels[auth.user?.preferredLocale === "en-US" ? "en-US" : "zh-CN"][key];
}

const feedback = useDesktopFeedbackStore();
const sudo = useSudoStore();

type Tab = "installed" | "catalog" | "sources" | "publishers";
type InstalledFilter = "all" | "system" | "extension" | "updatable";
const activeTab = ref<Tab>("installed");
const installedFilter = ref<InstalledFilter>("all");
const loading = ref(false);
const busy = ref(false);
const error = ref("");
const notice = ref("");
const query = ref("");

const overview = shallowRef<AppStoreOverviewDto>({
  installed: [],
  catalog: [],
  publishers: [],
  sources: [],
});
const {
  catalog,
  preferences,
  preferencesReady,
  saving,
  savePreferences,
  orderedSources,
  sourcePosition,
  moveSource,
  locked,
  toggleLock,
  status,
} = useCatalog(overview, () => props.storage, error, t);
const queue = ref<InstanceType<typeof PackageQueue>>();
const reviewing = ref(false);
const selectedAppId = ref<string | null>(null);
const tabRefs = new Map<Tab, HTMLButtonElement>();
function setTabRef(id: Tab, el: unknown): void {
  if (el instanceof HTMLButtonElement) tabRefs.set(id, el);
}
const navItems = computed<Array<{ id: Tab; label: string; count: number; icon: typeof Package }>>(
  () => [
    {
      id: "installed",
      label: t("installed"),
      count: overview.value.installed.length,
      icon: Package,
    },
    { id: "catalog", label: t("catalog"), count: catalog.value.entries.length, icon: Download },
    { id: "sources", label: t("sources"), count: overview.value.sources.length, icon: Globe },
    {
      id: "publishers",
      label: t("publishers"),
      count: overview.value.publishers.length,
      icon: ShieldCheck,
    },
  ],
);
const searchPlaceholder = computed(() => {
  if (activeTab.value === "sources") return t("searchSources");
  if (activeTab.value === "publishers") return t("searchPublishers");
  return t("search");
});
function selectTab(next: Tab): void {
  activeTab.value = next;
  if (selectedAppId.value !== null) selectedAppId.value = null;
}
function handleTabKeydown(event: KeyboardEvent): void {
  const order = navItems.value.map((item) => item.id);
  const currentIdx = order.indexOf(activeTab.value);
  let targetIdx = currentIdx;
  switch (event.key) {
    case "ArrowDown":
      targetIdx = (currentIdx + 1) % order.length;
      break;
    case "ArrowUp":
      targetIdx = (currentIdx - 1 + order.length) % order.length;
      break;
    case "Home":
      targetIdx = 0;
      break;
    case "End":
      targetIdx = order.length - 1;
      break;
    default:
      return;
  }
  event.preventDefault();
  const next = order[targetIdx];
  if (!next) return;
  selectTab(next);
  tabRefs.get(next)?.focus();
}
const selectedInstalled = computed(() =>
  overview.value.installed.find((a) => a.appId === selectedAppId.value),
);
const capabilityDraft = ref<string[]>([]);

// Upload preflight modal
const uploadOpen = ref(false);
const fileInput = ref<HTMLInputElement>();
let uploadSequence = 0;
let pendingFile: File | undefined;
const upload = shallowRef<{
  file: File;
  base64: string;
  result: HpkgPreflightDto;
  expectedUpdatedAtMs: number;
}>();
const preflight = computed(() => upload.value?.result);
const preflightGrants = ref<string[]>([]);
const autoInstallApt = ref(true);
const preflightApp = computed(() =>
  overview.value.installed.find((a) => a.appId === preflight.value?.appId),
);
const uploadDecision = computed(() => {
  const pkg = preflight.value;
  if (!pkg) return null;
  return releaseAction(
    { ...pkg, installedVersion: pkg.installedVersion ?? null },
    preflightApp.value,
    locked(pkg.appId),
    false,
  );
});

// Source modal
const sourceModalOpen = ref(false);
const editingSourceId = ref<string | undefined>();
const sourceDraft = ref({
  name: "",
  kind: "http" as "local" | "http",
  url: "",
  enabled: true,
  indexKeyId: "",
});
const existingPin = computed(
  () => overview.value.sources.find((src) => src.id === editingSourceId.value)?.indexKeyId,
);

// Publisher modal
const publisherModalOpen = ref(false);
const publisherDraft = ref({ name: "", publicKeyPem: "" });

const canManage = computed(
  () => auth.isHighestAdministrator || auth.permissions.includes("desktop.package/manage"),
);

const disabled = computed(
  () => busy.value || loading.value || saving.value || !canManage.value || !preferencesReady.value,
);

function availableUpdateFor(item: InstalledAppDto): CatalogEntry | undefined {
  return catalog.value.updates.get(item.appId);
}

const systemCount = computed(
  () => overview.value.installed.filter((a) => a.isSystemPackage).length,
);
const extensionCount = computed(
  () => overview.value.installed.filter((a) => !a.isSystemPackage).length,
);
const updatableCount = computed(
  () => overview.value.installed.filter((a) => Boolean(availableUpdateFor(a))).length,
);

const filteredInstalled = computed(() => {
  const term = query.value.trim().toLowerCase();
  return overview.value.installed.filter((a) => {
    if (installedFilter.value === "system" && !a.isSystemPackage) return false;
    if (installedFilter.value === "extension" && a.isSystemPackage) return false;
    if (installedFilter.value === "updatable" && !availableUpdateFor(a)) return false;
    if (!term) return true;
    return `${a.name} ${a.appId} ${a.description}`.toLowerCase().includes(term);
  });
});

const selectedUpdate = computed(() =>
  selectedInstalled.value ? availableUpdateFor(selectedInstalled.value) : undefined,
);

const filteredCatalog = computed(() => {
  const term = query.value.trim().toLowerCase();
  if (!term) return catalog.value.entries;
  return catalog.value.entries.filter((p) =>
    `${p.name} ${p.appId} ${p.description} ${p.sourceName}`.toLowerCase().includes(term),
  );
});

const page = ref(1);
const pageSize = 24;
const indexBySource = computed(
  () => new Map(overview.value.sources.map((source) => [source.id, t(status(source))])),
);
const pageCount = computed(() => Math.max(1, Math.ceil(filteredCatalog.value.length / pageSize)));
const visibleCatalog = computed(() =>
  filteredCatalog.value.slice((page.value - 1) * pageSize, page.value * pageSize),
);
watch([query, preferences], () => {
  page.value = 1;
});
watch(pageCount, (count) => {
  page.value = Math.min(page.value, count);
});
const filteredSources = computed(() => {
  const term = query.value.trim().toLowerCase();
  if (!term) return orderedSources.value;
  return orderedSources.value.filter((s) =>
    `${s.name} ${s.kind} ${s.url}`.toLowerCase().includes(term),
  );
});

const filteredPublishers = computed(() => {
  const term = query.value.trim().toLowerCase();
  if (!term) return overview.value.publishers;
  return overview.value.publishers.filter((p) =>
    `${p.name} ${p.keyId}`.toLowerCase().includes(term),
  );
});

watch([uploadOpen, sourceModalOpen, publisherModalOpen, busy, reviewing, saving], (vals) =>
  emit("dirty", vals.some(Boolean)),
);

watch(
  () => props.initialIntent,
  (intent) => {
    if (intent === "sideload-hpkg") {
      uploadOpen.value = true;
    }
  },
  { immediate: true },
);

function selectInstalled(item: InstalledAppDto) {
  selectedAppId.value = item.appId;
  capabilityDraft.value = [...item.grantedCapabilities];
}

async function load() {
  loading.value = true;
  error.value = "";
  try {
    overview.value = await packageStoreApi.overview();
    if (selectedAppId.value) {
      const updated = overview.value.installed.find((a) => a.appId === selectedAppId.value);
      if (updated) capabilityDraft.value = [...updated.grantedCapabilities];
      else selectedAppId.value = null;
    }
    return true;
  } catch (err) {
    error.value = err instanceof Error ? err.message : "无法读取软件中心数据";
    return false;
  } finally {
    loading.value = false;
  }
}

async function ensureSudo(): Promise<boolean> {
  try {
    const next = await sudo.requestElevation({
      appName: t("store"),
      reason: t("sudoReason"),
    });
    return next.elevated;
  } catch (err) {
    if ((err as { code?: string })?.code !== "USER_CANCELLED") {
      error.value = err instanceof Error ? err.message : "Sudo 提权验证未通过";
    }
    return false;
  }
}

async function runAction(
  action: () => Promise<void>,
  successMessage: string,
  refreshCatalog = false,
) {
  if (busy.value) return;
  busy.value = true;
  error.value = "";
  notice.value = "";
  try {
    await action();
    notice.value = successMessage;
    await load();
    if (refreshCatalog) emit("catalogChanged");
  } catch (err) {
    error.value = err instanceof Error ? err.message : "操作失败";
  } finally {
    busy.value = false;
  }
}

function resetUpload(clearInput = true) {
  if (clearInput && fileInput.value) fileInput.value.value = "";
  uploadSequence++;
  pendingFile = undefined;
  upload.value = undefined;
  preflightGrants.value = [];
  autoInstallApt.value = true;
}
function closeUpload() {
  error.value = "";
  resetUpload();
  uploadOpen.value = false;
}

async function onFileSelected(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  resetUpload(false);
  error.value = "";
  if (!file) return;
  const invalid = validatePackageFile(file);
  if (invalid) {
    error.value = invalid;
    return;
  }
  const sequence = uploadSequence;
  pendingFile = file;
  const current = () => uploadOpen.value && sequence === uploadSequence && pendingFile === file;
  try {
    const base64 = await fileToBase64(file);
    if (!current()) return;
    const result = await packageStoreApi.preflight(base64);
    if (!current()) return;
    const app = overview.value.installed.find((item) => item.appId === result.appId);
    preflightGrants.value = packageChanges(result, app).grants;
    upload.value = { file, base64, result, expectedUpdatedAtMs: app?.updatedAtMs ?? 0 };
    pendingFile = undefined;
  } catch (err) {
    if (!current()) return;
    resetUpload();
    error.value = err instanceof Error ? err.message : "软件包预检失败";
  }
}

function toggleGrant(list: string[], cap: string): string[] {
  return list.includes(cap) ? list.filter((c) => c !== cap) : [...list, cap];
}

async function confirmUploadInstall() {
  const candidate = upload.value;
  const action = uploadDecision.value?.action;
  if (disabled.value || !candidate?.result.signatureTrusted || !action) return;
  const input = {
    fileName: candidate.file.name,
    contentBase64: candidate.base64,
    grantedCapabilities: [...preflightGrants.value],
    autoInstallAptDependencies: autoInstallApt.value,
    allowDowngrade: action === "downgrade",
    expectedUpdatedAtMs: candidate.expectedUpdatedAtMs,
  };
  if (
    !(await ensureSudo()) ||
    disabled.value ||
    upload.value !== candidate ||
    uploadDecision.value?.action !== action
  )
    return;
  await runAction(
    async () => {
      await packageStoreApi.installUpload(input);
      closeUpload();
      activeTab.value = "installed";
    },
    "软件包已验签安装并同步到桌面",
    true,
  );
}

function installFromCatalog(pkg: CatalogEntry) {
  if (!disabled.value) queue.value?.review([pkg]);
}

async function refreshAfterInstall(changed: boolean) {
  const loaded = await load();
  if (changed) emit("catalogChanged");
  return loaded;
}

async function toggleEnabled(item: InstalledAppDto) {
  if (!(await ensureSudo())) return;
  const next = !item.enabled;
  await runAction(
    async () => {
      await packageStoreApi.updateApp(item.appId, {
        enabled: next,
        grantedCapabilities: item.grantedCapabilities,
      });
    },
    `${item.name} 已${next ? "启用" : "停用"}`,
    true,
  );
}

async function saveCapabilities(item: InstalledAppDto) {
  if (!(await ensureSudo())) return;
  await runAction(
    async () => {
      await packageStoreApi.updateApp(item.appId, {
        enabled: item.enabled,
        grantedCapabilities: capabilityDraft.value,
      });
    },
    `已更新 ${item.name} 的系统能力授权`,
    false,
  );
}

async function controlRuntime(item: InstalledAppDto, action: "wake" | "stop" | "restart") {
  const label = action === "wake" ? "唤醒" : action === "stop" ? "停止" : "重启";
  await runAction(
    async () => {
      await packageStoreApi.controlRuntime(item.appId, action);
    },
    `${item.name} 后端进程已${label}`,
    false,
  );
}

async function uninstall(item: InstalledAppDto) {
  if (!item.canUninstall) return;
  const ok = await feedback.question(
    `确定卸载「${item.name}」吗？其小组件、文件关联与个人桌面缓存将被一并清理。`,
    "卸载软件包",
    "卸载",
  );
  if (!ok || !(await ensureSudo())) return;
  await runAction(
    async () => {
      await packageStoreApi.uninstall(item.appId);
      selectedAppId.value = null;
    },
    `${item.name} 已卸载`,
    true,
  );
}

async function rollbackFactory(item: InstalledAppDto) {
  const ok = await feedback.question(
    `确定将「${item.name}」回退至系统出厂基线 v${item.factoryVersion} 吗？桌面存储与用户授权将保留。`,
    "回退系统基线版本",
    "回退",
  );
  if (!ok || !(await ensureSudo())) return;
  await runAction(
    async () => {
      await packageStoreApi.rollbackFactory(item.appId);
    },
    `${item.name} 已回退至出厂基线 v${item.factoryVersion}`,
    true,
  );
}

function openNewSource() {
  error.value = "";
  editingSourceId.value = undefined;
  sourceDraft.value = { name: "", kind: "http", url: "", enabled: true, indexKeyId: "" };
  sourceModalOpen.value = true;
}

function openEditSource(src: PackageSourceDto) {
  error.value = "";
  editingSourceId.value = src.id;
  sourceDraft.value = {
    name: src.name,
    kind: src.kind,
    url: src.url,
    enabled: src.enabled,
    indexKeyId: src.indexKeyId ?? "",
  };
  sourceModalOpen.value = true;
}

async function syncSource(id: string, justSaved = false) {
  try {
    await packageStoreApi.refreshSource(id);
  } catch {
    // A failed sync preserves the saved source and its last good snapshot. Reload for retry.
    await load();
    throw new Error(t(justSaved ? "savedSyncFailed" : "syncFailed"));
  }
}

async function submitSource() {
  if (!canManage.value || !(await ensureSudo())) return;
  const draft = { ...sourceDraft.value, indexKeyId: sourceDraft.value.indexKeyId || undefined };
  await runAction(
    async () => {
      const saved = await packageStoreApi.saveSource(draft, editingSourceId.value);
      sourceModalOpen.value = false;
      query.value = "";
      if (saved.enabled) await syncSource(saved.id, true);
    },
    t(draft.enabled ? "synced" : "saved"),
  );
}

async function refreshSource(src: PackageSourceDto) {
  if (!canManage.value || !(await ensureSudo())) return;
  await runAction(() => syncSource(src.id), t("synced"));
}

async function deleteSource(src: PackageSourceDto) {
  if (!(await feedback.question(`确定删除包源「${src.name}」吗？`, "删除软件源", "删除"))) return;
  if (!(await ensureSudo())) return;
  await runAction(
    async () => {
      await packageStoreApi.deleteSource(src.id);
    },
    "软件源已删除",
    false,
  );
}

async function submitPublisher() {
  if (!(await ensureSudo())) return;
  await runAction(
    async () => {
      await packageStoreApi.trustPublisher(publisherDraft.value);
      publisherModalOpen.value = false;
      publisherDraft.value = { name: "", publicKeyPem: "" };
    },
    "已信任发布者公钥",
    false,
  );
}

async function removePublisher(keyId: string, name: string) {
  if (!(await feedback.question(`确定移除发布者「${name}」的信任吗？`, "移除发布者", "移除")))
    return;
  if (!(await ensureSudo())) return;
  await runAction(
    async () => {
      await packageStoreApi.deletePublisher(keyId);
    },
    "已移除发布者公钥",
    false,
  );
}

function formatSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KiB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MiB`;
}

onMounted(() => {
  void load();
});
</script>

<template>
  <main class="store-shell" data-testid="package-manager">
    <aside class="store-sidebar">
      <nav
        class="store-nav-list"
        role="tablist"
        aria-orientation="vertical"
        :aria-label="t('navigation')"
        @keydown="handleTabKeydown"
      >
        <button
          v-for="item in navItems"
          :key="item.id"
          :ref="(el) => setTabRef(item.id, el)"
          :id="`store-tab-${item.id}`"
          :data-testid="`store-tab-${item.id}`"
          type="button"
          role="tab"
          class="store-nav-item"
          :class="{ active: activeTab === item.id }"
          :aria-selected="activeTab === item.id"
          :aria-controls="`store-panel-${item.id}`"
          :tabindex="activeTab === item.id ? 0 : -1"
          @click="selectTab(item.id)"
        >
          <span class="store-nav-indicator" aria-hidden="true" />
          <component :is="item.icon" :size="16" :stroke-width="1.8" aria-hidden="true" />
          <span class="store-nav-label">{{ item.label }}</span>
          <strong class="store-nav-count">{{ item.count }}</strong>
        </button>
      </nav>
    </aside>

    <div class="store-stage">
      <header class="store-toolbar">
        <div class="store-search">
          <Search :size="14" />
          <input v-model="query" :placeholder="searchPlaceholder" :aria-label="searchPlaceholder" />
        </div>
        <div class="store-toolbar-actions">
          <button type="button" class="button" :disabled="loading || busy" @click="load">
            <RefreshCw :size="14" />{{ t("refresh") }}
          </button>
          <button
            v-if="canManage && activeTab === 'sources'"
            type="button"
            class="button primary"
            :disabled="busy"
            @click="openNewSource"
          >
            <Plus :size="14" />{{ t("add") }}
          </button>
          <button
            v-if="canManage && activeTab === 'publishers'"
            type="button"
            class="button primary"
            @click="publisherModalOpen = true"
          >
            <KeyRound :size="14" />信任公钥
          </button>
          <button
            v-if="canManage"
            type="button"
            class="button primary"
            :disabled="disabled"
            @click="
              error = '';
              uploadOpen = true;
            "
          >
            <Upload :size="14" />{{ t("upload") }}
          </button>
        </div>
      </header>

      <p v-if="error && !sourceModalOpen && !uploadOpen" class="store-banner error" role="alert">
        {{ error }}
      </p>
      <p v-else-if="notice" class="store-banner ok" role="status">{{ notice }}</p>
      <p v-if="props.initialFilePath" class="store-banner info">
        来自 Harbor File 的软件包：{{ props.initialFilePath }}（请在本地安装弹窗中选择上传）
      </p>

      <PackageQueue
        ref="queue"
        v-model:busy="busy"
        v-model:reviewing="reviewing"
        :overview="overview"
        :can-manage="canManage && preferencesReady"
        :account-id="auth.user?.id"
        :authorize="ensureSudo"
        :refresh="refreshAfterInstall"
        :t="t"
        :format-size="formatSize"
        :history="catalog.history"
      />
      <section
        v-if="activeTab === 'installed'"
        id="store-panel-installed"
        role="tabpanel"
        aria-labelledby="store-tab-installed"
        class="store-body"
      >
        <div v-if="selectedInstalled" class="store-detail">
          <div class="detail-head">
            <button type="button" class="button" @click="selectedAppId = null">← 返回列表</button>
            <div class="detail-title">
              <AppIcon
                :app-id="selectedInstalled.appId"
                :name="selectedInstalled.icon"
                :src="packageIconUrl(selectedInstalled.appId, selectedInstalled.icon)"
                :size="28"
              />
              <div>
                <strong>{{ selectedInstalled.name }}</strong>
                <small
                  >{{ selectedInstalled.appId }} · v{{ selectedInstalled.activeVersion }}</small
                >
              </div>
            </div>
            <div class="detail-actions">
              <button
                v-if="selectedUpdate && canManage"
                type="button"
                class="button primary"
                :disabled="disabled"
                @click="installFromCatalog(selectedUpdate)"
              >
                <Download :size="14" />更新至 v{{ selectedUpdate.version }}
              </button>
              <button
                v-if="
                  selectedInstalled.isSystemPackage &&
                  selectedInstalled.factoryVersion &&
                  selectedInstalled.activeVersion !== selectedInstalled.factoryVersion &&
                  canManage
                "
                type="button"
                class="button"
                :disabled="disabled || locked(selectedInstalled.appId)"
                @click="rollbackFactory(selectedInstalled)"
              >
                <RotateCcw :size="14" />回退基线 (v{{ selectedInstalled.factoryVersion }})
              </button>
              <button
                type="button"
                class="button"
                :disabled="busy"
                @click="toggleEnabled(selectedInstalled)"
              >
                {{ selectedInstalled.enabled ? "停用" : "启用" }}
              </button>
              <button
                v-if="selectedInstalled.canUninstall"
                type="button"
                class="button danger"
                :disabled="busy"
                @click="uninstall(selectedInstalled)"
              >
                <Trash2 :size="14" />卸载
              </button>
              <span v-else class="pill system protected-tag">系统基础软件（不可卸载）</span>
            </div>
          </div>
          <p class="detail-desc">{{ selectedInstalled.description }}</p>

          <div class="release-actions">
            <button
              v-if="canManage"
              type="button"
              class="button"
              :title="t('lockHelp')"
              :disabled="disabled"
              @click="toggleLock(selectedInstalled.appId)"
            >
              <LockKeyholeOpen v-if="locked(selectedInstalled.appId)" :size="14" />
              <LockKeyhole v-else :size="14" />
              {{ t(locked(selectedInstalled.appId) ? "unlock" : "lock") }}
            </button>
            <span v-if="selectedUpdate">
              {{ t("recommended") }} · {{ selectedUpdate.sourceName }} ·
              {{
                selectedUpdate.priority
                  ? t("priority") + " " + selectedUpdate.priority
                  : t("highest")
              }}
              · {{ t(preferences.includeTesting ? "testing" : "stable") }}
            </span>
          </div>
          <PackageHistory
            :releases="catalog.history(selectedInstalled.appId)"
            :t="t"
            :disabled="disabled"
            @review="installFromCatalog"
          />
          <div class="detail-grid">
            <section class="panel">
              <h3>运行状态</h3>
              <dl class="kv">
                <dt>类型</dt>
                <dd>
                  {{
                    selectedInstalled.isSystemPackage
                      ? selectedInstalled.hasBackend
                        ? "系统基础软件 (含后端)"
                        : "系统基础软件 (T0)"
                      : selectedInstalled.hasBackend
                        ? "扩展全栈软件 (前后端)"
                        : "扩展纯前端沙箱"
                  }}
                </dd>
                <dt>状态</dt>
                <dd>
                  {{ selectedInstalled.runtimeState
                  }}<template v-if="selectedInstalled.pid">
                    (PID {{ selectedInstalled.pid }})</template
                  >
                </dd>
                <template v-if="selectedInstalled.factoryVersion">
                  <dt>出厂基线</dt>
                  <dd>v{{ selectedInstalled.factoryVersion }}</dd>
                </template>
                <dt>发布者</dt>
                <dd>
                  {{ selectedInstalled.publisherName }} ({{ selectedInstalled.publisherKeyId }})
                </dd>
                <template v-if="selectedInstalled.hasBackend">
                  <dt>休眠超时</dt>
                  <dd>{{ selectedInstalled.idleTimeoutSeconds }} 秒</dd>
                </template>
              </dl>
              <div v-if="selectedInstalled.hasBackend" class="runtime-buttons">
                <button
                  type="button"
                  class="button"
                  :disabled="busy"
                  @click="controlRuntime(selectedInstalled, 'wake')"
                >
                  <Play :size="14" />唤醒
                </button>
                <button
                  type="button"
                  class="button"
                  :disabled="busy"
                  @click="controlRuntime(selectedInstalled, 'restart')"
                >
                  <RotateCcw :size="14" />重启
                </button>
                <button
                  type="button"
                  class="button"
                  :disabled="busy"
                  @click="controlRuntime(selectedInstalled, 'stop')"
                >
                  <Square :size="14" />停止
                </button>
              </div>
            </section>

            <section class="panel">
              <h3>系统 SDK 能力授权</h3>
              <div v-if="!selectedInstalled.requestedCapabilities.length" class="muted">
                未申请系统敏感能力
              </div>
              <label
                v-for="cap in selectedInstalled.requestedCapabilities"
                :key="cap"
                class="cap-row"
              >
                <input
                  type="checkbox"
                  :checked="capabilityDraft.includes(cap)"
                  @change="capabilityDraft = toggleGrant(capabilityDraft, cap)"
                />
                <span>{{ cap }}</span>
              </label>
              <button
                v-if="selectedInstalled.requestedCapabilities.length && canManage"
                type="button"
                class="button primary"
                :disabled="busy"
                @click="saveCapabilities(selectedInstalled)"
              >
                保存能力开关
              </button>
            </section>

            <section class="panel panel-wide">
              <h3>宿主机 APT 依赖</h3>
              <div v-if="!selectedInstalled.aptDependencies.length" class="muted">
                无外部 APT 系统包依赖
              </div>
              <table v-else class="mini-table">
                <thead>
                  <tr>
                    <th>软件包</th>
                    <th>最低版本</th>
                    <th>当前版本</th>
                    <th>状态</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="dep in selectedInstalled.aptDependencies" :key="dep.package">
                    <td>{{ dep.package }}</td>
                    <td>{{ dep.minVersion || "任意" }}</td>
                    <td>{{ dep.installedVersion || "未安装" }}</td>
                    <td :class="dep.satisfied ? 'ok-text' : 'warn-text'">
                      {{ dep.satisfied ? "已满足" : "缺失/过旧" }}
                    </td>
                  </tr>
                </tbody>
              </table>
            </section>

            <section
              v-if="selectedInstalled.widgets.length || selectedInstalled.fileHandlers.length"
              class="panel panel-wide"
            >
              <h3>桌面扩展注册</h3>
              <p v-if="selectedInstalled.widgets.length" class="muted">
                小组件：{{ selectedInstalled.widgets.map((w) => w.name).join("、") }}
              </p>
              <p v-if="selectedInstalled.fileHandlers.length" class="muted">
                文件关联：{{ selectedInstalled.fileHandlers.map((h) => h.name).join("、") }}
              </p>
            </section>
          </div>
        </div>

        <template v-else>
          <div class="filter-pills" role="group" aria-label="筛选已安装软件">
            <button
              type="button"
              class="filter-pill"
              :aria-pressed="installedFilter === 'all'"
              @click="installedFilter = 'all'"
            >
              全部 ({{ overview.installed.length }})
            </button>
            <button
              type="button"
              class="filter-pill"
              :aria-pressed="installedFilter === 'system'"
              @click="installedFilter = 'system'"
            >
              基础软件 ({{ systemCount }})
            </button>
            <button
              type="button"
              class="filter-pill"
              :aria-pressed="installedFilter === 'extension'"
              @click="installedFilter = 'extension'"
            >
              扩展软件 ({{ extensionCount }})
            </button>
            <button
              v-if="updatableCount > 0"
              type="button"
              class="filter-pill update"
              :aria-pressed="installedFilter === 'updatable'"
              @click="installedFilter = 'updatable'"
            >
              可更新 ({{ updatableCount }})
            </button>
            <button
              v-if="canManage && updatableCount"
              type="button"
              class="button primary"
              :disabled="disabled"
              @click="queue?.review(Array.from(catalog.updates.values()))"
            >
              <Download :size="14" /> {{ t("updateAll") }} ({{ updatableCount }})
            </button>
          </div>

          <div v-if="!filteredInstalled.length" class="store-empty">
            <PackageOpen :size="38" />
            <strong>当前筛选下暂无软件包</strong>
            <span>可切换筛选条件，或前往「软件仓库」安装与更新 .hpkg 软件包。</span>
          </div>

          <div v-else class="card-grid">
            <article
              v-for="item in filteredInstalled"
              :key="item.appId"
              class="pkg-card"
              tabindex="0"
              role="button"
              @keydown.enter="selectInstalled(item)"
              @keydown.space.prevent="selectInstalled(item)"
              @click="selectInstalled(item)"
            >
              <div class="pkg-card-head">
                <AppIcon
                  :app-id="item.appId"
                  :name="item.icon"
                  :src="packageIconUrl(item.appId, item.icon)"
                  :size="30"
                />
                <div class="pkg-card-title">
                  <strong>{{ item.name }}</strong>
                  <small>{{ item.appId }} · v{{ item.activeVersion }}</small>
                </div>
                <div class="head-pills">
                  <span v-if="item.isSystemPackage" class="pill system">基础</span>
                  <span v-if="locked(item.appId)" class="pill muted">{{ t("locked") }}</span>
                  <span v-if="availableUpdateFor(item)" class="pill update">
                    可更新 v{{ availableUpdateFor(item)!.version }}
                  </span>
                  <span class="pill" :class="item.enabled ? 'ok' : 'muted'">{{
                    item.enabled ? "已启用" : "已停用"
                  }}</span>
                </div>
              </div>
              <p>{{ item.description }}</p>
              <footer>
                <span>{{
                  item.hasBackend
                    ? `后端: ${item.runtimeState}`
                    : item.isSystemPackage
                      ? "系统基础包 · 不可卸载"
                      : "纯前端"
                }}</span>
                <span>{{ item.widgets.length }} 小组件 · {{ item.fileHandlers.length }} 关联</span>
              </footer>
            </article>
          </div>
        </template>
      </section>

      <section
        v-else-if="activeTab === 'catalog'"
        id="store-panel-catalog"
        role="tabpanel"
        aria-labelledby="store-tab-catalog"
        class="store-body"
      >
        <div class="catalog-controls">
          <div role="group" class="channel" :aria-label="t('channel')">
            <button
              v-for="test in [false, true]"
              :key="String(test)"
              type="button"
              class="filter-pill"
              :disabled="disabled"
              :aria-pressed="preferences.includeTesting === test"
              @click="savePreferences({ includeTesting: test })"
            >
              {{ t(test ? "testing" : "stable") }}
            </button>
          </div>
          <nav v-if="pageCount > 1" class="pager" :aria-label="t('page')">
            <button
              class="button"
              type="button"
              :aria-label="t('prev')"
              :disabled="page <= 1"
              @click="page--"
            >
              <ChevronLeft :size="14" />
            </button>
            <span aria-live="polite">{{ page }} / {{ pageCount }}</span>
            <button
              class="button"
              type="button"
              :aria-label="t('next')"
              :disabled="page >= pageCount"
              @click="page++"
            >
              <ChevronRight :size="14" />
            </button>
          </nav>
        </div>
        <div v-if="!filteredCatalog.length" class="store-empty">
          <PackageOpen :size="38" />
          <strong>{{ query.trim() ? t("noMatch") : t("empty") }}</strong>
          <span v-if="!query.trim()">{{ t("emptyHelp") }}</span>
        </div>
        <div v-else class="card-grid">
          <article
            v-for="pkg in visibleCatalog"
            :key="`${pkg.sourceId}:${pkg.appId}:${pkg.publisherKeyId}`"
            class="pkg-card"
          >
            <div class="pkg-card-head">
              <CatalogIcon :pkg="pkg" />
              <div class="pkg-card-title">
                <strong>{{ pkg.name }}</strong>
                <small>{{ pkg.appId }} · v{{ pkg.version }} · {{ pkg.sourceName }}</small>
              </div>
              <div class="head-pills">
                <span v-if="pkg.isSystemPackage" class="pill system">{{ t("system") }}</span>
                <span v-if="!pkg.signatureTrusted" class="pill warn">{{ t("untrusted") }}</span>
                <span v-else-if="pkg.signatureVerified" class="pill ok">{{ t("verified") }}</span>
                <span v-else class="pill muted" :title="t('trustedHint')">{{ t("trusted") }}</span>
              </div>
            </div>
            <p>{{ pkg.description }}</p>
            <details class="package-location">
              <summary>{{ t("download") }}</summary>
              <code dir="ltr">{{ pkg.downloadUrl || pkg.packageFileName }}</code>
              <span>{{ t("publisher") }} · {{ pkg.publisherKeyId }}</span>
              <div v-if="indexBySource.has(pkg.sourceId)">
                {{ indexBySource.get(pkg.sourceId) }}
              </div>
              <div v-if="catalog.updates.get(pkg.appId) === pkg">
                {{ t("recommended") }} ·
                {{ pkg.priority ? t("priority") + " " + pkg.priority : t("highest") }}
              </div>
            </details>
            <footer>
              <span>
                {{ formatSize(pkg.sizeBytes) }}
                <template v-if="pkg.action === 'update'">
                  · v{{ pkg.installedVersion }} → v{{ pkg.version }}
                </template>
              </span>
              <span v-if="pkg.blocked" class="pill warn">{{ t(pkg.blocked) }}</span>
              <span v-else-if="!pkg.action" class="pill muted"
                >{{ t("installed") }} v{{ pkg.installedVersion }}</span
              >
              <button
                v-else
                type="button"
                class="button primary"
                :disabled="disabled || !pkg.signatureTrusted"
                @click="installFromCatalog(pkg)"
              >
                <Download :size="14" />{{ t(pkg.action) }}
              </button>
            </footer>
          </article>
        </div>
      </section>

      <section
        v-else-if="activeTab === 'sources'"
        id="store-panel-sources"
        role="tabpanel"
        aria-labelledby="store-tab-sources"
        class="store-body"
      >
        <div class="catalog-controls">
          <span class="source-hint">{{ t("orderHint") }}</span>
          <button
            v-if="preferences.sourceOrder.length"
            type="button"
            class="button"
            :disabled="disabled"
            @click="savePreferences({ sourceOrder: [] })"
          >
            {{ t("resetOrder") }}
          </button>
        </div>
        <table class="mini-table source-table">
          <thead>
            <tr>
              <th>{{ t("priority") }}</th>
              <th>{{ t("name") }}</th>
              <th>{{ t("kind") }}</th>
              <th>{{ t("address") }}</th>
              <th>{{ t("count") }}</th>
              <th>{{ t("status") }}</th>
              <th>{{ t("actions") }}</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="src in filteredSources" :key="src.id">
              <td>
                <div class="order">
                  <span>{{ preferences.sourceOrder.indexOf(src.id) + 1 || "—" }}</span>
                  <button
                    type="button"
                    class="button"
                    :disabled="disabled || sourcePosition(src.id) <= 0"
                    :aria-label="t('higher') + ' ' + src.name"
                    @click="moveSource(src.id, -1)"
                  >
                    <ArrowUp :size="14" />
                  </button>
                  <button
                    type="button"
                    class="button"
                    :disabled="disabled || sourcePosition(src.id) >= orderedSources.length - 1"
                    :aria-label="t('lower') + ' ' + src.name"
                    @click="moveSource(src.id, 1)"
                  >
                    <ArrowDown :size="14" />
                  </button>
                </div>
              </td>
              <td>
                <strong>{{ src.name }}</strong>
                <span v-if="src.isBuiltin" class="pill muted">{{ t("builtin") }}</span>
              </td>
              <td>
                <HardDrive v-if="src.kind === 'local'" :size="14" /><Globe v-else :size="14" />
                {{ src.kind === "http" ? t("remote") : t("local") }}
              </td>
              <td class="mono">{{ src.url }}</td>
              <td>{{ src.packageCount }}</td>
              <td>
                <span v-if="!src.enabled">{{ t("disabled") }}</span>
                <span v-else-if="src.lastError" class="sync-warning">
                  {{ t(src.lastSyncedAtMs ? "stale" : "syncError") }}
                </span>
                <span v-else>{{ t("enabled") }}</span>
                <div
                  v-if="!src.isBuiltin"
                  class="index-status"
                  :class="status(src) === 'signedIndex' ? 'ok-text' : 'sync-warning'"
                >
                  {{ t(status(src)) }}
                  <small v-if="src.indexExpiresAtMs"
                    >{{ t("expires") }} {{ formatDesktopDateTime(src.indexExpiresAtMs) }}</small
                  >
                </div>
              </td>
              <td class="table-row-actions">
                <button
                  v-if="canManage && src.enabled"
                  type="button"
                  class="table-row-action"
                  :disabled="busy"
                  @click="refreshSource(src)"
                >
                  {{ t(src.lastError ? "retry" : "sync") }}
                </button>
                <button
                  v-if="!src.isBuiltin && canManage"
                  type="button"
                  class="table-row-action"
                  :disabled="busy"
                  @click="openEditSource(src)"
                >
                  {{ t("edit") }}
                </button>
                <button
                  v-if="!src.isBuiltin && canManage"
                  type="button"
                  class="table-row-action danger"
                  :disabled="busy"
                  @click="deleteSource(src)"
                >
                  {{ t("remove") }}
                </button>
              </td>
            </tr>
          </tbody>
        </table>
      </section>

      <section
        v-else
        id="store-panel-publishers"
        role="tabpanel"
        aria-labelledby="store-tab-publishers"
        class="store-body"
      >
        <table class="mini-table">
          <thead>
            <tr>
              <th>发布者</th>
              <th>公钥指纹</th>
              <th>类型</th>
              <th>操作</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="pub in filteredPublishers" :key="pub.keyId">
              <td>
                <strong>{{ pub.name }}</strong>
              </td>
              <td class="mono">{{ pub.keyId }}</td>
              <td>{{ pub.isBuiltin ? "内置" : "自定义" }}</td>
              <td class="table-row-actions">
                <button
                  v-if="!pub.isBuiltin && canManage"
                  type="button"
                  class="table-row-action danger"
                  :disabled="busy"
                  @click="removePublisher(pub.keyId, pub.name)"
                >
                  移除
                </button>
              </td>
            </tr>
          </tbody>
        </table>
      </section>
    </div>

    <FormModal
      :open="uploadOpen"
      title="安装本地 .hpkg 软件包"
      :busy="busy"
      :confirm-disabled="disabled || !preflight?.signatureTrusted || !uploadDecision?.action"
      :confirm-text="t(uploadDecision?.action === 'downgrade' ? 'approveDowngrade' : 'approve')"
      :draft-error="uploadOpen ? error : undefined"
      @cancel="closeUpload"
      @reset="resetUpload"
      @confirm="confirmUploadInstall"
    >
      <div class="modal-stack">
        <label class="file-picker">
          <span>选择已签名的 .hpkg 文件</span>
          <input
            ref="fileInput"
            type="file"
            accept=".hpkg"
            :disabled="busy"
            @change="onFileSelected"
          />
        </label>
        <div v-if="preflight" class="preflight-box">
          <div class="preflight-head">
            <CheckCircle2 v-if="preflight.signatureTrusted" :size="16" class="ok-text" />
            <AlertTriangle v-else :size="16" class="warn-text" />
            <strong>
              {{ preflight.name }} ({{ preflight.appId }}
              <template
                v-if="
                  preflight.installedVersion && preflight.installedVersion !== preflight.version
                "
              >
                v{{ preflight.installedVersion }} → v{{ preflight.version }}
              </template>
              <template v-else>v{{ preflight.version }}</template
              >)
            </strong>
            <span v-if="preflight.isSystemPackage" class="pill system">基础软件</span>
            <span class="pill" :class="preflight.signatureTrusted ? 'ok' : 'warn'">
              {{ preflight.signatureTrusted ? "签名可信" : "未知发布者" }}
            </span>
          </div>
          <p class="muted">{{ preflight.description }}</p>
          <span v-if="uploadDecision?.blocked" class="sync-warning">{{
            t(uploadDecision.blocked)
          }}</span>
          <span v-if="uploadDecision?.action === 'downgrade'" class="sync-warning">{{
            t("downgradeWarning")
          }}</span>
          <PackageChanges v-model="preflightGrants" :pkg="preflight" :app="preflightApp" :t="t" />
          <div v-if="preflight.aptDependencies.length">
            <strong>APT 系统依赖检查</strong>
            <label class="cap-row">
              <input v-model="autoInstallApt" type="checkbox" />
              <span>缺失或版本偏低时自动执行 apt-get 安装升级</span>
            </label>
            <ul class="apt-list">
              <li v-for="dep in preflight.aptDependencies" :key="dep.package">
                <span>{{ dep.package }} {{ dep.minVersion ? `>= ${dep.minVersion}` : "" }}</span>
                <span :class="dep.satisfied ? 'ok-text' : 'warn-text'">
                  {{ dep.satisfied ? `已满足 (${dep.installedVersion})` : "待安装" }}
                </span>
              </li>
            </ul>
          </div>
        </div>
      </div>
    </FormModal>

    <FormModal
      :open="sourceModalOpen"
      :title="t(editingSourceId ? 'editSource' : 'add')"
      :busy="busy"
      :busy-text="t('working')"
      :draft-error="sourceModalOpen ? error : undefined"
      :show-reset="false"
      :maximizable="false"
      :confirm-disabled="!sourceDraft.name || !sourceDraft.url"
      :confirm-text="t(sourceDraft.enabled ? 'saveSync' : 'save')"
      @cancel="sourceModalOpen = false"
      @confirm="submitSource"
    >
      <div class="modal-stack">
        <label class="field">
          <span>{{ t("name") }}</span>
          <input v-model.trim="sourceDraft.name" maxlength="128" required />
        </label>
        <label class="field">
          <span>{{ t("kind") }}</span>
          <select v-model="sourceDraft.kind" @change="sourceDraft.url = ''">
            <option value="http">{{ t("remote") }}</option>
            <option value="local">{{ t("local") }}</option>
          </select>
        </label>
        <label class="field">
          <span>{{ t("address") }}</span>
          <input
            v-model.trim="sourceDraft.url"
            :type="sourceDraft.kind === 'http' ? 'url' : 'text'"
            :placeholder="
              sourceDraft.kind === 'http'
                ? 'https://repo.example.org/index.json'
                : '/srv/harbor/packages'
            "
            maxlength="2048"
            spellcheck="false"
            required
          />
          <small class="source-hint">{{
            t(sourceDraft.kind === "http" ? "remoteHint" : "localHint")
          }}</small>
        </label>
        <label class="field">
          <span>{{ t("indexKey") }}</span>
          <select v-model="sourceDraft.indexKeyId" :aria-label="t('indexKey')">
            <option v-if="!existingPin" value="">{{ t("optionalKey") }}</option>
            <option
              v-if="existingPin && !overview.publishers.some((pub) => pub.keyId === existingPin)"
              :value="existingPin"
              disabled
            >
              {{ t("missingKey") }} · {{ existingPin }}
            </option>
            <option v-for="pub in overview.publishers" :key="pub.keyId" :value="pub.keyId">
              {{ pub.name }} · {{ pub.keyId }}
            </option>
          </select>
          <small class="source-hint"
            >{{ t("keyHint") }} {{ existingPin ? t("removePin") : "" }}</small
          >
        </label>
        <label class="cap-row">
          <input v-model="sourceDraft.enabled" type="checkbox" />
          <span>{{ t("enable") }}</span>
        </label>
      </div>
    </FormModal>

    <FormModal
      :open="publisherModalOpen"
      title="添加受信任发布者公钥"
      :busy="busy"
      :maximizable="false"
      confirm-text="信任公钥"
      @cancel="publisherModalOpen = false"
      @reset="publisherDraft = { name: '', publicKeyPem: '' }"
      @confirm="submitPublisher"
    >
      <div class="modal-stack">
        <label class="field"
          ><span>发布者名称</span><input v-model="publisherDraft.name" required
        /></label>
        <label class="field">
          <span>ECDSA P-256 公钥 PEM</span>
          <textarea
            v-model="publisherDraft.publicKeyPem"
            rows="6"
            placeholder="-----BEGIN PUBLIC KEY-----"
            required
          />
        </label>
      </div>
    </FormModal>
  </main>
</template>

<style scoped>
.store-shell {
  display: grid;
  grid-template-columns: 196px minmax(0, 1fr);
  height: 100%;
  min-height: 0;
  background: var(--bg);
  color: var(--text);
  font-size: 13px;
}
.store-sidebar {
  display: flex;
  flex-direction: column;
  min-height: 0;
  padding: 10px 8px;
  border-right: 1px solid var(--border);
  background: var(--surface-muted);
  overflow-y: auto;
}
.store-nav-list {
  display: flex;
  flex-direction: column;
  gap: 4px;
}
.store-nav-item {
  position: relative;
  display: flex;
  align-items: center;
  gap: 10px;
  width: 100%;
  min-height: 38px;
  padding: 0 10px 0 12px;
  border: 1px solid transparent;
  border-radius: 6px;
  background: transparent;
  color: var(--text-muted);
  font-size: 13px;
  text-align: left;
  cursor: pointer;
  transition:
    background-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease),
    border-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease),
    color var(--motion-fast, 120ms) var(--motion-ease-standard, ease);
}
.store-nav-item > svg {
  flex: none;
}
.store-nav-item:hover {
  background: var(--control-hover);
  color: var(--text-strong);
}
.store-nav-item.active {
  background: var(--accent-soft);
  border-color: var(--accent-border);
  color: var(--accent-text);
  font-weight: 600;
}
.store-nav-item:focus-visible {
  outline: none;
  box-shadow: 0 0 0 2px var(--focus-ring);
}
.store-nav-indicator {
  position: absolute;
  left: 2px;
  top: 9px;
  width: 3px;
  height: 18px;
  border-radius: 999px;
  background: var(--accent);
  transform: scaleY(0);
  transition: transform var(--motion-normal, 160ms) var(--motion-ease-standard, ease);
}
.store-nav-item.active .store-nav-indicator {
  transform: scaleY(1);
}
.store-nav-label {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.store-nav-count {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 20px;
  height: 18px;
  padding: 0 6px;
  border-radius: 999px;
  background: var(--surface-subtle);
  color: var(--text-muted);
  font-size: 11px;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
}
.store-nav-item.active .store-nav-count {
  background: color-mix(in srgb, var(--accent) 20%, var(--surface));
  color: var(--accent-text);
}
.store-stage {
  display: flex;
  flex-direction: column;
  min-width: 0;
  min-height: 0;
  overflow: hidden;
  background: var(--surface);
}
.store-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 10px 12px;
  padding: 10px 16px;
  border-bottom: 1px solid var(--border);
  background: var(--surface-muted);
}
.store-search {
  display: flex;
  align-items: center;
  gap: 8px;
  flex: 1 1 220px;
  min-width: 180px;
  max-width: 340px;
  height: 32px;
  padding: 0 10px;
  border: 1px solid var(--border-strong);
  border-radius: 6px;
  background: var(--control);
}
.store-search:focus-within {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}
.store-search input {
  width: 100%;
  border: 0;
  outline: none;
  background: transparent;
  color: inherit;
}
.store-toolbar-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}
@media (max-width: 680px) {
  .store-shell {
    grid-template-columns: 1fr;
    grid-template-rows: auto minmax(0, 1fr);
  }
  .store-sidebar {
    border-right: 0;
    border-bottom: 1px solid var(--border);
    overflow-x: auto;
  }
  .store-nav-list {
    flex-direction: row;
  }
  .store-nav-item {
    width: auto;
    flex: none;
  }
  .store-nav-indicator {
    display: none;
  }
}
.store-banner {
  margin: 10px 16px 0;
  padding: 8px 12px;
  border-radius: 6px;
  font-size: 12px;
}
.store-banner.error {
  background: color-mix(in srgb, var(--danger, #c42b1c) 14%, transparent);
  color: var(--danger, #c42b1c);
}
.store-banner.ok {
  background: var(--success-soft);
  color: var(--success);
}
.store-banner.info {
  background: color-mix(in srgb, var(--accent) 12%, transparent);
  color: var(--accent);
}
.catalog-controls,
.channel,
.pager,
.order,
.release-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}
.catalog-controls,
.release-actions {
  flex-wrap: wrap;
  margin-bottom: 12px;
  color: var(--text-muted);
  font-size: 12px;
}
.catalog-controls {
  justify-content: space-between;
}
.catalog-controls .source-hint {
  flex: 1 1 320px;
}
.pager,
.order {
  font-variant-numeric: tabular-nums;
}
.pager .button,
.order .button {
  min-width: 28px;
  padding: 4px;
}
.order {
  gap: 4px;
}
.index-status {
  display: grid;
  gap: 4px;
  min-width: 86px;
  font-size: 12px;
}
.index-status.ok-text {
  color: var(--success);
}
.index-status small {
  color: var(--text-muted);
}
.store-detail .versions {
  margin-bottom: 14px;
}
.store-body {
  flex: 1;
  overflow: auto;
  padding: 16px;
}
.card-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(min(276px, 100%), 1fr));
  gap: 12px;
}
.pkg-card {
  display: flex;
  flex-direction: column;
  gap: 10px;
  padding: 14px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface);
  cursor: pointer;
}
#store-panel-catalog .pkg-card {
  cursor: default;
  overflow-wrap: anywhere;
}
.package-location {
  font-size: 12px;
}
.package-location summary {
  width: fit-content;
  color: var(--accent-text);
  cursor: pointer;
}
.package-location summary:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
  border-radius: 2px;
}
.package-location code {
  display: block;
  padding: 6px 8px;
  margin-top: 6px;
  background: var(--surface-muted);
  border-radius: 4px;
  font-family: var(--font-mono);
  user-select: text;
}
.source-hint {
  color: var(--text-muted);
  line-height: 1.5;
}
.source-table .mono {
  overflow-wrap: anywhere;
  min-width: 120px;
  user-select: text;
}
.sync-warning {
  color: var(--warning);
}
.pkg-card:hover {
  border-color: var(--accent);
}
.pkg-card-head {
  display: flex;
  align-items: center;
  gap: 10px;
}
.pkg-card-head small {
  display: block;
  color: var(--text-muted);
}
.pkg-card-head .pill {
  margin-left: 0;
}
.pkg-card-title {
  min-width: 0;
  flex: 1;
}
.head-pills {
  display: inline-flex;
  flex-wrap: wrap;
  justify-content: flex-end;
  gap: 4px;
}
.filter-pills {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  margin-bottom: 12px;
}
.filter-pill {
  padding: 5px 12px;
  border: 1px solid var(--border);
  border-radius: 999px;
  background: var(--surface);
  color: var(--text-muted);
  font-size: 12px;
  cursor: pointer;
}
.filter-pill[aria-pressed="true"] {
  border-color: var(--accent);
  background: color-mix(in srgb, var(--accent) 12%, transparent);
  color: var(--accent);
  font-weight: 600;
}
.filter-pill.update[aria-pressed="true"] {
  border-color: #0067c0;
  color: #0067c0;
}
.pill.system {
  background: color-mix(in srgb, var(--accent) 14%, transparent);
  color: var(--accent);
}
.pill.update {
  background: color-mix(in srgb, #0078d4 16%, transparent);
  color: #0067c0;
  font-weight: 600;
}
.protected-tag {
  display: inline-flex;
  align-items: center;
  padding: 0 10px;
}
.pkg-card p {
  margin: 0;
  color: var(--text-muted);
  line-height: 1.45;
  flex: 1;
}
.pkg-card footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  flex-wrap: wrap;
  font-size: 12px;
  color: var(--text-muted);
}
.pill {
  padding: 2px 8px;
  border-radius: 999px;
  font-size: 11px;
  white-space: nowrap;
}
.pill.ok {
  background: var(--success-soft);
  color: var(--success);
}
.pill.warn {
  background: var(--warning-soft);
  color: var(--warning);
}
.pill.muted {
  background: var(--control-hover);
  color: var(--text-muted);
}
.detail-head {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 12px;
  margin-bottom: 12px;
}
.detail-title {
  display: flex;
  align-items: center;
  gap: 10px;
}
.detail-title small {
  display: block;
  color: var(--text-muted);
}
.detail-actions {
  margin-left: auto;
  flex-wrap: wrap;
  display: flex;
  gap: 8px;
}
.detail-desc {
  margin: 0 0 14px;
  color: var(--text-muted);
}
.detail-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
}
.panel {
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface);
  padding: 14px;
}
.panel-wide {
  grid-column: 1 / -1;
}
.panel h3 {
  margin: 0 0 10px;
  font-size: 14px;
}
.kv {
  display: grid;
  grid-template-columns: 90px minmax(0, 1fr);
  overflow-wrap: anywhere;
  gap: 6px 10px;
  margin: 0 0 12px;
}
.kv dt {
  color: var(--text-muted);
}
.kv dd {
  margin: 0;
  font-variant-numeric: tabular-nums;
}
.runtime-buttons {
  display: flex;
  gap: 8px;
}
.cap-row {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-bottom: 8px;
}
.cap-row input {
  width: auto;
}
.mini-table {
  width: 100%;
  border-collapse: collapse;
}
.mini-table th,
.mini-table td {
  padding: 8px 10px;
  border-bottom: 1px solid var(--border);
  text-align: left;
  font-variant-numeric: tabular-nums;
}
.mono {
  font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
  font-size: 12px;
}
.store-empty {
  height: 100%;
  min-height: 240px;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 8px;
  color: var(--text-muted);
}
.modal-stack {
  display: flex;
  flex-direction: column;
  gap: 12px;
}
.field {
  display: flex;
  flex-direction: column;
  gap: 6px;
}
.field input,
.field select,
.field textarea {
  padding: 7px 10px;
  border: 1px solid var(--border);
  border-radius: 6px;
  background: var(--surface);
  color: var(--text);
}
.preflight-box {
  padding: 12px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--bg);
  display: flex;
  flex-direction: column;
  gap: 8px;
}
.preflight-head {
  display: flex;
  align-items: center;
  gap: 8px;
}
.apt-list {
  margin: 4px 0 0;
  padding-left: 16px;
}
.apt-list li {
  display: flex;
  justify-content: space-between;
  gap: 12px;
}
.ok-text {
  color: #107c10;
}
.warn-text {
  color: #9d5d00;
}
.muted {
  color: var(--text-muted);
}
</style>
