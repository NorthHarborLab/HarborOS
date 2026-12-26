<script setup lang="ts">
import { useNavigationHistory, type DesktopContext } from "@harbor/desktop-sdk";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import {
  AlertTriangle,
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
} from "lucide-vue-next";
import {
  createPackageStoreApi,
  fileToBase64,
  type AppStoreOverviewDto,
  type HpkgPreflightDto,
  type InstalledAppDto,
  type PackageSourceDto,
  type StoreCatalogPackageDto,
  type StoreDesktopClient,
} from "./api";
import StoreAppIcon from "./components/StoreAppIcon.vue";
import StoreModal from "./components/StoreModal.vue";
import { validatePackageFile } from "./fileValidation";

const props = defineProps<{
  client: StoreDesktopClient;
  context: DesktopContext;
}>();

const api = createPackageStoreApi(props.client);

const locale = ref<string>(props.context.locale ?? "zh-CN");
const isEn = computed(() => locale.value === "en-US");
const t = (zh: string, en: string): string => (isEn.value ? en : zh);

type Tab = "installed" | "catalog" | "sources" | "publishers";
type InstalledFilter = "all" | "system" | "extension" | "updatable";
const activeTab = ref<Tab>("installed");
const installedFilter = ref<InstalledFilter>("all");
const loading = ref(false);
const busy = ref(false);
const error = ref("");
const notice = ref("");
const query = ref("");
const initialFilePath = ref<string>(
  typeof props.context.params?.filePath === "string" ? props.context.params.filePath : "",
);

const overview = ref<AppStoreOverviewDto>({
  installed: [],
  catalog: [],
  publishers: [],
  sources: [],
});
const selectedAppId = ref<string | null>(null);
const tabRefs = new Map<Tab, HTMLButtonElement>();
function setTabRef(id: Tab, el: unknown): void {
  if (el instanceof HTMLButtonElement) tabRefs.set(id, el);
}

const navItems = computed<Array<{ id: Tab; label: string; count: number; icon: typeof Package }>>(
  () => [
    {
      id: "installed",
      label: t("已安装", "Installed"),
      count: overview.value.installed.length,
      icon: Package,
    },
    {
      id: "catalog",
      label: t("软件仓库", "Catalog"),
      count: overview.value.catalog.length,
      icon: Download,
    },
    {
      id: "sources",
      label: t("包源管理", "Sources"),
      count: overview.value.sources.length,
      icon: Globe,
    },
    {
      id: "publishers",
      label: t("受信任发布者", "Publishers"),
      count: overview.value.publishers.length,
      icon: ShieldCheck,
    },
  ],
);

const searchPlaceholder = computed(() => {
  if (activeTab.value === "sources") {
    return t("搜索包源名称或地址…", "Search source name or URL…");
  }
  if (activeTab.value === "publishers") {
    return t("搜索发布者名称或公钥指纹…", "Search publisher name or key ID…");
  }
  return t("搜索软件名称、ID 或描述…", "Search package name, ID or description…");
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
const uploadFile = ref<File | null>(null);
const uploadBase64 = ref("");
const preflight = ref<HpkgPreflightDto | null>(null);
const preflightGrants = ref<string[]>([]);
const autoInstallApt = ref(true);

// Source modal
const sourceModalOpen = ref(false);
const editingSourceId = ref<string | undefined>();
const sourceDraft = ref({ name: "", kind: "http" as "local" | "http", url: "", enabled: true });

// Publisher modal
const publisherModalOpen = ref(false);
const publisherDraft = ref({ name: "", publicKeyPem: "" });

const canManage = computed(() => true);

function compareVersions(a: string, b: string): number {
  const split = (v: string) =>
    v
      .trim()
      .replace(/^v/i, "")
      .split(/[.\-+~]/)
      .map((part) => (/^\d+$/.test(part) ? Number(part) : part));
  const pa = split(a);
  const pb = split(b);
  const len = Math.max(pa.length, pb.length);
  for (let i = 0; i < len; i += 1) {
    const x = pa[i];
    const y = pb[i];
    if (x === undefined && y === undefined) return 0;
    if (x === undefined) return -1;
    if (y === undefined) return 1;
    if (typeof x === "number" && typeof y === "number") {
      if (x !== y) return x - y;
    } else {
      const cmp = String(x).localeCompare(String(y));
      if (cmp !== 0) return cmp;
    }
  }
  return 0;
}

function availableUpdateFor(item: InstalledAppDto): StoreCatalogPackageDto | undefined {
  return overview.value.catalog
    .filter(
      (pkg) =>
        pkg.appId === item.appId &&
        pkg.signatureTrusted &&
        compareVersions(pkg.version, item.activeVersion) > 0,
    )
    .sort((a, b) => compareVersions(b.version, a.version))[0];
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
  if (!term) return overview.value.catalog;
  return overview.value.catalog.filter((p) =>
    `${p.name} ${p.appId} ${p.description} ${p.sourceName}`.toLowerCase().includes(term),
  );
});

const filteredSources = computed(() => {
  const term = query.value.trim().toLowerCase();
  if (!term) return overview.value.sources;
  return overview.value.sources.filter((s) =>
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

watch([uploadOpen, sourceModalOpen, publisherModalOpen, busy], (vals) => {
  void props.client.window.setDirty(vals.some(Boolean));
});

function selectInstalled(item: InstalledAppDto) {
  selectedAppId.value = item.appId;
  capabilityDraft.value = [...item.grantedCapabilities];
}

async function confirmAction(title: string, content: string): Promise<boolean> {
  try {
    return await props.client.message.question({ title, content });
  } catch {
    return window.confirm(content);
  }
}

async function load() {
  loading.value = true;
  error.value = "";
  try {
    overview.value = await api.overview();
    if (selectedAppId.value) {
      const updated = overview.value.installed.find((a) => a.appId === selectedAppId.value);
      if (updated) capabilityDraft.value = [...updated.grantedCapabilities];
      else selectedAppId.value = null;
    }
  } catch (err) {
    error.value =
      err instanceof Error ? err.message : t("无法读取软件中心数据", "Failed to load store data");
  } finally {
    loading.value = false;
  }
}

async function ensureSudo(): Promise<boolean> {
  try {
    const next = await props.client.sudo.requestElevation(
      t("软件中心安装与系统依赖管理", "Software Center package & APT dependency management"),
    );
    return next.elevated;
  } catch (err) {
    if ((err as { code?: string })?.code !== "USER_CANCELLED") {
      error.value =
        err instanceof Error
          ? err.message
          : t("Sudo 提权验证未通过", "Sudo elevation verification failed");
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
    if (refreshCatalog) {
      void props.client.dataLinks.publish("desktop.packages").catch(() => undefined);
    }
  } catch (err) {
    error.value = err instanceof Error ? err.message : t("操作失败", "Operation failed");
  } finally {
    busy.value = false;
  }
}

async function onFileSelected(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  if (!file) return;
  const invalid = validatePackageFile(file, locale.value);
  if (invalid) {
    error.value = invalid;
    return;
  }
  error.value = "";
  uploadFile.value = file;
  preflight.value = null;
  try {
    const b64 = await fileToBase64(file);
    uploadBase64.value = b64;
    const result = await api.preflight(b64);
    preflight.value = result;
    preflightGrants.value = [...result.capabilities];
  } catch (err) {
    error.value = err instanceof Error ? err.message : t("软件包预检失败", "Preflight failed");
  }
}

function toggleGrant(list: string[], cap: string): string[] {
  return list.includes(cap) ? list.filter((c) => c !== cap) : [...list, cap];
}

async function confirmUploadInstall() {
  if (!uploadFile.value || !preflight.value || !uploadBase64.value) return;
  if (!(await ensureSudo())) return;
  await runAction(
    async () => {
      await api.installUpload({
        fileName: uploadFile.value!.name,
        contentBase64: uploadBase64.value,
        grantedCapabilities: preflightGrants.value,
        autoInstallAptDependencies: autoInstallApt.value,
      });
      uploadOpen.value = false;
      uploadFile.value = null;
      uploadBase64.value = "";
      preflight.value = null;
      activeTab.value = "installed";
    },
    t("软件包已验签安装并同步到桌面", "Package verified, installed and synced to desktop"),
    true,
  );
}

async function installFromCatalog(pkg: StoreCatalogPackageDto) {
  if (!(await ensureSudo())) return;
  await runAction(
    async () => {
      await api.installSource({
        sourceId: pkg.sourceId,
        appId: pkg.appId,
        version: pkg.version,
        grantedCapabilities: [...pkg.capabilities],
        autoInstallAptDependencies: true,
      });
      activeTab.value = "installed";
    },
    t(`已安装 ${pkg.name} (${pkg.version})`, `Installed ${pkg.name} (${pkg.version})`),
    true,
  );
}

async function toggleEnabled(item: InstalledAppDto) {
  if (!(await ensureSudo())) return;
  const next = !item.enabled;
  await runAction(
    async () => {
      await api.updateApp(item.appId, {
        enabled: next,
        grantedCapabilities: item.grantedCapabilities,
      });
    },
    `${item.name} ${next ? t("已启用", "enabled") : t("已停用", "disabled")}`,
    true,
  );
}

async function saveCapabilities(item: InstalledAppDto) {
  if (!(await ensureSudo())) return;
  await runAction(
    async () => {
      await api.updateApp(item.appId, {
        enabled: item.enabled,
        grantedCapabilities: capabilityDraft.value,
      });
    },
    t(`已更新 ${item.name} 的系统能力授权`, `Updated capabilities for ${item.name}`),
    false,
  );
}

async function controlRuntime(item: InstalledAppDto, action: "wake" | "stop" | "restart") {
  const label =
    action === "wake"
      ? t("唤醒", "started")
      : action === "stop"
        ? t("停止", "stopped")
        : t("重启", "restarted");
  await runAction(
    async () => {
      await api.controlRuntime(item.appId, action);
    },
    t(`${item.name} 后端进程已${label}`, `${item.name} backend ${label}`),
    false,
  );
}

async function uninstall(item: InstalledAppDto) {
  if (!item.canUninstall) return;
  const ok = await confirmAction(
    t("卸载软件包", "Uninstall Package"),
    t(
      `确定卸载「${item.name}」吗？其小组件、文件关联与个人桌面缓存将被一并清理。`,
      `Uninstall "${item.name}"? Its widgets, file handlers and personal desktop cache will be removed.`,
    ),
  );
  if (!ok || !(await ensureSudo())) return;
  await runAction(
    async () => {
      await api.uninstall(item.appId);
      selectedAppId.value = null;
    },
    t(`${item.name} 已卸载`, `${item.name} uninstalled`),
    true,
  );
}

async function rollbackFactory(item: InstalledAppDto) {
  const ok = await confirmAction(
    t("回退系统基线版本", "Rollback to Factory Version"),
    t(
      `确定将「${item.name}」回退至系统出厂基线 v${item.factoryVersion} 吗？桌面存储与用户授权将保留。`,
      `Roll back "${item.name}" to factory baseline v${item.factoryVersion}? Desktop storage and user grants are preserved.`,
    ),
  );
  if (!ok || !(await ensureSudo())) return;
  await runAction(
    async () => {
      await api.rollbackFactory(item.appId);
    },
    t(
      `${item.name} 已回退至出厂基线 v${item.factoryVersion}`,
      `${item.name} rolled back to v${item.factoryVersion}`,
    ),
    true,
  );
}

function openNewSource() {
  editingSourceId.value = undefined;
  sourceDraft.value = { name: "", kind: "http", url: "https://", enabled: true };
  sourceModalOpen.value = true;
}

function openEditSource(src: PackageSourceDto) {
  editingSourceId.value = src.id;
  sourceDraft.value = { name: src.name, kind: src.kind, url: src.url, enabled: src.enabled };
  sourceModalOpen.value = true;
}

async function submitSource() {
  if (!(await ensureSudo())) return;
  await runAction(
    async () => {
      await api.saveSource(sourceDraft.value, editingSourceId.value);
      sourceModalOpen.value = false;
    },
    t("软件源已保存", "Package source saved"),
    false,
  );
}

async function refreshSource(src: PackageSourceDto) {
  if (!(await ensureSudo())) return;
  await runAction(
    async () => {
      await api.refreshSource(src.id);
    },
    t(`已刷新包源「${src.name}」`, `Refreshed source "${src.name}"`),
    false,
  );
}

async function deleteSource(src: PackageSourceDto) {
  const ok = await confirmAction(
    t("删除软件源", "Delete Source"),
    t(`确定删除包源「${src.name}」吗？`, `Delete package source "${src.name}"?`),
  );
  if (!ok || !(await ensureSudo())) return;
  await runAction(
    async () => {
      await api.deleteSource(src.id);
    },
    t("软件源已删除", "Package source deleted"),
    false,
  );
}

async function submitPublisher() {
  if (!(await ensureSudo())) return;
  await runAction(
    async () => {
      await api.trustPublisher(publisherDraft.value);
      publisherModalOpen.value = false;
      publisherDraft.value = { name: "", publicKeyPem: "" };
    },
    t("已信任发布者公钥", "Publisher key trusted"),
    false,
  );
}

async function removePublisher(keyId: string, name: string) {
  const ok = await confirmAction(
    t("移除发布者", "Remove Publisher"),
    t(`确定移除发布者「${name}」的信任吗？`, `Remove trust for publisher "${name}"?`),
  );
  if (!ok || !(await ensureSudo())) return;
  await runAction(
    async () => {
      await api.deletePublisher(keyId);
    },
    t("已移除发布者公钥", "Publisher key removed"),
    false,
  );
}

function formatSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KiB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MiB`;
}

const stopLocale = props.client.locale.subscribe((next) => {
  locale.value = next;
});
const stopIntent = props.client.intents.onReceive((envelope) => {
  if (envelope.intent === "sideload-hpkg") {
    uploadOpen.value = true;
    if (
      envelope.payload &&
      typeof envelope.payload === "object" &&
      "filePath" in envelope.payload &&
      typeof (envelope.payload as { filePath?: unknown }).filePath === "string"
    ) {
      initialFilePath.value = (envelope.payload as { filePath: string }).filePath;
    }
  }
});

const navHistory = useNavigationHistory<{ tab: Tab; selectedAppId: string | null }>({
  source: () => ({ tab: activeTab.value, selectedAppId: selectedAppId.value }),
  equals: (left, right) => left.tab === right.tab && left.selectedAppId === right.selectedAppId,
  apply: (state) => {
    activeTab.value = state.tab;
    selectedAppId.value = state.selectedAppId;
  },
});

const stopNavigation = props.client.navigation.onNavigate((event) => {
  if (event.direction === "back") {
    if (uploadOpen.value) {
      uploadOpen.value = false;
      return;
    }
    if (sourceModalOpen.value) {
      sourceModalOpen.value = false;
      return;
    }
    if (publisherModalOpen.value) {
      publisherModalOpen.value = false;
      return;
    }
  }
  if (uploadOpen.value || sourceModalOpen.value || publisherModalOpen.value) return;
  void navHistory.handleNavigation(event);
});

onMounted(() => {
  if (props.context.params?.intent === "sideload-hpkg") {
    uploadOpen.value = true;
  }
  void load();
});

onBeforeUnmount(() => {
  stopLocale();
  stopIntent();
  stopNavigation();
});
</script>

<template>
  <main class="store-shell" data-testid="package-manager">
    <aside class="store-sidebar">
      <nav
        class="store-nav-list"
        role="tablist"
        aria-orientation="vertical"
        :aria-label="t('软件中心导航', 'Software Center navigation')"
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
          <input
            v-model="query"
            :placeholder="searchPlaceholder"
            :aria-label="t('搜索软件', 'Search packages')"
          />
        </div>
        <div class="store-toolbar-actions">
          <button type="button" class="button" :disabled="loading" @click="load">
            <RefreshCw :size="14" />{{ t("刷新", "Refresh") }}
          </button>
          <button
            v-if="canManage && activeTab === 'sources'"
            type="button"
            class="button primary"
            @click="openNewSource"
          >
            <Plus :size="14" />{{ t("添加包源", "Add source") }}
          </button>
          <button
            v-if="canManage && activeTab === 'publishers'"
            type="button"
            class="button primary"
            @click="publisherModalOpen = true"
          >
            <KeyRound :size="14" />{{ t("信任公钥", "Trust key") }}
          </button>
          <button v-if="canManage" type="button" class="button primary" @click="uploadOpen = true">
            <Upload :size="14" />{{ t("本地安装 .hpkg", "Install .hpkg") }}
          </button>
        </div>
      </header>

      <p v-if="error" class="store-banner error" role="alert">{{ error }}</p>
      <p v-else-if="notice" class="store-banner ok" role="status">{{ notice }}</p>
      <p v-if="initialFilePath" class="store-banner info">
        {{
          t(
            `来自 Harbor File 的软件包：${initialFilePath}（请在本地安装弹窗中选择上传）`,
            `Package from Harbor File: ${initialFilePath} (choose it in the installer dialog)`,
          )
        }}
      </p>

      <section
        v-if="activeTab === 'installed'"
        id="store-panel-installed"
        role="tabpanel"
        aria-labelledby="store-tab-installed"
        class="store-body"
      >
        <div v-if="selectedInstalled" class="store-detail">
          <div class="detail-head">
            <button type="button" class="button" @click="selectedAppId = null">
              ← {{ t("返回列表", "Back") }}
            </button>
            <div class="detail-title">
              <StoreAppIcon :name="selectedInstalled.icon" :size="30" />
              <div>
                <strong>{{ selectedInstalled.name }}</strong>
                <small>{{ selectedInstalled.appId }} · v{{ selectedInstalled.activeVersion }}</small>
              </div>
            </div>
            <div class="detail-actions">
              <button
                v-if="selectedUpdate && canManage"
                type="button"
                class="button primary"
                :disabled="busy"
                @click="installFromCatalog(selectedUpdate)"
              >
                <Download :size="14" />{{
                  t(`更新至 v${selectedUpdate.version}`, `Update to v${selectedUpdate.version}`)
                }}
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
                :disabled="busy"
                @click="rollbackFactory(selectedInstalled)"
              >
                <RotateCcw :size="14" />{{
                  t(
                    `回退基线 (v${selectedInstalled.factoryVersion})`,
                    `Rollback (v${selectedInstalled.factoryVersion})`,
                  )
                }}
              </button>
              <button
                type="button"
                class="button"
                :disabled="busy"
                @click="toggleEnabled(selectedInstalled)"
              >
                {{ selectedInstalled.enabled ? t("停用", "Disable") : t("启用", "Enable") }}
              </button>
              <button
                v-if="selectedInstalled.canUninstall"
                type="button"
                class="button danger"
                :disabled="busy"
                @click="uninstall(selectedInstalled)"
              >
                <Trash2 :size="14" />{{ t("卸载", "Uninstall") }}
              </button>
              <span v-else class="pill system protected-tag">
                {{ t("系统基础软件（不可卸载）", "System package (protected)") }}
              </span>
            </div>
          </div>
          <p class="detail-desc">{{ selectedInstalled.description }}</p>

          <div class="detail-grid">
            <section class="panel">
              <h3>{{ t("运行状态", "Runtime") }}</h3>
              <dl class="kv">
                <dt>{{ t("类型", "Type") }}</dt>
                <dd>
                  {{
                    selectedInstalled.isSystemPackage
                      ? selectedInstalled.hasBackend
                        ? t("系统基础软件 (含后端)", "System (full-stack)")
                        : t("系统基础软件 (T0)", "System (T0)")
                      : selectedInstalled.hasBackend
                        ? t("扩展全栈软件 (前后端)", "Extension (full-stack)")
                        : t("扩展纯前端沙箱", "Extension (web only)")
                  }}
                </dd>
                <dt>{{ t("状态", "State") }}</dt>
                <dd>
                  {{ selectedInstalled.runtimeState
                  }}<template v-if="selectedInstalled.pid">
                    (PID {{ selectedInstalled.pid }})</template
                  >
                </dd>
                <template v-if="selectedInstalled.factoryVersion">
                  <dt>{{ t("出厂基线", "Factory") }}</dt>
                  <dd>v{{ selectedInstalled.factoryVersion }}</dd>
                </template>
                <dt>{{ t("发布者", "Publisher") }}</dt>
                <dd>
                  {{ selectedInstalled.publisherName }} ({{ selectedInstalled.publisherKeyId }})
                </dd>
                <template v-if="selectedInstalled.hasBackend">
                  <dt>{{ t("休眠超时", "Idle timeout") }}</dt>
                  <dd>{{ selectedInstalled.idleTimeoutSeconds }} s</dd>
                </template>
              </dl>
              <div v-if="selectedInstalled.hasBackend" class="runtime-buttons">
                <button
                  type="button"
                  class="button"
                  :disabled="busy"
                  @click="controlRuntime(selectedInstalled, 'wake')"
                >
                  <Play :size="14" />{{ t("唤醒", "Wake") }}
                </button>
                <button
                  type="button"
                  class="button"
                  :disabled="busy"
                  @click="controlRuntime(selectedInstalled, 'restart')"
                >
                  <RotateCcw :size="14" />{{ t("重启", "Restart") }}
                </button>
                <button
                  type="button"
                  class="button"
                  :disabled="busy"
                  @click="controlRuntime(selectedInstalled, 'stop')"
                >
                  <Square :size="14" />{{ t("停止", "Stop") }}
                </button>
              </div>
            </section>

            <section class="panel">
              <h3>{{ t("系统 SDK 能力授权", "System SDK Capabilities") }}</h3>
              <div v-if="!selectedInstalled.requestedCapabilities.length" class="muted">
                {{ t("未申请系统敏感能力", "No sensitive capabilities requested") }}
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
                {{ t("保存能力开关", "Save grants") }}
              </button>
            </section>

            <section class="panel panel-wide">
              <h3>{{ t("宿主机 APT 依赖", "Host APT Dependencies") }}</h3>
              <div v-if="!selectedInstalled.aptDependencies.length" class="muted">
                {{ t("无外部 APT 系统包依赖", "No external APT dependencies") }}
              </div>
              <table v-else class="mini-table">
                <thead>
                  <tr>
                    <th>{{ t("软件包", "Package") }}</th>
                    <th>{{ t("最低版本", "Min version") }}</th>
                    <th>{{ t("当前版本", "Installed") }}</th>
                    <th>{{ t("状态", "Status") }}</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="dep in selectedInstalled.aptDependencies" :key="dep.package">
                    <td>{{ dep.package }}</td>
                    <td>{{ dep.minVersion || t("任意", "Any") }}</td>
                    <td>{{ dep.installedVersion || t("未安装", "Missing") }}</td>
                    <td :class="dep.satisfied ? 'ok-text' : 'warn-text'">
                      {{ dep.satisfied ? t("已满足", "Satisfied") : t("缺失/过旧", "Missing/Old") }}
                    </td>
                  </tr>
                </tbody>
              </table>
            </section>

            <section
              v-if="selectedInstalled.widgets.length || selectedInstalled.fileHandlers.length"
              class="panel panel-wide"
            >
              <h3>{{ t("桌面扩展注册", "Desktop Extensions") }}</h3>
              <p v-if="selectedInstalled.widgets.length" class="muted">
                {{ t("小组件：", "Widgets: ")
                }}{{ selectedInstalled.widgets.map((w) => w.name).join("、") }}
              </p>
              <p v-if="selectedInstalled.fileHandlers.length" class="muted">
                {{ t("文件关联：", "File handlers: ")
                }}{{ selectedInstalled.fileHandlers.map((h) => h.name).join("、") }}
              </p>
            </section>
          </div>
        </div>

        <template v-else>
          <div class="filter-pills" role="group" :aria-label="t('筛选已安装软件', 'Filter installed')">
            <button
              type="button"
              class="filter-pill"
              :aria-pressed="installedFilter === 'all'"
              @click="installedFilter = 'all'"
            >
              {{ t("全部", "All") }} ({{ overview.installed.length }})
            </button>
            <button
              type="button"
              class="filter-pill"
              :aria-pressed="installedFilter === 'system'"
              @click="installedFilter = 'system'"
            >
              {{ t("基础软件", "System") }} ({{ systemCount }})
            </button>
            <button
              type="button"
              class="filter-pill"
              :aria-pressed="installedFilter === 'extension'"
              @click="installedFilter = 'extension'"
            >
              {{ t("扩展软件", "Extensions") }} ({{ extensionCount }})
            </button>
            <button
              v-if="updatableCount > 0"
              type="button"
              class="filter-pill update"
              :aria-pressed="installedFilter === 'updatable'"
              @click="installedFilter = 'updatable'"
            >
              {{ t("可更新", "Updates") }} ({{ updatableCount }})
            </button>
          </div>

          <div v-if="!filteredInstalled.length" class="store-empty">
            <PackageOpen :size="38" />
            <strong>{{ t("当前筛选下暂无软件包", "No matching packages") }}</strong>
            <span>{{
              t(
                "可切换筛选条件，或前往「软件仓库」安装与更新 .hpkg 软件包。",
                "Change the filter or visit Catalog to install and update .hpkg packages.",
              )
            }}</span>
          </div>

          <div v-else class="card-grid">
            <article
              v-for="item in filteredInstalled"
              :key="item.appId"
              class="pkg-card"
              @click="selectInstalled(item)"
            >
              <div class="pkg-card-head">
                <StoreAppIcon :name="item.icon" :size="32" />
                <div class="pkg-card-title">
                  <strong>{{ item.name }}</strong>
                  <small>{{ item.appId }} · v{{ item.activeVersion }}</small>
                </div>
                <div class="head-pills">
                  <span v-if="item.isSystemPackage" class="pill system">{{
                    t("基础", "System")
                  }}</span>
                  <span v-if="availableUpdateFor(item)" class="pill update">
                    {{ t("可更新", "Update") }} v{{ availableUpdateFor(item)!.version }}
                  </span>
                  <span class="pill" :class="item.enabled ? 'ok' : 'muted'">{{
                    item.enabled ? t("已启用", "Enabled") : t("已停用", "Disabled")
                  }}</span>
                </div>
              </div>
              <p>{{ item.description }}</p>
              <footer>
                <span>{{
                  item.hasBackend
                    ? `${t("后端", "Backend")}: ${item.runtimeState}`
                    : item.isSystemPackage
                      ? t("系统基础包 · 不可卸载", "System package · protected")
                      : t("纯前端", "Web only")
                }}</span>
                <span
                  >{{ item.widgets.length }} {{ t("小组件", "widgets") }} ·
                  {{ item.fileHandlers.length }} {{ t("关联", "handlers") }}</span
                >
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
        <div v-if="!filteredCatalog.length" class="store-empty">
          <PackageOpen :size="38" />
          <strong>{{ t("软件仓库暂无可用包", "No packages in catalog") }}</strong>
          <span>{{
            t(
              "请确认包源已启用并同步，或向本地包源目录放入 .hpkg 文件。",
              "Ensure a source is enabled and synced, or add .hpkg files to a local source.",
            )
          }}</span>
        </div>
        <div v-else class="card-grid">
          <article
            v-for="pkg in filteredCatalog"
            :key="`${pkg.sourceId}:${pkg.appId}:${pkg.version}`"
            class="pkg-card"
          >
            <div class="pkg-card-head">
              <StoreAppIcon :name="pkg.icon" :size="32" />
              <div class="pkg-card-title">
                <strong>{{ pkg.name }}</strong>
                <small>{{ pkg.appId }} · v{{ pkg.version }} · {{ pkg.sourceName }}</small>
              </div>
              <div class="head-pills">
                <span v-if="pkg.isSystemPackage" class="pill system">{{
                  t("基础软件", "System")
                }}</span>
                <span class="pill" :class="pkg.signatureTrusted ? 'ok' : 'warn'">
                  {{ pkg.signatureTrusted ? t("已验签", "Verified") : t("未信任", "Untrusted") }}
                </span>
              </div>
            </div>
            <p>{{ pkg.description }}</p>
            <footer>
              <span>
                {{ formatSize(pkg.sizeBytes) }}
                <template v-if="pkg.installedVersion && pkg.installedVersion !== pkg.version">
                  · v{{ pkg.installedVersion }} → v{{ pkg.version }}
                </template>
              </span>
              <button
                type="button"
                class="button primary"
                :disabled="busy || !canManage || !pkg.signatureTrusted"
                @click="installFromCatalog(pkg)"
              >
                <Download :size="14" />{{
                  pkg.installedVersion === pkg.version
                    ? t("重装", "Reinstall")
                    : pkg.installedVersion
                      ? t("更新", "Update")
                      : t("安装", "Install")
                }}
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
        <table class="mini-table">
          <thead>
            <tr>
              <th>{{ t("名称", "Name") }}</th>
              <th>{{ t("类型", "Kind") }}</th>
              <th>{{ t("地址", "URL") }}</th>
              <th>{{ t("包数量", "Packages") }}</th>
              <th>{{ t("状态", "Status") }}</th>
              <th>{{ t("操作", "Actions") }}</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="src in filteredSources" :key="src.id">
              <td>
                <strong>{{ src.name }}</strong>
                <span v-if="src.isBuiltin" class="pill muted">{{ t("内置", "Built-in") }}</span>
              </td>
              <td>
                <HardDrive v-if="src.kind === 'local'" :size="14" /><Globe v-else :size="14" />
                {{ src.kind }}
              </td>
              <td class="mono">{{ src.url }}</td>
              <td>{{ src.packageCount }}</td>
              <td>
                {{
                  src.lastError
                    ? `${t("异常", "Error")}: ${src.lastError}`
                    : src.enabled
                      ? t("已启用", "Enabled")
                      : t("已停用", "Disabled")
                }}
              </td>
              <td class="table-row-actions">
                <button
                  type="button"
                  class="table-row-action"
                  :disabled="busy"
                  @click="refreshSource(src)"
                >
                  {{ t("刷新", "Refresh") }}
                </button>
                <button
                  v-if="!src.isBuiltin && canManage"
                  type="button"
                  class="table-row-action"
                  :disabled="busy"
                  @click="openEditSource(src)"
                >
                  {{ t("编辑", "Edit") }}
                </button>
                <button
                  v-if="!src.isBuiltin && canManage"
                  type="button"
                  class="table-row-action danger"
                  :disabled="busy"
                  @click="deleteSource(src)"
                >
                  {{ t("删除", "Delete") }}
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
              <th>{{ t("发布者", "Publisher") }}</th>
              <th>{{ t("公钥指纹", "Key ID") }}</th>
              <th>{{ t("类型", "Type") }}</th>
              <th>{{ t("操作", "Actions") }}</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="pub in filteredPublishers" :key="pub.keyId">
              <td>
                <strong>{{ pub.name }}</strong>
              </td>
              <td class="mono">{{ pub.keyId }}</td>
              <td>{{ pub.isBuiltin ? t("内置", "Built-in") : t("自定义", "Custom") }}</td>
              <td class="table-row-actions">
                <button
                  v-if="!pub.isBuiltin && canManage"
                  type="button"
                  class="table-row-action danger"
                  :disabled="busy"
                  @click="removePublisher(pub.keyId, pub.name)"
                >
                  {{ t("移除", "Remove") }}
                </button>
              </td>
            </tr>
          </tbody>
        </table>
      </section>
    </div>

    <StoreModal
      :open="uploadOpen"
      :title="t('安装本地 .hpkg 软件包', 'Install local .hpkg package')"
      :busy="busy"
      :confirm-disabled="!preflight || !preflight.signatureTrusted"
      :confirm-text="t('确认并安装', 'Verify & Install')"
      :cancel-text="t('取消', 'Cancel')"
      :reset-text="t('重置', 'Reset')"
      :busy-text="t('处理中…', 'Working…')"
      @cancel="uploadOpen = false"
      @reset="
        preflight = null;
        uploadFile = null;
      "
      @confirm="confirmUploadInstall"
    >
      <div class="modal-stack">
        <label class="file-picker">
          <span>{{ t("选择已签名的 .hpkg 文件", "Choose a signed .hpkg file") }}</span>
          <input type="file" accept=".hpkg" @change="onFileSelected" />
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
            <span v-if="preflight.isSystemPackage" class="pill system">{{
              t("基础软件", "System")
            }}</span>
            <span class="pill" :class="preflight.signatureTrusted ? 'ok' : 'warn'">
              {{
                preflight.signatureTrusted
                  ? t("签名可信", "Trusted signature")
                  : t("未知发布者", "Unknown publisher")
              }}
            </span>
          </div>
          <p class="muted">{{ preflight.description }}</p>
          <div v-if="preflight.capabilities.length">
            <strong>{{ t("申请的系统能力", "Requested capabilities") }}</strong>
            <label v-for="cap in preflight.capabilities" :key="cap" class="cap-row">
              <input
                type="checkbox"
                :checked="preflightGrants.includes(cap)"
                @change="preflightGrants = toggleGrant(preflightGrants, cap)"
              />
              <span>{{ cap }}</span>
            </label>
          </div>
          <div v-if="preflight.aptDependencies.length">
            <strong>{{ t("APT 系统依赖检查", "APT dependencies") }}</strong>
            <label class="cap-row">
              <input v-model="autoInstallApt" type="checkbox" />
              <span>{{
                t(
                  "缺失或版本偏低时自动执行 apt-get 安装升级",
                  "Automatically run apt-get when missing or outdated",
                )
              }}</span>
            </label>
            <ul class="apt-list">
              <li v-for="dep in preflight.aptDependencies" :key="dep.package">
                <span>{{ dep.package }} {{ dep.minVersion ? `>= ${dep.minVersion}` : "" }}</span>
                <span :class="dep.satisfied ? 'ok-text' : 'warn-text'">
                  {{
                    dep.satisfied
                      ? `${t("已满足", "Satisfied")} (${dep.installedVersion})`
                      : t("待安装", "Pending")
                  }}
                </span>
              </li>
            </ul>
          </div>
        </div>
      </div>
    </StoreModal>

    <StoreModal
      :open="sourceModalOpen"
      :title="editingSourceId ? t('编辑包源', 'Edit source') : t('添加包源', 'Add source')"
      :busy="busy"
      :confirm-text="t('保存', 'Save')"
      :cancel-text="t('取消', 'Cancel')"
      :reset-text="t('重置', 'Reset')"
      :busy-text="t('处理中…', 'Working…')"
      @cancel="sourceModalOpen = false"
      @reset="sourceModalOpen = false"
      @confirm="submitSource"
    >
      <div class="modal-stack">
        <label class="field"
          ><span>{{ t("名称", "Name") }}</span
          ><input v-model="sourceDraft.name" required
        /></label>
        <label class="field">
          <span>{{ t("类型", "Kind") }}</span>
          <select v-model="sourceDraft.kind">
            <option value="http">{{ t("HTTP/HTTPS JSON 索引", "HTTP/HTTPS JSON index") }}</option>
            <option value="local">{{ t("本地目录", "Local directory") }}</option>
          </select>
        </label>
        <label class="field"
          ><span>{{ t("地址", "URL") }}</span
          ><input v-model="sourceDraft.url" required
        /></label>
        <label class="cap-row"
          ><input v-model="sourceDraft.enabled" type="checkbox" /><span>{{
            t("启用此包源", "Enable this source")
          }}</span></label
        >
      </div>
    </StoreModal>

    <StoreModal
      :open="publisherModalOpen"
      :title="t('添加受信任发布者公钥', 'Trust publisher public key')"
      :busy="busy"
      :confirm-text="t('信任公钥', 'Trust key')"
      :cancel-text="t('取消', 'Cancel')"
      :reset-text="t('重置', 'Reset')"
      :busy-text="t('处理中…', 'Working…')"
      @cancel="publisherModalOpen = false"
      @reset="publisherDraft = { name: '', publicKeyPem: '' }"
      @confirm="submitPublisher"
    >
      <div class="modal-stack">
        <label class="field"
          ><span>{{ t("发布者名称", "Publisher name") }}</span
          ><input v-model="publisherDraft.name" required
        /></label>
        <label class="field">
          <span>{{ t("ECDSA P-256 公钥 PEM", "ECDSA P-256 Public Key PEM") }}</span>
          <textarea
            v-model="publisherDraft.publicKeyPem"
            rows="6"
            placeholder="-----BEGIN PUBLIC KEY-----"
            required
          />
        </label>
      </div>
    </StoreModal>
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
    background-color 120ms ease,
    border-color 120ms ease,
    color 120ms ease;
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
  transition: transform 160ms ease;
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
  background: color-mix(in srgb, #107c10 14%, transparent);
  color: #107c10;
}
.store-banner.info {
  background: color-mix(in srgb, var(--accent) 12%, transparent);
  color: var(--accent);
}
.store-body {
  flex: 1;
  overflow: auto;
  padding: 16px;
}
.card-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(276px, 1fr));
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
  background: color-mix(in srgb, #107c10 16%, transparent);
  color: #107c10;
}
.pill.warn {
  background: color-mix(in srgb, #c19c00 18%, transparent);
  color: #9d5d00;
}
.pill.muted {
  background: var(--control-hover);
  color: var(--text-muted);
}
.detail-head {
  display: flex;
  align-items: center;
  gap: 12px;
  margin-bottom: 12px;
  flex-wrap: wrap;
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
  display: flex;
  gap: 8px;
  flex-wrap: wrap;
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
  grid-template-columns: 90px 1fr;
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
  flex-wrap: wrap;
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
