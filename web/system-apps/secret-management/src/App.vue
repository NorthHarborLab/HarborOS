<script setup lang="ts">
import type {
  DesktopSecretProtectionMode,
  DesktopSecretScope,
  DesktopSshCaSettings,
  DesktopUsbKeyStatus,
} from "@mistyberry/desktop-sdk";
import { useToastFeedback } from "@mistyberry/desktop-sdk/ui/useToastFeedback";
import FeedbackToast from "@mistyberry/desktop-sdk/ui/FeedbackToast.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import {
  ChevronRight,
  LockKeyhole,
  PanelLeftClose,
  PanelLeftOpen,
  Plus,
  RefreshCw,
  Search,
  Settings2,
  Usb,
  X,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref } from "vue";
import { desktop, secrets, readDirectory } from "./api";
import VaultModal from "./components/VaultModal.vue";
import VaultNavRail, { type VaultSection } from "./components/VaultNavRail.vue";
import ProtectionWorkspace from "./components/ProtectionWorkspace.vue";
import MfaModal from "./components/MfaModal.vue";
import SecretDetail from "./components/SecretDetail.vue";
import SecretEditorModal from "./components/SecretEditorModal.vue";
import FolderTree from "./components/FolderTree.vue";
import SshAccess from "./components/SshAccess.vue";
import { secretColumns, materialIcon, kindLabel, status } from "./definitions/columns";
import { EMPTY_JSON, PAGE_SIZE, RESOURCE } from "./definitions/constants";
import { secretErrorView } from "./definitions/errors";
import { parseSecretData } from "./definitions/secretData";
import type { SecretData, SecretDraft, SecretRow } from "./definitions/types";

const theme = bindModuleTheme(desktop);
const ready = ref(false);
const scope = ref<DesktopSecretScope>("personal");
const tpmReady = ref(false);
const activeProtectionMode = ref<DesktopSecretProtectionMode>("none");
const hasUsbKey = ref(false);
const usbKeyId = ref<string | undefined>();
const usbKeyLabel = ref<string | undefined>();
const hasMasterPassword = ref(false);
const canUseUsbKey = ref(true);
const canSetPassword = ref(false);
const mfaRequired = ref(false);
const usbDriver = ref<DesktopUsbKeyStatus | null>(null);
const prefix = ref("");

const { feedback, notice, dismiss } = useToastFeedback();
const error = feedback("error");
const success = feedback("success");
const saving = ref(false);
const editorOpen = ref(false);
const editorDirty = ref(false);
const mfaOpen = ref(false);

const actions = reactive({
  read: false,
  reveal: false,
  create: false,
  edit: false,
  delete: false,
  export: false,
  manageDevice: false,
  sshSettingsRead: false,
  sshSettingsEdit: false,
});

const mode = ref<"master" | "export" | "restore" | "rename" | "delete">();
const usbModalMode = ref<"bind" | "unlock" | "unbind" | "upgrade">();
const usbLabel = ref("我的随身加密U盘");
const usbPin = ref("");
const usbMfa = ref("");
const usbPassword = ref("");

const sshSettingsOpen = ref(false);
const sshSettings = reactive<DesktopSshCaSettings>({
  sshCaEnabled: true,
  sshDevDefaultTtlMinutes: 480,
  sshProdMaxTtlMinutes: 30,
  sshRequireApprovalAllEnvs: true,
  sshEnforceSourceAddress: true,
  sshAllowRootPrincipal: false,
});

const isServiceScope = computed(() => scope.value === "service");
const writable = computed(
  () =>
    tpmReady.value ||
    isServiceScope.value ||
    hasUsbKey.value ||
    hasMasterPassword.value ||
    canSetPassword.value,
);

const protectionLabel = computed(() => {
  if (isServiceScope.value) {
    return tpmReady.value ? "服务分区 · TPM 2.0" : "服务分区 · 宿主主密钥";
  }
  if (activeProtectionMode.value === "tpm2") return "TPM 2.0 硬件保护";
  if (activeProtectionMode.value === "usb-key") {
    return usbDriver.value?.unlocked
      ? `随身 U 盘已解锁${usbKeyLabel.value ? ` · ${usbKeyLabel.value}` : ""}`
      : `随身 U 盘保护（待解锁）${usbKeyLabel.value ? ` · ${usbKeyLabel.value}` : ""}`;
  }
  if (activeProtectionMode.value === "password") return "兜底主密码保护";
  return canSetPassword.value ? "待配置保护（推荐绑定随身 U 盘）" : "保护设备不可用";
});

const railProtectionLabel = computed(() => {
  if (isServiceScope.value) {
    return tpmReady.value ? "服务 · TPM 2.0" : "服务 · 宿主密钥";
  }
  if (activeProtectionMode.value === "tpm2") return "TPM 2.0 就绪";
  if (activeProtectionMode.value === "usb-key") {
    return usbDriver.value?.unlocked ? "U 盘已解锁" : "U 盘待解锁";
  }
  if (activeProtectionMode.value === "password") return "主密码保护";
  return canSetPassword.value ? "待配置保护" : "保护不可用";
});

const protectionTone = computed<"success" | "warning" | "danger">(() => {
  if (!writable.value) return "danger";
  if (isServiceScope.value || activeProtectionMode.value === "tpm2") return "success";
  if (activeProtectionMode.value === "usb-key") {
    return usbDriver.value?.unlocked ? "success" : "warning";
  }
  if (activeProtectionMode.value === "password") return "warning";
  return "danger";
});

const protectionIcon = computed<"tpm" | "usb" | "password" | "alert">(() => {
  if (tpmReady.value) return "tpm";
  if (hasUsbKey.value && !isServiceScope.value) return "usb";
  if (hasMasterPassword.value || isServiceScope.value) return "password";
  return "alert";
});

const editProtectionMode = ref<DesktopSecretProtectionMode>("tpm2");
const requireMaster = computed(
  () =>
    mode.value === "master" ||
    (mode.value === "restore" && !tpmReady.value && !hasUsbKey.value) ||
    ((mode.value === "export" || mode.value === "rename") && hasMasterPassword.value),
);

let unlock: ((value: string | undefined) => void) | undefined;
function requestMaster() {
  return new Promise<string | undefined>((resolve) => {
    unlock = resolve;
    mode.value = "master";
  });
}
function closeVault(password?: string) {
  mode.value = undefined;
  unlock?.(password);
  unlock = undefined;
}
async function vaultDone(path: string, message: string) {
  closeVault();
  success.value = message;
  await navigate(path);
  await refresh();
}

const draft = ref<SecretDraft>({ path: "", json: EMPTY_JSON });
const detail = ref<{ path: string; version: number; data: SecretData }>();
const deleteTarget = ref<SecretRow>();
type PendingTask =
  | { action: "reveal"; row: SecretRow; editAfterReveal: boolean }
  | { action: "update"; draft: SecretDraft };
const pending = ref<PendingTask>();
const activeSection = ref<VaultSection>("personal");
const navCollapsed = ref(false);
const sshAccessRef = ref<{ begin: () => void; reload: () => Promise<void> }>();
const isKeysSection = computed(
  () => activeSection.value === "personal" || activeSection.value === "service",
);
const folders = ref<string[]>([]);
const folderOpen = ref(false);
const folderName = ref("");
const hidden = ref(false);
const search = ref("");
const keyword = ref("");
const crumbs = computed(() =>
  prefix.value
    .split("/")
    .filter(Boolean)
    .map((name, index, all) => ({ name, path: all.slice(0, index + 1).join("/") })),
);

function modeBadge(rowMode?: DesktopSecretProtectionMode) {
  if (rowMode === "usb-key") return "随身U盘";
  if (rowMode === "password") return "主密码";
  if (rowMode === "host-key") return "宿主密钥";
  return "";
}

async function selectSection(next: VaultSection) {
  closeDetail();
  if (next === "personal" || next === "service") {
    const scopeChanged = scope.value !== next;
    activeSection.value = next;
    if (scopeChanged) {
      scope.value = next;
      prefix.value = "";
      keyword.value = "";
      search.value = "";
      await nextTick();
      await refresh();
    } else if (gridApi.isMounted) {
      await nextTick();
      await gridApi.query();
    }
    return;
  }
  activeSection.value = next;
}

function clearSearch() {
  search.value = "";
  applySearch();
}

async function refreshFolders() {
  const revision = securityRevision;
  const rows = await readDirectory("folders", scope.value);
  if (!disposed && securityRevision === revision && actions.read)
    folders.value = rows.filter((row) => row.isDirectory).map((row) => row.path);
}

async function addFolder() {
  if (saving.value || !actions.create) return;
  const name = folderName.value.trim();
  if (!name || name.includes("/") || name === "." || name === "..") {
    error.value = "请输入单个文件夹名称";
    return;
  }
  const path = prefix.value ? `${prefix.value}/${name}` : name;
  const revision = securityRevision;
  saving.value = true;
  try {
    await secrets.create(path, {}, { kind: "folder" }, undefined, scope.value);
    if (disposed || securityRevision !== revision) return;
    folderOpen.value = false;
    await refreshFolders();
    await navigate(path);
  } catch (e) {
    showError(e);
  } finally {
    saving.value = false;
  }
}

function applySearch() {
  keyword.value = search.value.trim();
  if (gridApi.isMounted) void gridApi.reload();
}

let disposed = false;
let securityRevision = 0;

const [Grid, gridApi] = useVbenVxeGrid<SecretRow>({
  permissionResource: RESOURCE,
  dataRefreshBlocked: () => saving.value || editorOpen.value || mfaOpen.value,
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridOptions: {
    columns: secretColumns(),
    height: "100%",
    pagerConfig: { enabled: true, pageSize: PAGE_SIZE },
    proxyConfig: { ajax: { query: loadPage } },
    cellConfig: { height: 52 },
    rowConfig: { keyField: "path", isHover: true },
    toolbarConfig: { enabled: false },
  },
});

async function loadPage({ page }: { page: { currentPage: number; pageSize: number } }) {
  try {
    const response = await secrets.list({
      prefix: prefix.value || undefined,
      view: "keys",
      scope: scope.value,
      search: keyword.value || undefined,
      offset: (page.currentPage - 1) * page.pageSize,
      limit: page.pageSize,
    });
    return { page: { total: response.total }, result: response.items };
  } catch (caught) {
    showError(caught);
    return { page: { total: 0 }, result: [] };
  }
}

function applyAccessState(access: Awaited<ReturnType<typeof secrets.access>>) {
  tpmReady.value = access.tpmReady;
  activeProtectionMode.value = access.activeProtectionMode;
  hasUsbKey.value = access.hasUsbKey;
  usbKeyId.value = access.usbKeyId ?? undefined;
  usbKeyLabel.value = access.usbKeyLabel ?? undefined;
  hasMasterPassword.value = access.hasMasterPassword;
  canUseUsbKey.value = access.canUseUsbKey;
  canSetPassword.value = access.canSetPassword;
  mfaRequired.value = access.mfaRequired;
}

async function refresh(): Promise<void> {
  try {
    const access = await secrets.access(scope.value);
    applyAccessState(access);
    usbDriver.value = await secrets.detectUsbKey();
    await refreshFolders();
    if (gridApi.isMounted) await gridApi.query();
  } catch (e) {
    tpmReady.value = false;
    showError(e);
  }
}

async function navigate(path: string): Promise<void> {
  closeDetail();
  keyword.value = "";
  search.value = "";
  prefix.value = path;
  await nextTick();
  if (gridApi.isMounted) await gridApi.reload();
}

function openCreate(): void {
  closeDetail();
  draft.value = { path: prefix.value ? `${prefix.value}/` : "", json: EMPTY_JSON };
  editorOpen.value = true;
}

async function ensureUsbUnlockedIfNeeded(rowMode?: DesktopSecretProtectionMode): Promise<boolean> {
  if (isServiceScope.value) return true;
  if (rowMode !== "usb-key") return true;
  if (usbDriver.value?.unlocked) return true;
  usbPin.value = "";
  usbModalMode.value = "unlock";
  return false;
}

function requestReveal(row: SecretRow, editAfterReveal = false): void {
  closeDetail();
  if (mfaRequired.value) {
    pending.value = { action: "reveal", row, editAfterReveal };
    mfaOpen.value = true;
  } else void reveal(row, undefined, editAfterReveal);
}

async function reveal(row: SecretRow, code?: string, editAfterReveal = false): Promise<void> {
  if (saving.value) return;
  if (!(await ensureUsbUnlockedIfNeeded(row.protectionMode))) return;
  const revision = securityRevision;
  saving.value = true;
  try {
    const needsMaster = !isServiceScope.value && row.protectionMode === "password";
    const master = needsMaster ? await requestMaster() : undefined;
    if (needsMaster && !master) return;
    const value = await secrets.reveal(row.path, code, master, scope.value);
    editProtectionMode.value = row.protectionMode;
    if (disposed || revision !== securityRevision || !actions.read || !actions.reveal) return;
    detail.value = { path: value.path, version: value.version, data: value.data };
    if (editAfterReveal && actions.edit) openEdit();
  } catch (caught) {
    if (disposed || revision !== securityRevision) return;
    const item = caught as { status?: number; code?: string };
    if (item.code === "usb_key_required") {
      usbPin.value = "";
      usbModalMode.value = "unlock";
    } else if (item.status === 428) {
      pending.value = { action: "reveal", row, editAfterReveal };
      mfaRequired.value = true;
      mfaOpen.value = true;
    } else if (item.status === 401 && item.code === "invalid-credentials") {
      pending.value = { action: "reveal", row, editAfterReveal };
      mfaOpen.value = true;
    }
    showError(caught);
  } finally {
    saving.value = false;
  }
}

function openEdit(): void {
  if (!detail.value) return;
  draft.value = {
    path: detail.value.path,
    version: detail.value.version,
    json: JSON.stringify(detail.value.data, null, 2),
  };
  editorOpen.value = true;
}

async function submitEditor(value: SecretDraft): Promise<void> {
  if (saving.value) return;
  const data = parseSecretData(value.json);
  if (value.version !== undefined && mfaRequired.value) {
    pending.value = { action: "update", draft: value };
    mfaOpen.value = true;
    return;
  }
  await save(value, data);
}

async function save(value: SecretDraft, data: SecretData, code?: string): Promise<void> {
  if (saving.value) return;
  const targetMode =
    value.version === undefined ? activeProtectionMode.value : editProtectionMode.value;
  if (!(await ensureUsbUnlockedIfNeeded(targetMode))) return;
  const revision = securityRevision;
  saving.value = true;
  try {
    const needPassword =
      !isServiceScope.value &&
      (value.version === undefined
        ? activeProtectionMode.value === "password" ||
          (!tpmReady.value && !hasUsbKey.value && canSetPassword.value)
        : editProtectionMode.value === "password");
    const master = needPassword ? await requestMaster() : undefined;
    if (needPassword && !master) return;
    if (value.version === undefined) {
      await secrets.create(value.path, data, value.material, master, scope.value);
    } else {
      await secrets.update(value.path, value.version, data, code, master, scope.value);
    }
    if (disposed || revision !== securityRevision) return;
    success.value = value.version === undefined ? "密钥已创建" : "密钥已更新";
    editorOpen.value = false;
    draft.value = { path: "", json: "" };
    closeDetail();
    await refresh();
  } catch (caught) {
    if (disposed || revision !== securityRevision) return;
    const item = caught as { status?: number; code?: string };
    if (item.code === "usb_key_required") {
      usbPin.value = "";
      usbModalMode.value = "unlock";
    } else if (value.version !== undefined && item.status === 428) {
      pending.value = { action: "update", draft: value };
      mfaRequired.value = true;
      mfaOpen.value = true;
    } else if (
      value.version !== undefined &&
      item.status === 401 &&
      item.code === "invalid-credentials"
    ) {
      pending.value = { action: "update", draft: value };
      mfaOpen.value = true;
    }
    showError(caught);
  } finally {
    saving.value = false;
  }
}

async function submitMfa(code: string): Promise<void> {
  if (saving.value) return;
  const task = pending.value;
  pending.value = undefined;
  mfaOpen.value = false;
  if (!task) return;
  if (task.action === "reveal") await reveal(task.row, code, task.editAfterReveal);
  else if (task.action === "update") {
    draft.value = task.draft;
    editorOpen.value = true;
    await save(task.draft, parseSecretData(task.draft.json), code);
  }
}

async function remove(): Promise<void> {
  if (saving.value) return;
  const row = deleteTarget.value;
  if (!row?.version) return;
  if (!(await ensureUsbUnlockedIfNeeded(row.protectionMode))) return;
  const revision = securityRevision;
  saving.value = true;
  try {
    const needPassword = !isServiceScope.value && row.protectionMode === "password";
    const master = needPassword ? await requestMaster() : undefined;
    if (needPassword && !master) return;
    await secrets.remove(row.path, row.version, master, scope.value);
    if (disposed || revision !== securityRevision || !actions.delete) return;
    success.value = "指定版本已软删除";
    deleteTarget.value = undefined;
    closeDetail();
    await refresh();
  } catch (caught) {
    if (disposed || revision !== securityRevision) return;
    showError(caught);
  } finally {
    saving.value = false;
  }
}

function openUsbModal(nextMode: "bind" | "unlock" | "unbind" | "upgrade") {
  usbPin.value = "";
  usbMfa.value = "";
  usbPassword.value = "";
  usbModalMode.value = nextMode;
}

async function submitUsbModal() {
  if (saving.value || !usbModalMode.value) return;
  saving.value = true;
  try {
    if (usbModalMode.value === "bind") {
      const updated = await secrets.initAndBindUsbKey({
        label: usbLabel.value.trim() || "我的随身加密U盘",
        ...(usbPin.value ? { pin: usbPin.value } : {}),
        ...(usbMfa.value ? { mfaCode: usbMfa.value } : {}),
        ...(usbPassword.value ? { currentMasterPassword: usbPassword.value } : {}),
      });
      applyAccessState(updated);
      usbDriver.value = await secrets.detectUsbKey();
      success.value = "随身 U 盘加密设备已初始化并绑定";
    } else if (usbModalMode.value === "unlock") {
      usbDriver.value = await secrets.unlockUsbKey({
        expectedKeyDiskId: usbKeyId.value,
        ...(usbPin.value ? { pin: usbPin.value } : {}),
      });
      success.value = "随身 U 盘加密设备已解锁";
    } else if (usbModalMode.value === "unbind") {
      const updated = await secrets.unbindUsbKey({
        ...(usbMfa.value ? { mfaCode: usbMfa.value } : {}),
        ...(usbPassword.value ? { newMasterPassword: usbPassword.value } : {}),
      });
      applyAccessState(updated);
      await secrets.lockUsbKey();
      usbDriver.value = await secrets.detectUsbKey();
      success.value = "已解绑随身 U 盘加密设备";
    } else if (usbModalMode.value === "upgrade") {
      const targetMode = tpmReady.value ? "tpm2" : "usb-key";
      const result = await secrets.upgradeProtection({
        targetMode,
        ...(usbMfa.value ? { mfaCode: usbMfa.value } : {}),
        ...(usbPassword.value ? { currentMasterPassword: usbPassword.value } : {}),
      });
      applyAccessState(result.access);
      success.value = `已将 ${result.migratedCount} 条密钥升级至 ${targetMode === "tpm2" ? "TPM 2.0" : "随身 U 盘"} 保护`;
    }
    usbModalMode.value = undefined;
    await refresh();
  } catch (caught) {
    showError(caught);
  } finally {
    usbPin.value = "";
    usbMfa.value = "";
    usbPassword.value = "";
    saving.value = false;
  }
}

async function lockUsb() {
  await secrets.lockUsbKey();
  usbDriver.value = await secrets.detectUsbKey();
  clearSensitive();
  success.value = "已锁定并清零内存中的随身 U 盘密钥";
}

async function openSshSettings() {
  if (!actions.sshSettingsRead) return;
  try {
    Object.assign(sshSettings, await secrets.getSshSettings());
    sshSettingsOpen.value = true;
  } catch (caught) {
    showError(caught);
  }
}

async function saveSshSettings() {
  if (saving.value || !actions.sshSettingsEdit) return;
  saving.value = true;
  try {
    Object.assign(sshSettings, await secrets.updateSshSettings({ ...sshSettings }));
    sshSettingsOpen.value = false;
    success.value = "SSH CA 策略已保存";
  } catch (caught) {
    showError(caught);
  } finally {
    saving.value = false;
  }
}

function closeDetail(): void {
  detail.value = undefined;
}
function closeEditor(): void {
  if (!saving.value) {
    editorOpen.value = false;
    draft.value = { path: "", json: "" };
  }
}
function cancelMfa(): void {
  if (!saving.value) {
    mfaOpen.value = false;
    pending.value = undefined;
  }
}
function cancelDelete(): void {
  if (!saving.value) deleteTarget.value = undefined;
}
function clearSensitive(): void {
  securityRevision += 1;
  closeVault();
  folderOpen.value = false;
  detail.value = undefined;
  draft.value = { path: "", json: "" };
  pending.value = undefined;
  editorOpen.value = false;
  editorDirty.value = false;
  mfaOpen.value = false;
  deleteTarget.value = undefined;
}
function showError(caught: unknown): void {
  const view = secretErrorView(caught);
  if ((caught as { code?: string })?.code === "vault_tpm_unavailable") tpmReady.value = false;
  if (view.clearSensitive) clearSensitive();
  error.value = view.message;
}

async function loadPermissions() {
  actions.read = await desktop.permissions.can(RESOURCE, "read");
  actions.reveal = await desktop.permissions.can(RESOURCE, "reveal");
  actions.create = await desktop.permissions.can(RESOURCE, "create");
  actions.edit = await desktop.permissions.can(RESOURCE, "edit");
  actions.delete = await desktop.permissions.can(RESOURCE, "delete");
  actions.export = await desktop.permissions.can(RESOURCE, "export");
  actions.manageDevice = await desktop.permissions.can(RESOURCE, "manage-device");
  actions.sshSettingsRead = await desktop.permissions.can("secret.ssh-ca", "read");
  actions.sshSettingsEdit = await desktop.permissions.can("secret.ssh-ca", "edit");
}

const stopPermissions = desktop.permissions.subscribe(async () => {
  const revision = ++securityRevision;
  await loadPermissions();
  if (disposed || revision !== securityRevision) return;
  closeVault();
  if (!actions.read || !actions.reveal || !actions.edit || !actions.create || !actions.delete)
    clearSensitive();
  if (!actions.read) {
    prefix.value = "";
    folders.value = [];
    tpmReady.value = false;
    hasUsbKey.value = false;
    hasMasterPassword.value = false;
  }
});

onMounted(async () => {
  try {
    theme.initialize(await desktop.ready());
    await loadPermissions();
    if (actions.read) {
      applyAccessState(await secrets.access(scope.value));
      usbDriver.value = await secrets.detectUsbKey();
    }
    ready.value = true;
    await nextTick();
    if (actions.read) {
      if (gridApi.isMounted) await gridApi.reload();
      await refreshFolders();
    }
  } catch (caught) {
    showError(caught);
    ready.value = true;
  }
});

onBeforeUnmount(() => {
  disposed = true;
  void secrets.lockUsbKey();
  clearSensitive();
  stopPermissions();
  theme.stop();
  desktop.destroy();
});
</script>

<template>
  <main class="secret-page" :class="{ 'secret-shell': ready && actions.read }">
    <template v-if="ready && actions.read">
      <VaultNavRail
        :active-section="activeSection"
        :collapsed="navCollapsed"
        :protection-label="railProtectionLabel"
        :protection-title="protectionLabel"
        :protection-tone="protectionTone"
        :protection-icon="protectionIcon"
        @select="selectSection"
        @toggle-collapse="navCollapsed = !navCollapsed"
      />

      <div class="secret-main-stage">
        <header class="secret-toolbar">
          <template v-if="isKeysSection">
            <button
              type="button"
              class="icon-button toolbar-folder-toggle"
              :aria-label="hidden ? '显示文件夹' : '收起文件夹'"
              :aria-expanded="!hidden"
              @click="hidden = !hidden"
            >
              <PanelLeftOpen v-if="hidden" :size="16" aria-hidden="true" />
              <PanelLeftClose v-else :size="16" aria-hidden="true" />
            </button>
            <nav class="path" aria-label="当前文件夹">
              <button
                type="button"
                class="path-root"
                :aria-current="!prefix ? 'location' : undefined"
                @click="navigate('')"
              >
                {{ isServiceScope ? "全部服务密钥" : "全部个人密钥" }}
              </button>
              <template v-for="crumb in crumbs" :key="crumb.path">
                <ChevronRight :size="14" class="path-sep" aria-hidden="true" />
                <button
                  type="button"
                  :aria-current="crumb.path === prefix ? 'location' : undefined"
                  @click="navigate(crumb.path)"
                >
                  {{ crumb.name }}
                </button>
              </template>
            </nav>
            <div class="secret-toolbar-actions">
              <button
                v-if="!isServiceScope && hasUsbKey && !usbDriver?.unlocked"
                type="button"
                class="button"
                :disabled="saving"
                @click="openUsbModal('unlock')"
              >
                <Usb :size="14" aria-hidden="true" />解锁 U 盘
              </button>
              <button
                v-if="!isServiceScope && hasUsbKey && usbDriver?.unlocked"
                type="button"
                class="button"
                :disabled="saving"
                @click="lockUsb"
              >
                <LockKeyhole :size="14" aria-hidden="true" />锁定 U 盘
              </button>
              <form class="secret-search-form" role="search" @submit.prevent="applySearch">
                <Search :size="14" aria-hidden="true" />
                <input
                  v-model="search"
                  type="search"
                  placeholder="搜索密钥"
                  maxlength="128"
                  aria-label="搜索密钥"
                  @input="!search && applySearch()"
                  @search="applySearch"
                />
                <button
                  v-if="search"
                  type="button"
                  class="secret-search-clear"
                  aria-label="清空搜索"
                  @click="clearSearch"
                >
                  <X :size="14" aria-hidden="true" />
                </button>
              </form>
              <button type="button" class="button" :disabled="saving" @click="refresh">
                <RefreshCw :size="14" aria-hidden="true" />刷新
              </button>
              <button
                v-if="actions.create"
                class="button primary"
                type="button"
                :disabled="saving || !writable"
                @click="openCreate"
              >
                <Plus :size="14" aria-hidden="true" />新建密钥
              </button>
            </div>
          </template>

          <template v-else-if="activeSection === 'ssh'">
            <span class="toolbar-context">OpenSSH 短期证书签发与吊销 · 最近 100 条</span>
            <div class="secret-toolbar-actions">
              <button
                v-if="actions.sshSettingsRead"
                type="button"
                class="button"
                :disabled="saving"
                @click="openSshSettings"
              >
                <Settings2 :size="14" aria-hidden="true" />CA 策略设置
              </button>
              <button
                type="button"
                class="button"
                :disabled="saving"
                @click="sshAccessRef?.reload()"
              >
                <RefreshCw :size="14" aria-hidden="true" />刷新
              </button>
              <button
                v-if="(tpmReady || hasUsbKey || hasMasterPassword) && actions.reveal"
                type="button"
                class="button primary"
                :disabled="saving"
                @click="sshAccessRef?.begin()"
              >
                <Plus :size="14" aria-hidden="true" />申请 SSH 证书
              </button>
            </div>
          </template>

          <template v-else>
            <span class="toolbar-context"
              >三层密钥保护优先级：TPM 2.0 ＞ 随身 U 盘 ＞ 兜底主密码</span
            >
            <div class="secret-toolbar-actions">
              <button type="button" class="button" :disabled="saving" @click="refresh">
                <RefreshCw :size="14" aria-hidden="true" />刷新状态
              </button>
            </div>
          </template>
        </header>

        <div class="secret-stage-body">
          <section v-show="isKeysSection" class="workspace">
            <FolderTree
              v-if="!hidden"
              :paths="folders"
              :current="prefix"
              :root-label="isServiceScope ? '全部服务密钥' : '全部个人密钥'"
              :create="actions.create && !saving"
              :edit="actions.edit && !saving"
              :remove="actions.delete && !saving"
              @rename="
                closeDetail();
                mode = 'rename';
              "
              @remove="
                closeDetail();
                mode = 'delete';
              "
              @select="navigate"
              @collapse="hidden = true"
              @add="
                folderName = '';
                folderOpen = true;
              "
            />
            <div class="grid-shell">
              <Grid>
                <template #name="{ row }">
                  <button
                    class="row-link"
                    type="button"
                    :aria-description="row.path"
                    :disabled="!actions.reveal || row.deleted || saving"
                    @click="requestReveal(row)"
                  >
                    <component :is="materialIcon(row.kind)" :size="16" /><span>{{ row.name }}</span>
                  </button>
                </template>
                <template #kind="{ row }">
                  {{ kindLabel(row.kind) }}
                  <span class="password-tag" v-if="modeBadge(row.protectionMode)">
                    <Usb v-if="row.protectionMode === 'usb-key'" :size="14" />
                    <LockKeyhole v-else :size="14" />
                    {{ modeBadge(row.protectionMode) }}
                  </span>
                </template>
                <template #status="{ row }">
                  <span class="key-status" :data-status="status(row)">{{ status(row) }}</span>
                </template>
                <template #operations="{ row }">
                  <div
                    role="group"
                    aria-label="行操作"
                    class="table-row-actions"
                    v-if="!row.isDirectory"
                  >
                    <button
                      type="button"
                      class="table-row-action"
                      v-if="actions.reveal && !row.deleted"
                      @click="requestReveal(row)"
                    >
                      查看
                    </button>
                    <button
                      type="button"
                      class="table-row-action"
                      v-if="actions.reveal && actions.edit && !row.deleted"
                      @click="requestReveal(row, true)"
                    >
                      编辑
                    </button>
                    <button
                      data-danger="true"
                      type="button"
                      class="table-row-action"
                      v-if="actions.delete && row.version && !row.deleted"
                      @click="deleteTarget = row"
                    >
                      删除版本
                    </button>
                  </div>
                </template>
              </Grid>
            </div>
            <SecretDetail
              v-if="detail"
              :path="detail.path"
              :version="detail.version"
              :data="detail.data"
              :can-edit="actions.edit"
              @close="closeDetail"
              @edit="openEdit"
            />
          </section>

          <SshAccess
            v-if="activeSection === 'ssh'"
            ref="sshAccessRef"
            :can-apply="(tpmReady || hasUsbKey || hasMasterPassword) && actions.reveal"
            :can-revoke="actions.delete"
            :mfa="mfaRequired"
            @error="showError"
          />

          <ProtectionWorkspace
            v-if="activeSection === 'protection'"
            :tpm-ready="tpmReady"
            :active-protection-mode="activeProtectionMode"
            :has-usb-key="hasUsbKey"
            :usb-key-label="usbKeyLabel"
            :usb-driver="usbDriver"
            :has-master-password="hasMasterPassword"
            :can-use-usb-key="canUseUsbKey"
            :can-set-password="canSetPassword"
            :writable="writable"
            :saving="saving"
            :protection-label="protectionLabel"
            :can-manage-device="actions.manageDevice"
            :can-export="actions.export"
            :can-reveal="actions.reveal"
            :can-create="actions.create"
            :can-read-ssh-settings="actions.sshSettingsRead"
            @open-usb="openUsbModal"
            @lock-usb="lockUsb"
            @export-recovery="
              closeDetail();
              mode = 'export';
            "
            @restore-recovery="
              closeDetail();
              mode = 'restore';
            "
            @open-ssh-settings="openSshSettings"
          />
        </div>
      </div>
    </template>
    <section v-else class="empty-state">
      {{ ready ? "没有密钥管理查看权限" : "正在连接桌面…" }}
    </section>
    <FormModal
      :open="folderOpen"
      :busy="saving"
      :maximizable="false"
      title="新建文件夹"
      confirm-text="创建"
      @cancel="folderOpen = false"
      @reset="folderName = ''"
      @confirm="addFolder"
    >
      <div class="secret-form">
        <label>
          文件夹名称
          <input
            v-model="folderName"
            :disabled="saving"
            maxlength="128"
            placeholder="例如 生产环境"
            @keydown.enter.prevent="addFolder"
          />
        </label>
        <small>所在位置 {{ prefix || "根目录" }}</small>
      </div>
    </FormModal>
    <SecretEditorModal
      :open="editorOpen"
      :busy="saving"
      :initial="draft"
      :editing="draft.version !== undefined"
      @cancel="closeEditor"
      @dirty-change="editorDirty = $event"
      @submit="submitEditor"
    />
    <MfaModal :open="mfaOpen" :busy="saving" @cancel="cancelMfa" @submit="submitMfa" />
    <FormModal
      :open="Boolean(deleteTarget)"
      :busy="saving"
      :maximizable="false"
      title="删除密钥版本"
      confirm-text="删除版本"
      :show-reset="false"
      @cancel="cancelDelete"
      @confirm="remove"
    >
      <p>
        将软删除 <code>{{ deleteTarget?.path }}</code> 的版本
        {{ deleteTarget?.version }}。并发产生的新版本不会受影响。
      </p>
    </FormModal>
    <FormModal
      :open="Boolean(usbModalMode)"
      :busy="saving"
      :maximizable="false"
      :title="
        usbModalMode === 'bind'
          ? '初始化并绑定随身 U 盘加密设备'
          : usbModalMode === 'unlock'
            ? '解锁随身 U 盘加密设备'
            : usbModalMode === 'unbind'
              ? '解绑随身 U 盘加密设备'
              : '升级密钥保护层级'
      "
      confirm-text="确认"
      :show-reset="false"
      @cancel="usbModalMode = undefined"
      @confirm="submitUsbModal"
    >
      <div class="secret-form">
        <p class="form-help" v-if="usbModalMode === 'bind'">
          随身 U 盘插入您当前使用的电脑（非宿主机），通过浏览器扩展钩子、File System Access API
          或密钥文件读取。服务端绝不持久化 U 盘根密钥明文。
        </p>
        <p class="form-help" v-else-if="usbModalMode === 'unlock'">
          请选择已绑定的随身 U 盘目录或密钥文件以在当前会话内存中解锁（关闭/锁定后立即清零）。
        </p>
        <label v-if="usbModalMode === 'bind'">
          设备标签
          <input v-model="usbLabel" maxlength="128" placeholder="例如 办公随身加密U盘" />
        </label>
        <label v-if="usbModalMode === 'bind' || usbModalMode === 'unlock'">
          设备 PIN（可选）
          <input v-model="usbPin" type="password" maxlength="128" autocomplete="off" />
        </label>
        <label v-if="(usbModalMode === 'bind' || usbModalMode === 'upgrade') && hasMasterPassword">
          当前主密码（用于迁移已有密码保护密钥）
          <input
            v-model="usbPassword"
            type="password"
            maxlength="256"
            autocomplete="current-password"
          />
        </label>
        <label v-if="usbModalMode === 'unbind' && !tpmReady">
          新兜底主密码（12-256 位）
          <input
            v-model="usbPassword"
            type="password"
            maxlength="256"
            autocomplete="new-password"
          />
        </label>
        <label v-if="usbModalMode !== 'unlock' && mfaRequired">
          动态验证码
          <input v-model="usbMfa" inputmode="numeric" maxlength="6" autocomplete="one-time-code" />
        </label>
      </div>
    </FormModal>
    <FormModal
      :open="sshSettingsOpen"
      :busy="saving"
      :maximizable="false"
      title="OpenSSH CA 全局签发策略"
      confirm-text="保存"
      :show-reset="false"
      @cancel="sshSettingsOpen = false"
      @confirm="saveSshSettings"
    >
      <div class="secret-form">
        <label class="secret-checkbox-row"
          ><input
            type="checkbox"
            v-model="sshSettings.sshCaEnabled"
            :disabled="!actions.sshSettingsEdit"
          /><span>启用分环境 OpenSSH CA</span></label
        >
        <label>
          研发默认有效期（分钟）
          <input
            type="number"
            min="5"
            max="1440"
            v-model.number="sshSettings.sshDevDefaultTtlMinutes"
            :disabled="!actions.sshSettingsEdit"
          />
        </label>
        <label>
          生产最大有效期（分钟）
          <input
            type="number"
            min="5"
            max="120"
            v-model.number="sshSettings.sshProdMaxTtlMinutes"
            :disabled="!actions.sshSettingsEdit"
          />
        </label>
        <label class="secret-checkbox-row"
          ><input
            type="checkbox"
            v-model="sshSettings.sshRequireApprovalAllEnvs"
            :disabled="!actions.sshSettingsEdit"
          /><span>全环境强制硬件 Step-Up 审批</span></label
        >
        <label class="secret-checkbox-row"
          ><input
            type="checkbox"
            v-model="sshSettings.sshEnforceSourceAddress"
            :disabled="!actions.sshSettingsEdit"
          /><span>强制写入来源 CIDR 约束</span></label
        >
        <label class="secret-checkbox-row"
          ><input
            type="checkbox"
            v-model="sshSettings.sshAllowRootPrincipal"
            :disabled="!actions.sshSettingsEdit"
          /><span>允许经 L3 审批申请高危系统主体</span></label
        >
      </div>
    </FormModal>
    <VaultModal
      v-if="mode"
      :mode="mode"
      :path="prefix"
      :has-master="hasMasterPassword"
      :require-master="requireMaster"
      :mfa="mode !== 'master' && mfaRequired"
      @close="closeVault()"
      @unlock="closeVault"
      @done="vaultDone"
    />
    <FeedbackToast :notice="notice" @dismiss="dismiss" />
  </main>
</template>
