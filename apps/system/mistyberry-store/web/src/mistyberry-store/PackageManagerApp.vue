<script setup lang="ts">
import {
  AppIcon,
  AppSidebarLayout,
  EmptyState,
  FormModal,
  SearchBox,
  SquareSwitch,
  desktopLocale,
  formatDesktopDateTime,
  useAppFeedback,
  useAppLoading,
  useNavigationHistory,
  type AppNavItem,
  type DesktopContext,
} from "@mistyberry/desktop-sdk";
import {
  AlertTriangle,
  ArrowDown,
  ArrowUp,
  CheckCircle2,
  ChevronLeft,
  ChevronRight,
  Download,
  Globe,
  HardDrive,
  KeyRound,
  LockKeyhole,
  LockKeyholeOpen,
  Play,
  Plus,
  RefreshCw,
  RotateCcw,
  Square,
  Trash2,
  Upload,
} from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, shallowRef, watch } from "vue";
import {
  createPackageStoreApi,
  fileToBase64,
  type AppStoreOverviewDto,
  type MbpkgPreflightDto,
  type InstalledAppDto,
  type PackageSourceDto,
  type StoreDesktopClient,
} from "./api";
import { packageChanges, releaseAction, type CatalogEntry } from "./catalog";
import CatalogIcon from "./components/CatalogIcon.vue";
import PackageChanges from "./components/PackageChanges.vue";
import PackageHistory from "./components/PackageHistory.vue";
import PackageQueue from "./components/PackageQueue.vue";
import { validatePackageFile } from "./fileValidation";
import { t } from "./i18n";
import { useCatalog } from "./useCatalog";

const props = defineProps<{
  client: StoreDesktopClient;
  context: DesktopContext;
}>();

const api = createPackageStoreApi(props.client);
const feedback = useAppFeedback(props.client);
const loading = useAppLoading({ delayMs: 100, initialLoading: true });

type Tab = "installed" | "updates" | "catalog" | "sources" | "publishers";
type InstalledFilter = "all" | "system" | "extension";
const activeTab = ref<Tab>("installed");
const installedFilter = ref<InstalledFilter>("all");
const busy = ref(false);
const query = ref("");

const overviewReady = ref(false);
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
} = useCatalog(
  overview,
  () => props.client.storage,
  (message) => {
    void feedback.tip.error(message);
  },
);

const queue = ref<InstanceType<typeof PackageQueue>>();
const reviewing = ref(false);
const selectedAppId = ref<string | null>(null);

const navItems = computed<readonly AppNavItem[]>(() => [
  {
    id: "installed",
    label: t("installed"),
    icon: "lucide:package",
    badge: overview.value.installed.length,
  },
  {
    id: "updates",
    label: t("updates"),
    icon: "lucide:circle-arrow-up",
    badge: updatableApps.value.length || undefined,
  },
  {
    id: "catalog",
    label: t("catalog"),
    icon: "lucide:download",
    badge: catalog.value.entries.length,
  },
  {
    id: "sources",
    label: t("sources"),
    icon: "lucide:globe",
    badge: overview.value.sources.length,
  },
  {
    id: "publishers",
    label: t("publishers"),
    icon: "lucide:shield-check",
    badge: overview.value.publishers.length,
  },
]);

const searchPlaceholder = computed(() => {
  if (activeTab.value === "sources") return t("searchSources");
  if (activeTab.value === "publishers") return t("searchPublishers");
  return t("search");
});

watch(activeTab, (tab, previous) => {
  if (tab === "updates" || previous === "updates") query.value = "";
  if (selectedAppId.value !== null) {
    selectedAppId.value = null;
  }
});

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
  result: MbpkgPreflightDto;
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

const canManage = computed(() => true);
const disabled = computed(
  () =>
    busy.value ||
    loading.isLoading.value ||
    saving.value ||
    !canManage.value ||
    !preferencesReady.value,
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
const installedApps = computed(() =>
  overview.value.installed.map((item) => ({ item, update: availableUpdateFor(item) })),
);
const updatableApps = computed(() => installedApps.value.filter(({ update }) => update));

const filteredInstalled = computed(() => {
  const term = query.value.trim().toLowerCase();
  const updatesOnly = activeTab.value === "updates";
  const apps = updatesOnly ? updatableApps.value : installedApps.value;
  return apps.filter(({ item: a }) => {
    if (!updatesOnly && installedFilter.value === "system" && !a.isSystemPackage) return false;
    if (!updatesOnly && installedFilter.value === "extension" && a.isSystemPackage) return false;
    if (!term) return true;
    return `${a.name} ${a.appId} ${a.description}`.toLowerCase().includes(term);
  });
});

const visibleUpdates = computed(() =>
  filteredInstalled.value.flatMap(({ update }) => update ?? []),
);
const updateSize = computed(() =>
  formatSize(visibleUpdates.value.reduce((total, pkg) => total + pkg.sizeBytes, 0)),
);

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

watch([uploadOpen, sourceModalOpen, publisherModalOpen, busy, reviewing, saving], (vals) => {
  void props.client.window.setDirty(vals.some(Boolean));
});

function selectInstalled(item: InstalledAppDto) {
  selectedAppId.value = item.appId;
  capabilityDraft.value = [...item.grantedCapabilities];
}

async function load(): Promise<boolean> {
  try {
    await loading.withLoading(async () => {
      overview.value = await api.overview();
      overviewReady.value = true;
      if (selectedAppId.value) {
        const updated = overview.value.installed.find((a) => a.appId === selectedAppId.value);
        if (updated) capabilityDraft.value = [...updated.grantedCapabilities];
        else selectedAppId.value = null;
      }
    }, t("loadingStore"));
    return true;
  } catch (err) {
    await feedback.notifyError(err, t("loadOverviewFailed"));
    return false;
  } finally {
    loading.reset();
  }
}

async function ensureSudo(): Promise<boolean> {
  try {
    const next = await props.client.sudo.requestElevation(t("sudoReason"));
    return next.elevated;
  } catch (err) {
    if ((err as { code?: string })?.code !== "USER_CANCELLED") {
      await feedback.notifyError(err, t("sudoFailed"));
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
  try {
    await action();
    await feedback.tip.success(successMessage);
    await load();
    if (refreshCatalog) {
      void props.client.dataLinks.publish("desktop.packages").catch(() => undefined);
    }
  } catch (err) {
    await feedback.notifyError(err, t("operationFailed"));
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
  resetUpload();
  uploadOpen.value = false;
}

async function onFileSelected(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  resetUpload(false);
  if (!file) return;
  const invalid = validatePackageFile(file, desktopLocale.value);
  if (invalid) {
    await feedback.tip.error(invalid);
    return;
  }
  const sequence = uploadSequence;
  pendingFile = file;
  const current = () => uploadOpen.value && sequence === uploadSequence && pendingFile === file;
  try {
    const base64 = await fileToBase64(file);
    if (!current()) return;
    const result = await api.preflight(base64);
    if (!current()) return;
    const app = overview.value.installed.find((item) => item.appId === result.appId);
    preflightGrants.value = packageChanges(result, app).grants;
    upload.value = { file, base64, result, expectedUpdatedAtMs: app?.updatedAtMs ?? 0 };
    pendingFile = undefined;
  } catch (err) {
    if (!current()) return;
    resetUpload();
    await feedback.notifyError(err, t("preflightFailed"));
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
  ) {
    return;
  }
  await runAction(
    async () => {
      await api.installUpload(input);
      closeUpload();
      activeTab.value = "installed";
    },
    t("uploadInstalledToast"),
    true,
  );
}

function installFromCatalog(pkg: CatalogEntry) {
  if (!disabled.value) queue.value?.review([pkg]);
}

async function refreshAfterInstall(changed: boolean) {
  const loaded = await load();
  if (changed) {
    void props.client.dataLinks.publish("desktop.packages").catch(() => undefined);
  }
  return loaded;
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
    t(next ? "appEnabledToast" : "appDisabledToast", { name: item.name }),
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
    t("capabilitiesUpdatedToast", { name: item.name }),
    false,
  );
}

async function controlRuntime(item: InstalledAppDto, action: "wake" | "stop" | "restart") {
  const toastKey =
    action === "wake"
      ? "runtimeStartedToast"
      : action === "stop"
        ? "runtimeStoppedToast"
        : "runtimeRestartedToast";
  await runAction(
    async () => {
      await api.controlRuntime(item.appId, action);
    },
    t(toastKey, { name: item.name }),
    false,
  );
}

async function uninstall(item: InstalledAppDto) {
  if (!item.canUninstall) return;
  const ok = await feedback.message.question({
    title: t("uninstallTitle"),
    content: t("uninstallConfirm", { name: item.name }),
  });
  if (!ok || !(await ensureSudo())) return;
  await runAction(
    async () => {
      await api.uninstall(item.appId);
      selectedAppId.value = null;
    },
    t("uninstalledToast", { name: item.name }),
    true,
  );
}

async function rollbackFactory(item: InstalledAppDto) {
  const version = item.factoryVersion ?? item.activeVersion;
  const ok = await feedback.message.question({
    title: t("rollbackTitle"),
    content: t("rollbackConfirm", { name: item.name, version }),
  });
  if (!ok || !(await ensureSudo())) return;
  await runAction(
    async () => {
      await api.rollbackFactory(item.appId);
    },
    t("rolledBackToast", { name: item.name, version }),
    true,
  );
}

function openNewSource() {
  editingSourceId.value = undefined;
  sourceDraft.value = { name: "", kind: "http", url: "", enabled: true, indexKeyId: "" };
  sourceModalOpen.value = true;
}

function openEditSource(src: PackageSourceDto) {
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
    await api.refreshSource(id);
  } catch {
    await load();
    throw new Error(t(justSaved ? "savedSyncFailed" : "syncFailed"));
  }
}

async function submitSource() {
  if (!canManage.value || !(await ensureSudo())) return;
  const draft = {
    ...sourceDraft.value,
    indexKeyId: sourceDraft.value.indexKeyId || undefined,
  };
  await runAction(
    async () => {
      const saved = await api.saveSource(draft, editingSourceId.value);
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
  const ok = await feedback.message.question({
    title: t("deleteSourceTitle"),
    content: t("deleteSourceConfirm", { name: src.name }),
  });
  if (!ok || !(await ensureSudo())) return;
  await runAction(
    async () => {
      await api.deleteSource(src.id);
    },
    t("sourceDeletedToast"),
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
    t("publisherTrustedToast"),
    false,
  );
}

async function removePublisher(keyId: string, name: string) {
  const ok = await feedback.message.question({
    title: t("removePublisherTitle"),
    content: t("removePublisherConfirm", { name }),
  });
  if (!ok || !(await ensureSudo())) return;
  await runAction(
    async () => {
      await api.deletePublisher(keyId);
    },
    t("publisherRemovedToast"),
    false,
  );
}

function formatSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KiB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MiB`;
}

function notifySideloadFile(filePath: unknown) {
  if (typeof filePath === "string" && filePath.trim()) {
    void feedback.tip.info(t("fromMistyBerryFileToast", { path: filePath }));
  }
}

const stopIntent = props.client.intents.onReceive((envelope) => {
  if (envelope.intent === "sideload-mbpkg") {
    uploadOpen.value = true;
    if (
      envelope.payload &&
      typeof envelope.payload === "object" &&
      "filePath" in envelope.payload
    ) {
      notifySideloadFile((envelope.payload as { filePath?: unknown }).filePath);
    }
  }
});

const stopWindowOpened = props.client.onWindowOpened((params) => {
  if (params?.intent === "sideload-mbpkg") {
    uploadOpen.value = true;
  }
  notifySideloadFile(params?.filePath);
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
      closeUpload();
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
  if (props.context.params?.intent === "sideload-mbpkg") {
    uploadOpen.value = true;
  }
  notifySideloadFile(props.context.params?.filePath);
  void load();
});

onBeforeUnmount(() => {
  stopIntent();
  stopWindowOpened();
  stopNavigation();
});
</script>

<template>
  <main class="store-shell" data-testid="package-manager">
    <AppSidebarLayout
      v-model="activeTab"
      :items="navItems"
      :loading="loading.visible.value"
      :loading-text="loading.text.value"
      :aria-label="t('navigation')"
      :content-padding="false"
      persistence-key="mistyberry-store.sidebar"
    >
      <template #toolbar>
        <div class="store-stage">
          <div class="store-toolbar">
            <SearchBox
              v-model="query"
              class="store-search-box"
              :placeholder="searchPlaceholder"
              :aria-label="searchPlaceholder"
            />
            <div class="store-toolbar-actions">
              <button
                type="button"
                class="button"
                :disabled="loading.isLoading.value || busy"
                @click="load"
              >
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
                :disabled="busy"
                @click="publisherModalOpen = true"
              >
                <KeyRound :size="14" />{{ t("trustKeyBtn") }}
              </button>
              <button
                v-if="canManage"
                type="button"
                class="button"
                :class="{ primary: activeTab !== 'updates' }"
                :disabled="disabled"
                @click="uploadOpen = true"
              >
                <Upload :size="14" />{{ t("upload") }}
              </button>
            </div>
          </div>
          <PackageQueue
            ref="queue"
            v-model:busy="busy"
            v-model:reviewing="reviewing"
            :api="api"
            :client="client"
            :overview="overview"
            :can-manage="canManage && preferencesReady"
            :account-id="context.accountId"
            :authorize="ensureSudo"
            :refresh="refreshAfterInstall"
            :format-size="formatSize"
            :history="catalog.history"
          />
        </div>
      </template>

      <section
        v-if="activeTab === 'installed' || activeTab === 'updates'"
        :id="`store-panel-${activeTab}`"
        class="store-body"
      >
        <div
          v-if="selectedInstalled && (activeTab === 'installed' || selectedUpdate)"
          class="store-detail"
        >
          <div class="detail-head">
            <button type="button" class="button" @click="selectedAppId = null">
              {{ t("backToList") }}
            </button>
            <div class="detail-title">
              <AppIcon
                :app-id="selectedInstalled.appId"
                :name="selectedInstalled.icon"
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
                <Download :size="14" />{{
                  t("updateToVersion", { version: selectedUpdate.version })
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
                :disabled="disabled || locked(selectedInstalled.appId)"
                @click="rollbackFactory(selectedInstalled)"
              >
                <RotateCcw :size="14" />{{
                  t("rollbackBaselineBtn", { version: selectedInstalled.factoryVersion })
                }}
              </button>
              <button
                type="button"
                class="button"
                :disabled="busy"
                @click="toggleEnabled(selectedInstalled)"
              >
                {{ t(selectedInstalled.enabled ? "disableAction" : "enableAction") }}
              </button>
              <button
                v-if="selectedInstalled.canUninstall"
                type="button"
                class="button danger"
                :disabled="busy"
                @click="uninstall(selectedInstalled)"
              >
                <Trash2 :size="14" />{{ t("uninstallAction") }}
              </button>
              <span v-else class="pill system protected-tag">
                {{ t("protectedSystemTag") }}
              </span>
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
            :disabled="disabled"
            @review="installFromCatalog"
          />

          <div class="detail-grid">
            <section class="panel">
              <h3>{{ t("runtimeSectionTitle") }}</h3>
              <dl class="kv">
                <dt>{{ t("kind") }}</dt>
                <dd>
                  {{
                    t(
                      selectedInstalled.isSystemPackage
                        ? selectedInstalled.hasBackend
                          ? "typeSystemFullstack"
                          : "typeSystemT0"
                        : selectedInstalled.hasBackend
                          ? "typeExtFullstack"
                          : "typeExtWebOnly",
                    )
                  }}
                </dd>
                <dt>{{ t("status") }}</dt>
                <dd>
                  {{ selectedInstalled.runtimeState
                  }}<template v-if="selectedInstalled.pid">
                    (PID {{ selectedInstalled.pid }})</template
                  >
                </dd>
                <template v-if="selectedInstalled.factoryVersion">
                  <dt>{{ t("factoryBaselineLabel") }}</dt>
                  <dd>v{{ selectedInstalled.factoryVersion }}</dd>
                </template>
                <dt>{{ t("publisher") }}</dt>
                <dd>
                  {{ selectedInstalled.publisherName }} ({{ selectedInstalled.publisherKeyId }})
                </dd>
                <template v-if="selectedInstalled.hasBackend">
                  <dt>{{ t("idleTimeoutLabel") }}</dt>
                  <dd>
                    {{
                      t("idleTimeoutSecondsValue", {
                        seconds: selectedInstalled.idleTimeoutSeconds,
                      })
                    }}
                  </dd>
                </template>
              </dl>
              <div v-if="selectedInstalled.hasBackend" class="runtime-buttons">
                <button
                  type="button"
                  class="button"
                  :disabled="busy"
                  @click="controlRuntime(selectedInstalled, 'wake')"
                >
                  <Play :size="14" />{{ t("wakeAction") }}
                </button>
                <button
                  type="button"
                  class="button"
                  :disabled="busy"
                  @click="controlRuntime(selectedInstalled, 'restart')"
                >
                  <RotateCcw :size="14" />{{ t("restartAction") }}
                </button>
                <button
                  type="button"
                  class="button"
                  :disabled="busy"
                  @click="controlRuntime(selectedInstalled, 'stop')"
                >
                  <Square :size="14" />{{ t("stopAction") }}
                </button>
              </div>
            </section>

            <section class="panel">
              <h3>{{ t("capabilitiesSectionTitle") }}</h3>
              <div v-if="!selectedInstalled.requestedCapabilities.length" class="muted">
                {{ t("noSensitiveCapabilities") }}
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
                {{ t("saveCapabilityGrants") }}
              </button>
            </section>

            <section class="panel panel-wide">
              <h3>{{ t("aptDependenciesSectionTitle") }}</h3>
              <div v-if="!selectedInstalled.aptDependencies.length" class="muted">
                {{ t("noExternalAptDeps") }}
              </div>
              <table v-else class="mini-table">
                <thead>
                  <tr>
                    <th>{{ t("colPackage") }}</th>
                    <th>{{ t("colMinVersion") }}</th>
                    <th>{{ t("colInstalledVersion") }}</th>
                    <th>{{ t("status") }}</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="dep in selectedInstalled.aptDependencies" :key="dep.package">
                    <td>{{ dep.package }}</td>
                    <td>{{ dep.minVersion || t("anyShort") }}</td>
                    <td>{{ dep.installedVersion || t("notInstalled") }}</td>
                    <td :class="dep.satisfied ? 'ok-text' : 'warn-text'">
                      {{ t(dep.satisfied ? "depSatisfied" : "depMissingOrOld") }}
                    </td>
                  </tr>
                </tbody>
              </table>
            </section>

            <section
              v-if="selectedInstalled.widgets.length || selectedInstalled.fileHandlers.length"
              class="panel panel-wide"
            >
              <h3>{{ t("desktopExtensionsSectionTitle") }}</h3>
              <p v-if="selectedInstalled.widgets.length" class="muted">
                {{
                  t("widgetsList", {
                    items: selectedInstalled.widgets.map((w) => w.name).join(", "),
                  })
                }}
              </p>
              <p v-if="selectedInstalled.fileHandlers.length" class="muted">
                {{
                  t("fileHandlersList", {
                    items: selectedInstalled.fileHandlers.map((h) => h.name).join(", "),
                  })
                }}
              </p>
            </section>
          </div>
        </div>

        <template v-else>
          <div v-if="activeTab === 'installed' || visibleUpdates.length" class="filter-pills">
            <div
              v-if="activeTab === 'installed'"
              class="installed-filters"
              role="group"
              :aria-label="t('filterInstalledAria')"
            >
              <button
                type="button"
                class="filter-pill"
                :aria-pressed="installedFilter === 'all'"
                @click="installedFilter = 'all'"
              >
                {{ t("filterAll", { count: overview.installed.length }) }}
              </button>
              <button
                type="button"
                class="filter-pill"
                :aria-pressed="installedFilter === 'system'"
                @click="installedFilter = 'system'"
              >
                {{ t("filterSystem", { count: systemCount }) }}
              </button>
              <button
                type="button"
                class="filter-pill"
                :aria-pressed="installedFilter === 'extension'"
                @click="installedFilter = 'extension'"
              >
                {{ t("filterExtension", { count: extensionCount }) }}
              </button>
            </div>
            <span v-else class="update-size">{{ t("updateSize") }} · {{ updateSize }}</span>
            <button
              v-if="canManage && visibleUpdates.length"
              type="button"
              class="button primary upgrade-all"
              :disabled="disabled"
              @click="queue?.review(visibleUpdates)"
            >
              <Download :size="14" /> {{ t("updateAll") }} ({{ visibleUpdates.length }})
            </button>
          </div>

          <EmptyState
            v-if="activeTab === 'updates' && !filteredInstalled.length"
            v-show="overviewReady"
            :icon="updatableApps.length ? 'lucide:search' : 'lucide:package-check'"
            :title="t(updatableApps.length ? 'noMatch' : 'updatesEmpty')"
          />

          <EmptyState
            v-else-if="!filteredInstalled.length"
            icon="lucide:package-open"
            :title="t('emptyInstalledTitle')"
            :description="t('emptyInstalledDesc')"
          />

          <div v-else class="card-grid">
            <article
              v-for="{ item, update } in filteredInstalled"
              :key="item.appId"
              class="pkg-card"
              tabindex="0"
              role="button"
              @keydown.enter="selectInstalled(item)"
              @keydown.space.prevent="selectInstalled(item)"
              @click="selectInstalled(item)"
            >
              <div class="pkg-card-head">
                <div class="pkg-card-identity">
                  <AppIcon :app-id="item.appId" :name="item.icon" :size="30" />
                  <div class="pkg-card-title">
                    <strong>{{ item.name }}</strong>
                    <small>{{ item.appId }} · v{{ item.activeVersion }}</small>
                  </div>
                </div>
                <div class="head-pills">
                  <span v-if="item.isSystemPackage" class="pill system">{{
                    t("systemShort")
                  }}</span>
                  <span v-if="locked(item.appId)" class="pill muted">{{ t("locked") }}</span>
                  <span v-if="update" class="pill update">
                    {{ t("updatableBadge", { version: update.version }) }}
                  </span>
                  <span class="pill" :class="item.enabled ? 'ok' : 'muted'">{{
                    t(item.enabled ? "enabled" : "disabled")
                  }}</span>
                </div>
              </div>
              <p>{{ item.description }}</p>
              <footer v-if="activeTab === 'updates' && update" class="update-source">
                <span>{{ update.sourceName }}</span>
                <span>{{ formatSize(update.sizeBytes) }}</span>
              </footer>
              <footer v-else>
                <span>{{
                  item.hasBackend
                    ? t("backendStateFooter", { state: item.runtimeState })
                    : t(item.isSystemPackage ? "protectedSystemFooter" : "webOnlyFooter")
                }}</span>
                <span>{{
                  t("extensionsSummaryFooter", {
                    widgets: item.widgets.length,
                    handlers: item.fileHandlers.length,
                  })
                }}</span>
              </footer>
            </article>
          </div>
        </template>
      </section>

      <section v-else-if="activeTab === 'catalog'" id="store-panel-catalog" class="store-body">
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

        <EmptyState
          v-if="!filteredCatalog.length"
          icon="lucide:package-open"
          :title="query.trim() ? t('noMatch') : t('empty')"
          :description="query.trim() ? undefined : t('emptyHelp')"
        />

        <div v-else class="card-grid">
          <article
            v-for="pkg in visibleCatalog"
            :key="`${pkg.sourceId}:${pkg.appId}:${pkg.publisherKeyId}`"
            class="pkg-card"
          >
            <div class="pkg-card-head">
              <div class="pkg-card-identity">
                <CatalogIcon :pkg="pkg" />
                <div class="pkg-card-title">
                  <strong>{{ pkg.name }}</strong>
                  <small>{{ pkg.appId }} · v{{ pkg.version }} · {{ pkg.sourceName }}</small>
                </div>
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
              <span v-else-if="!pkg.action" class="pill muted">
                {{ t("installed") }} v{{ pkg.installedVersion }}
              </span>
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

      <section v-else-if="activeTab === 'sources'" id="store-panel-sources" class="store-body">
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

        <EmptyState
          v-if="!filteredSources.length"
          icon="lucide:globe"
          :title="t('emptySourcesTitle')"
        />

        <table v-else class="mini-table source-table">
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
                {{ t(src.kind === "http" ? "remote" : "local") }}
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
                  <small v-if="src.indexExpiresAtMs">
                    {{ t("expires") }} {{ formatDesktopDateTime(src.indexExpiresAtMs) }}
                  </small>
                </div>
              </td>
              <td>
                <div class="table-row-actions">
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
                </div>
              </td>
            </tr>
          </tbody>
        </table>
      </section>

      <section v-else id="store-panel-publishers" class="store-body">
        <EmptyState
          v-if="!filteredPublishers.length"
          icon="lucide:shield-check"
          :title="t('emptyPublishersTitle')"
        />

        <table v-else class="mini-table">
          <thead>
            <tr>
              <th>{{ t("publisher") }}</th>
              <th>{{ t("keyFingerprintCol") }}</th>
              <th>{{ t("kind") }}</th>
              <th>{{ t("actions") }}</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="pub in filteredPublishers" :key="pub.keyId">
              <td>
                <strong>{{ pub.name }}</strong>
              </td>
              <td class="mono">{{ pub.keyId }}</td>
              <td>{{ t(pub.isBuiltin ? "builtin" : "customType") }}</td>
              <td>
                <div class="table-row-actions">
                  <button
                    v-if="!pub.isBuiltin && canManage"
                    type="button"
                    class="table-row-action danger"
                    :disabled="busy"
                    @click="removePublisher(pub.keyId, pub.name)"
                  >
                    {{ t("removeShort") }}
                  </button>
                </div>
              </td>
            </tr>
          </tbody>
        </table>
      </section>
    </AppSidebarLayout>

    <FormModal
      :open="uploadOpen"
      :title="t('uploadModalTitle')"
      :busy="busy"
      :busy-text="t('working')"
      :confirm-disabled="disabled || !preflight?.signatureTrusted || !uploadDecision?.action"
      :confirm-text="t(uploadDecision?.action === 'downgrade' ? 'approveDowngrade' : 'approve')"
      @cancel="closeUpload"
      @reset="resetUpload"
      @confirm="confirmUploadInstall"
    >
      <div class="modal-stack">
        <label class="file-picker">
          <span>{{ t("chooseSignedMbpkg") }}</span>
          <input
            ref="fileInput"
            type="file"
            accept=".mbpkg"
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
            <span v-if="preflight.isSystemPackage" class="pill system">{{ t("system") }}</span>
            <span class="pill" :class="preflight.signatureTrusted ? 'ok' : 'warn'">
              {{ t(preflight.signatureTrusted ? "trustedSignatureTag" : "unknownPublisherTag") }}
            </span>
          </div>
          <p class="muted">{{ preflight.description }}</p>
          <span v-if="uploadDecision?.blocked" class="sync-warning">{{
            t(uploadDecision.blocked)
          }}</span>
          <span v-if="uploadDecision?.action === 'downgrade'" class="sync-warning">{{
            t("downgradeWarning")
          }}</span>
          <PackageChanges v-model="preflightGrants" :pkg="preflight" :app="preflightApp" />
          <div v-if="preflight.aptDependencies.length" class="apt-section">
            <strong>{{ t("aptCheckTitle") }}</strong>
            <SquareSwitch v-model="autoInstallApt" :label="t('autoInstallAptLabel')" />
            <ul class="apt-list">
              <li v-for="dep in preflight.aptDependencies" :key="dep.package">
                <span>{{ dep.package }} {{ dep.minVersion ? `>= ${dep.minVersion}` : "" }}</span>
                <span :class="dep.satisfied ? 'ok-text' : 'warn-text'">
                  {{
                    dep.satisfied
                      ? t("depSatisfiedWithVer", { version: dep.installedVersion ?? "" })
                      : t("depPending")
                  }}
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
                : '/srv/mistyberry/packages'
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
          <small class="source-hint">
            {{ t("keyHint") }} {{ existingPin ? t("removePin") : "" }}
          </small>
        </label>
        <SquareSwitch v-model="sourceDraft.enabled" :label="t('enable')" />
      </div>
    </FormModal>

    <FormModal
      :open="publisherModalOpen"
      :title="t('trustPublisherModalTitle')"
      :busy="busy"
      :busy-text="t('working')"
      :maximizable="false"
      :confirm-text="t('trustKeyBtn')"
      @cancel="publisherModalOpen = false"
      @reset="publisherDraft = { name: '', publicKeyPem: '' }"
      @confirm="submitPublisher"
    >
      <div class="modal-stack">
        <label class="field">
          <span>{{ t("publisherNameLabel") }}</span>
          <input v-model.trim="publisherDraft.name" required />
        </label>
        <label class="field">
          <span>{{ t("ecdsaPublicKeyPemLabel") }}</span>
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
  width: 100%;
  height: 100%;
  min-height: 0;
  background: var(--canvas);
  color: var(--text);
  font-size: 13px;
}

.store-stage {
  width: 100%;
  min-width: 0;
}

.store-toolbar {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
}

.store-search-box {
  flex: 1 1 220px;
  max-width: 340px;
}

.store-toolbar-actions {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
  margin-left: auto;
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
  padding: 4px 8px;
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
  flex: 1 1 auto;
  min-height: 0;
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
  transition: border-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease);
}

.pkg-card:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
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

.pkg-card-head,
.pkg-card-identity {
  display: flex;
  align-items: center;
  gap: 8px 10px;
}

.pkg-card-head {
  flex-wrap: wrap;
}

.pkg-card-identity {
  flex: 1 1 auto;
  min-width: 0;
}

.pkg-card-head small {
  display: block;
  color: var(--text-muted);
}

.pkg-card-title {
  min-width: 0;
  overflow-wrap: anywhere;
}

.head-pills {
  display: flex;
  flex-wrap: wrap;
  min-width: 0;
  gap: 4px;
}

.head-pills .pill {
  max-width: 100%;
  white-space: normal;
  overflow-wrap: anywhere;
}

.update-size {
  color: var(--text-muted);
  font-variant-numeric: tabular-nums;
}

.upgrade-all {
  margin-left: auto;
}

.update-source {
  overflow-wrap: anywhere;
}

.installed-filters,
.filter-pills {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
}
.filter-pills {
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
  transition:
    background-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease),
    border-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease),
    color var(--motion-fast, 120ms) var(--motion-ease-standard, ease);
}

.filter-pill:hover:not(:disabled) {
  background: var(--control-hover);
  color: var(--text);
}

.filter-pill:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}

.filter-pill[aria-pressed="true"] {
  border-color: var(--accent-border);
  background: var(--accent-soft);
  color: var(--accent-text);
  font-weight: 600;
}

.pill.system {
  background: var(--accent-soft);
  color: var(--accent-text);
}

.pill.update {
  background: var(--accent-soft);
  color: var(--accent-text);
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
  background: var(--surface-subtle);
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

@media (max-width: 720px) {
  .detail-grid {
    grid-template-columns: minmax(0, 1fr);
  }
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
  font-weight: 600;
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
  flex-wrap: wrap;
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
  flex: none;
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

.mini-table th {
  color: var(--text-muted);
  font-weight: 600;
}

.mono {
  font-family: var(--font-mono);
  font-size: 12px;
}

.modal-stack {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.file-picker {
  display: flex;
  flex-direction: column;
  gap: 6px;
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
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
  color: var(--text);
  font: inherit;
}

.field input:focus-visible,
.field select:focus-visible,
.field textarea:focus-visible {
  outline: none;
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}

.preflight-box {
  padding: 12px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface-muted);
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.preflight-head {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
}

.apt-section {
  display: flex;
  flex-direction: column;
  gap: 6px;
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
  color: var(--success);
}

.warn-text {
  color: var(--warning);
}

.muted {
  color: var(--text-muted);
}
</style>
