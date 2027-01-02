<script setup lang="ts">
import {
  AppIcon,
  AppSidebarLayout,
  AppSinglePageLayout,
  EmptyState,
  FormModal,
  SearchBox,
  SquareSwitch,
  bindModuleTheme,
  useAppFeedback,
  useAppLoading,
  type AppNavItem,
  type DesktopSecretProtectionMode,
  type DesktopSecretScope,
  type DesktopSshCaSettings,
  type DesktopUsbKeyStatus,
} from "@mistyberry/desktop-sdk";
import {
  ChevronRight,
  LockKeyhole,
  PanelLeftClose,
  PanelLeftOpen,
  Plus,
  RefreshCw,
  Settings2,
  Usb,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref } from "vue";
import { desktop, readDirectory, secrets } from "./api";
import MfaModal from "./components/MfaModal.vue";
import ProtectionWorkspace from "./components/ProtectionWorkspace.vue";
import SecretEditorModal from "./components/SecretEditorModal.vue";
import SecretsWorkspace from "./components/SecretsWorkspace.vue";
import SshAccess from "./components/SshAccess.vue";
import VaultModal from "./components/VaultModal.vue";
import { EMPTY_JSON, RESOURCE } from "./definitions/constants";
import { secretErrorView } from "./definitions/errors";
import { parseSecretData } from "./definitions/secretData";
import type { SecretData, SecretDraft, SecretRow, VaultSection } from "./definitions/types";
import { t } from "./i18n";

const theme = bindModuleTheme(desktop);
const feedback = useAppFeedback(desktop);
const appLoading = useAppLoading({ delayMs: 100 });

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
const usbLabel = ref("");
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

const navItems = computed<readonly AppNavItem[]>(() => [
  { id: "personal", label: t("nav.personal"), icon: "lucide:key-round" },
  { id: "service", label: t("nav.service"), icon: "lucide:server-cog" },
  { id: "ssh", label: t("nav.ssh"), icon: "lucide:terminal" },
  { id: "protection", label: t("nav.protection"), icon: "lucide:shield-check" },
]);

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
    return tpmReady.value ? t("protection.serviceTpm") : t("protection.serviceHost");
  }
  if (activeProtectionMode.value === "tpm2") return t("protection.tpm2");
  if (activeProtectionMode.value === "usb-key") {
    if (usbDriver.value?.unlocked) {
      return usbKeyLabel.value
        ? t("protection.usbUnlockedNamed", { label: usbKeyLabel.value })
        : t("protection.usbUnlocked");
    }
    return usbKeyLabel.value
      ? t("protection.usbLockedNamed", { label: usbKeyLabel.value })
      : t("protection.usbLocked");
  }
  if (activeProtectionMode.value === "password") return t("protection.password");
  return canSetPassword.value ? t("protection.pending") : t("protection.unavailable");
});

const railProtectionLabel = computed(() => {
  if (isServiceScope.value) {
    return tpmReady.value ? t("rail.serviceTpm") : t("rail.serviceHost");
  }
  if (activeProtectionMode.value === "tpm2") return t("rail.tpmReady");
  if (activeProtectionMode.value === "usb-key") {
    return usbDriver.value?.unlocked ? t("rail.usbUnlocked") : t("rail.usbLocked");
  }
  if (activeProtectionMode.value === "password") return t("rail.password");
  return canSetPassword.value ? t("rail.pending") : t("rail.unavailable");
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

const protectionIconName = computed(() => {
  if (tpmReady.value) return "lucide:shield-check";
  if (hasUsbKey.value && !isServiceScope.value) return "lucide:usb";
  if (hasMasterPassword.value || isServiceScope.value) return "lucide:lock-keyhole";
  return "lucide:shield-alert";
});

const usbModalTitle = computed(() => {
  if (usbModalMode.value === "bind") return t("usbModal.bindTitle");
  if (usbModalMode.value === "unlock") return t("usbModal.unlockTitle");
  if (usbModalMode.value === "unbind") return t("usbModal.unbindTitle");
  return t("usbModal.upgradeTitle");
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
  void feedback.tip.success(message);
  await navigate(path);
  await refresh();
}

const draft = ref<SecretDraft>({ path: "", json: EMPTY_JSON });
const detail = ref<{ path: string; version: number; data: SecretData }>();
type PendingTask =
  | { action: "reveal"; row: SecretRow; editAfterReveal: boolean }
  | { action: "update"; draft: SecretDraft };
const pending = ref<PendingTask>();
const activeSection = ref<VaultSection>("personal");
const navCollapsed = ref(false);
const keysWorkspaceRef = ref<InstanceType<typeof SecretsWorkspace>>();
const sshAccessRef = ref<InstanceType<typeof SshAccess>>();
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

let disposed = false;
let securityRevision = 0;

async function selectSection(next: VaultSection) {
  if (activeSection.value === next) return;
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
    } else {
      await nextTick();
      await keysWorkspaceRef.value?.query();
    }
    return;
  }
  activeSection.value = next;
}

function applySearch() {
  keyword.value = search.value.trim();
}

function handleSearchUpdate(value: string) {
  search.value = value;
  if (!value) {
    keyword.value = "";
  }
}

function clearSearch() {
  search.value = "";
  keyword.value = "";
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
    await feedback.tip.error(t("folder.invalidName"));
    return;
  }
  const path = prefix.value ? `${prefix.value}/${name}` : name;
  const revision = securityRevision;
  saving.value = true;
  try {
    await secrets.create(path, {}, { kind: "folder" }, undefined, scope.value);
    if (disposed || securityRevision !== revision) return;
    folderOpen.value = false;
    void feedback.tip.success(t("folder.created"));
    await refreshFolders();
    await navigate(path);
  } catch (e) {
    showError(e);
  } finally {
    saving.value = false;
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
  await appLoading.withLoading(async () => {
    try {
      const access = await secrets.access(scope.value);
      applyAccessState(access);
      usbDriver.value = await secrets.detectUsbKey();
      await refreshFolders();
      await keysWorkspaceRef.value?.query();
    } catch (e) {
      tpmReady.value = false;
      showError(e);
    }
  }, t("loading.connecting"));
}

async function navigate(path: string): Promise<void> {
  closeDetail();
  keyword.value = "";
  search.value = "";
  prefix.value = path;
  await nextTick();
  await keysWorkspaceRef.value?.reload();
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
    void feedback.tip.success(
      value.version === undefined ? t("secret.created") : t("secret.updated"),
    );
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

async function requestDelete(row: SecretRow): Promise<void> {
  if (saving.value || !row.version) return;
  const result = await feedback.message.confirm({
    type: "warning",
    title: t("deleteModal.title"),
    content: t("deleteModal.body", { path: row.path, version: row.version }),
    buttons: [
      { id: "cancel", label: t("common.cancel"), variant: "secondary", autofocus: true },
      { id: "confirm", label: t("deleteModal.confirm"), variant: "danger" },
    ],
  });
  if (result.buttonId !== "confirm" || disposed) return;
  await remove(row);
}

async function remove(row: SecretRow): Promise<void> {
  if (saving.value || !row.version) return;
  if (!(await ensureUsbUnlockedIfNeeded(row.protectionMode))) return;
  const revision = securityRevision;
  saving.value = true;
  try {
    const needPassword = !isServiceScope.value && row.protectionMode === "password";
    const master = needPassword ? await requestMaster() : undefined;
    if (needPassword && !master) return;
    await secrets.remove(row.path, row.version, master, scope.value);
    if (disposed || revision !== securityRevision || !actions.delete) return;
    void feedback.tip.success(t("deleteModal.deleted"));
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
  if (nextMode === "bind" && !usbLabel.value.trim()) {
    usbLabel.value = t("usbModal.defaultLabel");
  }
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
        label: usbLabel.value.trim() || t("usbModal.defaultLabel"),
        ...(usbPin.value ? { pin: usbPin.value } : {}),
        ...(usbMfa.value ? { mfaCode: usbMfa.value } : {}),
        ...(usbPassword.value ? { currentMasterPassword: usbPassword.value } : {}),
      });
      applyAccessState(updated);
      usbDriver.value = await secrets.detectUsbKey();
      void feedback.tip.success(t("usbModal.boundSuccess"));
    } else if (usbModalMode.value === "unlock") {
      usbDriver.value = await secrets.unlockUsbKey({
        expectedKeyDiskId: usbKeyId.value,
        ...(usbPin.value ? { pin: usbPin.value } : {}),
      });
      void feedback.tip.success(t("usbModal.unlockedSuccess"));
    } else if (usbModalMode.value === "unbind") {
      const updated = await secrets.unbindUsbKey({
        ...(usbMfa.value ? { mfaCode: usbMfa.value } : {}),
        ...(usbPassword.value ? { newMasterPassword: usbPassword.value } : {}),
      });
      applyAccessState(updated);
      await secrets.lockUsbKey();
      usbDriver.value = await secrets.detectUsbKey();
      void feedback.tip.success(t("usbModal.unboundSuccess"));
    } else if (usbModalMode.value === "upgrade") {
      const targetMode = tpmReady.value ? "tpm2" : "usb-key";
      const result = await secrets.upgradeProtection({
        targetMode,
        ...(usbMfa.value ? { mfaCode: usbMfa.value } : {}),
        ...(usbPassword.value ? { currentMasterPassword: usbPassword.value } : {}),
      });
      applyAccessState(result.access);
      void feedback.tip.success(
        targetMode === "tpm2"
          ? t("usbModal.upgradedTpm", { count: result.migratedCount })
          : t("usbModal.upgradedUsb", { count: result.migratedCount }),
      );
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
  void feedback.tip.success(t("usbModal.lockedSuccess"));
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
    void feedback.tip.success(t("sshPolicy.savedSuccess"));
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
}

function showError(caught: unknown): void {
  const view = secretErrorView(caught);
  if ((caught as { code?: string })?.code === "vault_tpm_unavailable") tpmReady.value = false;
  if (view.clearSensitive) clearSensitive();
  void feedback.tip.error(view.message);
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
  await appLoading.withLoading(async () => {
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
        await refreshFolders();
      }
    } catch (caught) {
      showError(caught);
      ready.value = true;
    }
  }, t("loading.connecting"));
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
  <main class="secret-page">
    <AppSidebarLayout
      v-if="ready && actions.read"
      v-model:collapsed="navCollapsed"
      :model-value="activeSection"
      :items="navItems"
      :loading="appLoading.visible.value"
      :loading-text="appLoading.text.value"
      :content-padding="false"
      :aria-label="t('nav.ariaLabel')"
      persistence-key="secret-management.sidebar"
      @select="(item) => selectSection(item.id as VaultSection)"
    >
      <template #sidebar-footer="{ collapsed }">
        <button
          type="button"
          class="secret-status-row"
          :class="{ 'is-collapsed': collapsed }"
          :data-tone="protectionTone"
          :aria-label="protectionLabel"
          :title="protectionLabel"
          @click="selectSection('protection')"
        >
          <AppIcon :name="protectionIconName" :size="16" />
          <span v-if="!collapsed" class="secret-status-label">{{ railProtectionLabel }}</span>
        </button>
      </template>

      <template #toolbar>
        <template v-if="isKeysSection">
          <button
            type="button"
            class="icon-button toolbar-folder-toggle"
            :aria-label="hidden ? t('toolbar.showFolders') : t('toolbar.hideFolders')"
            :title="hidden ? t('toolbar.showFolders') : t('toolbar.hideFolders')"
            :aria-expanded="!hidden"
            @click="hidden = !hidden"
          >
            <PanelLeftOpen v-if="hidden" :size="16" aria-hidden="true" />
            <PanelLeftClose v-else :size="16" aria-hidden="true" />
          </button>
          <nav class="path" :aria-label="t('toolbar.currentFolder')">
            <button
              type="button"
              class="path-root"
              :aria-current="!prefix ? 'location' : undefined"
              @click="navigate('')"
            >
              {{
                isServiceScope ? t("toolbar.allServiceSecrets") : t("toolbar.allPersonalSecrets")
              }}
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
              <Usb :size="14" aria-hidden="true" />{{ t("toolbar.unlockUsb") }}
            </button>
            <button
              v-if="!isServiceScope && hasUsbKey && usbDriver?.unlocked"
              type="button"
              class="button"
              :disabled="saving"
              @click="lockUsb"
            >
              <LockKeyhole :size="14" aria-hidden="true" />{{ t("toolbar.lockUsb") }}
            </button>
            <SearchBox
              :model-value="search"
              class="secret-toolbar-search"
              :placeholder="t('toolbar.searchSecrets')"
              :aria-label="t('toolbar.searchSecrets')"
              @update:model-value="handleSearchUpdate"
              @search="applySearch"
              @clear="clearSearch"
            />
            <button type="button" class="button" :disabled="saving" @click="refresh">
              <RefreshCw :size="14" aria-hidden="true" />{{ t("toolbar.refresh") }}
            </button>
            <button
              v-if="actions.create"
              class="button primary"
              type="button"
              :disabled="saving || !writable"
              @click="openCreate"
            >
              <Plus :size="14" aria-hidden="true" />{{ t("toolbar.createSecret") }}
            </button>
          </div>
        </template>

        <template v-else-if="activeSection === 'ssh'">
          <span class="toolbar-context">{{ t("toolbar.sshContext") }}</span>
          <div class="secret-toolbar-actions">
            <button
              v-if="actions.sshSettingsRead"
              type="button"
              class="button"
              :disabled="saving"
              @click="openSshSettings"
            >
              <Settings2 :size="14" aria-hidden="true" />{{ t("toolbar.caPolicySettings") }}
            </button>
            <button type="button" class="button" :disabled="saving" @click="sshAccessRef?.reload()">
              <RefreshCw :size="14" aria-hidden="true" />{{ t("toolbar.refresh") }}
            </button>
            <button
              v-if="(tpmReady || hasUsbKey || hasMasterPassword) && actions.reveal"
              type="button"
              class="button primary"
              :disabled="saving"
              @click="sshAccessRef?.begin()"
            >
              <Plus :size="14" aria-hidden="true" />{{ t("toolbar.applySshCert") }}
            </button>
          </div>
        </template>

        <template v-else>
          <span class="toolbar-context">{{ t("toolbar.protectionContext") }}</span>
          <div class="secret-toolbar-actions">
            <button type="button" class="button" :disabled="saving" @click="refresh">
              <RefreshCw :size="14" aria-hidden="true" />{{ t("toolbar.refreshStatus") }}
            </button>
          </div>
        </template>
      </template>

      <SecretsWorkspace
        v-if="activeSection === 'personal' || activeSection === 'service'"
        ref="keysWorkspaceRef"
        :scope="scope"
        :prefix="prefix"
        :keyword="keyword"
        :folders="folders"
        :hidden="hidden"
        :saving="saving"
        :blocked="saving || editorOpen || mfaOpen"
        :can-reveal="actions.reveal"
        :can-create="actions.create"
        :can-edit="actions.edit"
        :can-delete="actions.delete"
        :detail="detail"
        @navigate="navigate"
        @collapse-folders="hidden = true"
        @add-folder="
          folderName = '';
          folderOpen = true;
        "
        @rename-folder="
          closeDetail();
          mode = 'rename';
        "
        @remove-folder="
          closeDetail();
          mode = 'delete';
        "
        @request-reveal="(row, editAfter) => requestReveal(row, Boolean(editAfter))"
        @request-delete="requestDelete"
        @close-detail="closeDetail"
        @edit-detail="openEdit"
        @error="showError"
      />

      <SshAccess
        v-else-if="activeSection === 'ssh'"
        ref="sshAccessRef"
        :can-apply="(tpmReady || hasUsbKey || hasMasterPassword) && actions.reveal"
        :can-revoke="actions.delete"
        :mfa="mfaRequired"
        @error="showError"
      />

      <ProtectionWorkspace
        v-else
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
    </AppSidebarLayout>

    <AppSinglePageLayout
      v-else
      :loading="appLoading.visible.value"
      :loading-text="appLoading.text.value"
    >
      <div class="secret-empty-shell">
        <EmptyState
          v-if="ready"
          icon="lucide:shield-off"
          :title="t('empty.noPermissionTitle')"
          :description="t('empty.noPermissionDesc')"
        />
      </div>
    </AppSinglePageLayout>

    <FormModal
      :open="folderOpen"
      :busy="saving"
      :maximizable="false"
      :title="t('folder.newFolder')"
      :confirm-text="t('common.create')"
      @cancel="folderOpen = false"
      @reset="folderName = ''"
      @confirm="addFolder"
    >
      <div class="secret-form">
        <label>
          {{ t("folder.nameLabel") }}
          <input
            v-model="folderName"
            :disabled="saving"
            maxlength="128"
            :placeholder="t('folder.namePlaceholder')"
            @keydown.enter.prevent="addFolder"
          />
        </label>
        <small class="form-help">
          {{ t("folder.location", { path: prefix || t("folder.rootDir") }) }}
        </small>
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
      :open="Boolean(usbModalMode)"
      :busy="saving"
      :maximizable="false"
      :title="usbModalTitle"
      :confirm-text="t('common.confirm')"
      :show-reset="false"
      @cancel="usbModalMode = undefined"
      @confirm="submitUsbModal"
    >
      <div class="secret-form">
        <p v-if="usbModalMode === 'bind'" class="form-help">
          {{ t("usbModal.bindHelp") }}
        </p>
        <p v-else-if="usbModalMode === 'unlock'" class="form-help">
          {{ t("usbModal.unlockHelp") }}
        </p>
        <label v-if="usbModalMode === 'bind'">
          {{ t("usbModal.deviceLabel") }}
          <input
            v-model="usbLabel"
            maxlength="128"
            :placeholder="t('usbModal.devicePlaceholder')"
          />
        </label>
        <label v-if="usbModalMode === 'bind' || usbModalMode === 'unlock'">
          {{ t("usbModal.pinLabel") }}
          <input v-model="usbPin" type="password" maxlength="128" autocomplete="off" />
        </label>
        <label v-if="(usbModalMode === 'bind' || usbModalMode === 'upgrade') && hasMasterPassword">
          {{ t("usbModal.currentMasterLabel") }}
          <input
            v-model="usbPassword"
            type="password"
            maxlength="256"
            autocomplete="current-password"
          />
        </label>
        <label v-if="usbModalMode === 'unbind' && !tpmReady">
          {{ t("usbModal.newMasterLabel") }}
          <input
            v-model="usbPassword"
            type="password"
            maxlength="256"
            autocomplete="new-password"
          />
        </label>
        <label v-if="usbModalMode !== 'unlock' && mfaRequired">
          {{ t("usbModal.mfaLabel") }}
          <input v-model="usbMfa" inputmode="numeric" maxlength="6" autocomplete="one-time-code" />
        </label>
      </div>
    </FormModal>

    <FormModal
      :open="sshSettingsOpen"
      :busy="saving"
      :maximizable="false"
      :title="t('sshPolicy.title')"
      :confirm-text="t('common.save')"
      :show-reset="false"
      @cancel="sshSettingsOpen = false"
      @confirm="saveSshSettings"
    >
      <div class="secret-form">
        <SquareSwitch
          v-model="sshSettings.sshCaEnabled"
          :disabled="!actions.sshSettingsEdit"
          :label="t('sshPolicy.enableCa')"
        />
        <label>
          {{ t("sshPolicy.devTtl") }}
          <input
            v-model.number="sshSettings.sshDevDefaultTtlMinutes"
            type="number"
            min="5"
            max="1440"
            :disabled="!actions.sshSettingsEdit"
          />
        </label>
        <label>
          {{ t("sshPolicy.prodTtl") }}
          <input
            v-model.number="sshSettings.sshProdMaxTtlMinutes"
            type="number"
            min="5"
            max="120"
            :disabled="!actions.sshSettingsEdit"
          />
        </label>
        <SquareSwitch
          v-model="sshSettings.sshRequireApprovalAllEnvs"
          :disabled="!actions.sshSettingsEdit"
          :label="t('sshPolicy.requireApproval')"
        />
        <SquareSwitch
          v-model="sshSettings.sshEnforceSourceAddress"
          :disabled="!actions.sshSettingsEdit"
          :label="t('sshPolicy.enforceCidr')"
        />
        <SquareSwitch
          v-model="sshSettings.sshAllowRootPrincipal"
          :disabled="!actions.sshSettingsEdit"
          :label="t('sshPolicy.allowRoot')"
        />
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
  </main>
</template>
