<script setup lang="ts">
import { computed, onMounted, ref, watch } from "vue";
import {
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
  type StoreCatalogPackageDto,
} from "./api";
import { validatePackageFile } from "./fileValidation";

const props = defineProps<{
  apps?: readonly AppManifest[];
  initialIntent?: string;
  initialFilePath?: string;
}>();
const emit = defineEmits<{ dirty: [value: boolean]; catalogChanged: [] }>();

const auth = useAuthStore();
const feedback = useDesktopFeedbackStore();
const sudo = useSudoStore();

type Tab = "installed" | "catalog" | "sources" | "publishers";
const activeTab = ref<Tab>("installed");
const loading = ref(false);
const busy = ref(false);
const error = ref("");
const notice = ref("");
const query = ref("");

const overview = ref<AppStoreOverviewDto>({
  installed: [],
  catalog: [],
  publishers: [],
  sources: [],
});
const selectedAppId = ref<string | null>(null);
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

const canManage = computed(
  () => auth.isHighestAdministrator || auth.permissions.includes("desktop.package/manage"),
);

const filteredInstalled = computed(() => {
  const term = query.value.trim().toLowerCase();
  if (!term) return overview.value.installed;
  return overview.value.installed.filter((a) =>
    `${a.name} ${a.appId} ${a.description}`.toLowerCase().includes(term),
  );
});

const filteredCatalog = computed(() => {
  const term = query.value.trim().toLowerCase();
  if (!term) return overview.value.catalog;
  return overview.value.catalog.filter((p) =>
    `${p.name} ${p.appId} ${p.description} ${p.sourceName}`.toLowerCase().includes(term),
  );
});

watch([uploadOpen, sourceModalOpen, publisherModalOpen, busy], (vals) =>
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
  } catch (err) {
    error.value = err instanceof Error ? err.message : "无法读取软件中心数据";
  } finally {
    loading.value = false;
  }
}

async function ensureSudo(): Promise<boolean> {
  try {
    const next = await sudo.requestElevation({
      appName: "软件中心",
      reason: "软件中心安装与系统依赖管理",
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

async function onFileSelected(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  if (!file) return;
  const invalid = validatePackageFile(file);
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
    const result = await packageStoreApi.preflight(b64);
    preflight.value = result;
    preflightGrants.value = [...result.capabilities];
  } catch (err) {
    error.value = err instanceof Error ? err.message : "软件包预检失败";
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
      await packageStoreApi.installUpload({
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
    "软件包已验签安装并同步到桌面",
    true,
  );
}

async function installFromCatalog(pkg: StoreCatalogPackageDto) {
  if (!(await ensureSudo())) return;
  await runAction(
    async () => {
      await packageStoreApi.installSource({
        sourceId: pkg.sourceId,
        appId: pkg.appId,
        version: pkg.version,
        grantedCapabilities: [...pkg.capabilities],
        autoInstallAptDependencies: true,
      });
      activeTab.value = "installed";
    },
    `已安装 ${pkg.name} (${pkg.version})`,
    true,
  );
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
      await packageStoreApi.saveSource(sourceDraft.value, editingSourceId.value);
      sourceModalOpen.value = false;
    },
    "软件源已保存",
    false,
  );
}

async function refreshSource(src: PackageSourceDto) {
  if (!(await ensureSudo())) return;
  await runAction(
    async () => {
      await packageStoreApi.refreshSource(src.id);
    },
    `已刷新包源「${src.name}」`,
    false,
  );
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
    <nav class="store-tabs" aria-label="软件中心视图">
      <button
        type="button"
        :aria-pressed="activeTab === 'installed'"
        @click="activeTab = 'installed'"
      >
        <Package :size="14" />已安装 ({{ overview.installed.length }})
      </button>
      <button type="button" :aria-pressed="activeTab === 'catalog'" @click="activeTab = 'catalog'">
        <Download :size="14" />软件仓库 ({{ overview.catalog.length }})
      </button>
      <button type="button" :aria-pressed="activeTab === 'sources'" @click="activeTab = 'sources'">
        <Globe :size="14" />包源管理 ({{ overview.sources.length }})
      </button>
      <button
        type="button"
        :aria-pressed="activeTab === 'publishers'"
        @click="activeTab = 'publishers'"
      >
        <ShieldCheck :size="14" />受信任发布者 ({{ overview.publishers.length }})
      </button>
    </nav>

    <header class="store-toolbar">
      <div class="store-search">
        <Search :size="14" />
        <input v-model="query" placeholder="搜索软件名称、ID 或描述" aria-label="搜索软件" />
      </div>
      <div class="store-toolbar-actions">
        <button type="button" class="button" :disabled="loading" @click="load">
          <RefreshCw :size="14" />刷新
        </button>
        <button
          v-if="canManage && activeTab === 'sources'"
          type="button"
          class="button primary"
          @click="openNewSource"
        >
          <Plus :size="14" />添加包源
        </button>
        <button
          v-if="canManage && activeTab === 'publishers'"
          type="button"
          class="button primary"
          @click="publisherModalOpen = true"
        >
          <KeyRound :size="14" />信任公钥
        </button>
        <button v-if="canManage" type="button" class="button primary" @click="uploadOpen = true">
          <Upload :size="14" />本地安装 .hpkg
        </button>
      </div>
    </header>

    <p v-if="error" class="store-banner error" role="alert">{{ error }}</p>
    <p v-else-if="notice" class="store-banner ok" role="status">{{ notice }}</p>
    <p v-if="props.initialFilePath" class="store-banner info">
      来自 Harbor File 的软件包：{{ props.initialFilePath }}（请在本地安装弹窗中选择上传）
    </p>

    <section v-if="activeTab === 'installed'" class="store-body">
      <div v-if="selectedInstalled" class="store-detail">
        <div class="detail-head">
          <button type="button" class="button" @click="selectedAppId = null">← 返回列表</button>
          <div class="detail-title">
            <AppIcon :name="selectedInstalled.icon" :size="28" />
            <div>
              <strong>{{ selectedInstalled.name }}</strong>
              <small>{{ selectedInstalled.appId }} · v{{ selectedInstalled.activeVersion }}</small>
            </div>
          </div>
          <div class="detail-actions">
            <button
              type="button"
              class="button"
              :disabled="busy"
              @click="toggleEnabled(selectedInstalled)"
            >
              {{ selectedInstalled.enabled ? "停用" : "启用" }}
            </button>
            <button
              type="button"
              class="button danger"
              :disabled="busy"
              @click="uninstall(selectedInstalled)"
            >
              <Trash2 :size="14" />卸载
            </button>
          </div>
        </div>
        <p class="detail-desc">{{ selectedInstalled.description }}</p>

        <div class="detail-grid">
          <section class="panel">
            <h3>运行状态</h3>
            <dl class="kv">
              <dt>类型</dt>
              <dd>{{ selectedInstalled.hasBackend ? "全栈软件 (前后端)" : "纯前端沙箱" }}</dd>
              <dt>状态</dt>
              <dd>
                {{ selectedInstalled.runtimeState
                }}<template v-if="selectedInstalled.pid">
                  (PID {{ selectedInstalled.pid }})</template
                >
              </dd>
              <dt>发布者</dt>
              <dd>
                {{ selectedInstalled.publisherName }} ({{ selectedInstalled.publisherKeyId }})
              </dd>
              <dt>休眠超时</dt>
              <dd>{{ selectedInstalled.idleTimeoutSeconds }} 秒</dd>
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

      <div v-else-if="!filteredInstalled.length" class="store-empty">
        <PackageOpen :size="38" />
        <strong>暂无已安装的 .hpkg 软件包</strong>
        <span>可切换至「软件仓库」一键安装，或上传本地 .hpkg 包。</span>
      </div>

      <div v-else class="card-grid">
        <article
          v-for="item in filteredInstalled"
          :key="item.appId"
          class="pkg-card"
          @click="selectInstalled(item)"
        >
          <div class="pkg-card-head">
            <AppIcon :name="item.icon" :size="30" />
            <div>
              <strong>{{ item.name }}</strong>
              <small>{{ item.appId }} · v{{ item.activeVersion }}</small>
            </div>
            <span class="pill" :class="item.enabled ? 'ok' : 'muted'">{{
              item.enabled ? "已启用" : "已停用"
            }}</span>
          </div>
          <p>{{ item.description }}</p>
          <footer>
            <span>{{ item.hasBackend ? `后端: ${item.runtimeState}` : "纯前端" }}</span>
            <span>{{ item.widgets.length }} 小组件 · {{ item.fileHandlers.length }} 关联</span>
          </footer>
        </article>
      </div>
    </section>

    <section v-else-if="activeTab === 'catalog'" class="store-body">
      <div v-if="!filteredCatalog.length" class="store-empty">
        <PackageOpen :size="38" />
        <strong>软件仓库暂无可用包</strong>
        <span>请确认包源已启用并同步，或向本地包源目录放入 .hpkg 文件。</span>
      </div>
      <div v-else class="card-grid">
        <article
          v-for="pkg in filteredCatalog"
          :key="`${pkg.sourceId}:${pkg.appId}:${pkg.version}`"
          class="pkg-card"
        >
          <div class="pkg-card-head">
            <AppIcon :name="pkg.icon" :size="30" />
            <div>
              <strong>{{ pkg.name }}</strong>
              <small>{{ pkg.appId }} · v{{ pkg.version }} · {{ pkg.sourceName }}</small>
            </div>
            <span class="pill" :class="pkg.signatureTrusted ? 'ok' : 'warn'">
              {{ pkg.signatureTrusted ? "已验签" : "未信任" }}
            </span>
          </div>
          <p>{{ pkg.description }}</p>
          <footer>
            <span>{{ formatSize(pkg.sizeBytes) }}</span>
            <button
              type="button"
              class="button primary"
              :disabled="busy || !canManage || !pkg.signatureTrusted"
              @click="installFromCatalog(pkg)"
            >
              <Download :size="14" />{{
                pkg.installedVersion === pkg.version
                  ? "重装"
                  : pkg.installedVersion
                    ? "升级"
                    : "安装"
              }}
            </button>
          </footer>
        </article>
      </div>
    </section>

    <section v-else-if="activeTab === 'sources'" class="store-body">
      <table class="mini-table">
        <thead>
          <tr>
            <th>名称</th>
            <th>类型</th>
            <th>地址</th>
            <th>包数量</th>
            <th>状态</th>
            <th>操作</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="src in overview.sources" :key="src.id">
            <td>
              <strong>{{ src.name }}</strong>
              <span v-if="src.isBuiltin" class="pill muted">内置</span>
            </td>
            <td>
              <HardDrive v-if="src.kind === 'local'" :size="14" /><Globe v-else :size="14" />
              {{ src.kind }}
            </td>
            <td class="mono">{{ src.url }}</td>
            <td>{{ src.packageCount }}</td>
            <td>
              {{ src.lastError ? `异常: ${src.lastError}` : src.enabled ? "已启用" : "已停用" }}
            </td>
            <td class="table-row-actions">
              <button
                type="button"
                class="table-row-action"
                :disabled="busy"
                @click="refreshSource(src)"
              >
                刷新
              </button>
              <button
                v-if="!src.isBuiltin && canManage"
                type="button"
                class="table-row-action"
                :disabled="busy"
                @click="openEditSource(src)"
              >
                编辑
              </button>
              <button
                v-if="!src.isBuiltin && canManage"
                type="button"
                class="table-row-action danger"
                :disabled="busy"
                @click="deleteSource(src)"
              >
                删除
              </button>
            </td>
          </tr>
        </tbody>
      </table>
    </section>

    <section v-else class="store-body">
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
          <tr v-for="pub in overview.publishers" :key="pub.keyId">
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

    <FormModal
      :open="uploadOpen"
      title="安装本地 .hpkg 软件包"
      :busy="busy"
      :confirm-disabled="!preflight || !preflight.signatureTrusted"
      confirm-text="确认并安装"
      @cancel="uploadOpen = false"
      @reset="
        preflight = null;
        uploadFile = null;
      "
      @confirm="confirmUploadInstall"
    >
      <div class="modal-stack">
        <label class="file-picker">
          <span>选择已签名的 .hpkg 文件</span>
          <input type="file" accept=".hpkg" @change="onFileSelected" />
        </label>
        <div v-if="preflight" class="preflight-box">
          <div class="preflight-head">
            <CheckCircle2 v-if="preflight.signatureTrusted" :size="16" class="ok-text" />
            <AlertTriangle v-else :size="16" class="warn-text" />
            <strong>{{ preflight.name }} ({{ preflight.appId }} v{{ preflight.version }})</strong>
            <span class="pill" :class="preflight.signatureTrusted ? 'ok' : 'warn'">
              {{ preflight.signatureTrusted ? "签名可信" : "未知发布者" }}
            </span>
          </div>
          <p class="muted">{{ preflight.description }}</p>
          <div v-if="preflight.capabilities.length">
            <strong>申请的系统能力</strong>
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
      :title="editingSourceId ? '编辑包源' : '添加包源'"
      :busy="busy"
      :maximizable="false"
      confirm-text="保存"
      @cancel="sourceModalOpen = false"
      @reset="sourceModalOpen = false"
      @confirm="submitSource"
    >
      <div class="modal-stack">
        <label class="field"><span>名称</span><input v-model="sourceDraft.name" required /></label>
        <label class="field">
          <span>类型</span>
          <select v-model="sourceDraft.kind">
            <option value="http">HTTP/HTTPS JSON 索引</option>
            <option value="local">本地目录</option>
          </select>
        </label>
        <label class="field"><span>地址</span><input v-model="sourceDraft.url" required /></label>
        <label class="cap-row"
          ><input v-model="sourceDraft.enabled" type="checkbox" /><span>启用此包源</span></label
        >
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
  display: flex;
  flex-direction: column;
  height: 100%;
  background: var(--bg);
  color: var(--text);
  font-size: 13px;
}
.store-tabs {
  display: flex;
  gap: 6px;
  padding: 10px 16px 0;
  border-bottom: 1px solid var(--border);
  background: var(--surface);
}
.store-tabs button {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  height: 34px;
  padding: 0 12px;
  border: 0;
  border-bottom: 2px solid transparent;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
}
.store-tabs button[aria-pressed="true"] {
  color: var(--accent);
  border-bottom-color: var(--accent);
  font-weight: 600;
}
.store-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 10px 16px;
  border-bottom: 1px solid var(--border);
}
.store-search {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 240px;
  height: 32px;
  padding: 0 10px;
  border: 1px solid var(--border);
  border-radius: 6px;
  background: var(--surface);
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
  gap: 8px;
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
  grid-template-columns: repeat(auto-fill, minmax(290px, 1fr));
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
.pkg-card-head .pill {
  margin-left: auto;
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
