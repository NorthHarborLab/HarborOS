import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from "vue";
import { createDesktopClient, formatDesktopDateTime } from "@harbor/desktop-sdk";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";
import { useToastFeedback } from "@harbor/desktop-sdk/ui/useToastFeedback";
import { errorMessage, errorStatus } from "./api";
import {
  aggregateSystemStatus,
  type AggregatedSystemStatus,
} from "./definitions/foundationModules";
import { securityBooleanFields, securityFields } from "./definitions/constants";
import type {
  InfoTab,
  SecurityActions,
  SecurityField,
  SecuritySettings,
  SecurityValues,
} from "./definitions/types";
import { changedSecurityFields } from "./definitions/validation";

const resource = "identity.security";
const supportedFields = new Set<SecurityField>([
  ...securityFields.map((field) => field.key),
  ...securityBooleanFields.map((field) => field.key),
]);

export function useHarborInfo() {
  const client = createDesktopClient();
  const theme = bindModuleTheme(client);
  const toast = useToastFeedback();
  const error = toast.feedback("error");
  const success = toast.feedback("success");
  const activeTab = ref<InfoTab>("status");
  const ready = ref(false);
  const loadingStatus = ref(false);
  const aggregated = ref<AggregatedSystemStatus>();
  const checkedAt = ref("");
  const actions = reactive<SecurityActions>({ read: false, edit: false });
  const checkingAccess = ref(false);
  const loadingSecurity = ref(false);
  const security = ref<SecuritySettings>();
  const preflighting = ref(false);
  const editorOpen = ref(false);
  const saving = ref(false);
  const editableFields = ref<SecurityField[]>([]);
  const initialSecurity = ref<SecurityValues>();
  const securityDraft = ref<SecurityValues>();
  let disposed = false;
  let generation = 0;
  const current = (expected: number) => !disposed && generation === expected;
  const dirty = computed(
    () =>
      saving.value ||
      (editorOpen.value &&
        editableFields.value.some(
          (key) => securityDraft.value?.[key] !== initialSecurity.value?.[key],
        )),
  );
  watch(dirty, (value) => void client.window.setDirty(value).catch(() => undefined));

  async function refreshStatus() {
    if (loadingStatus.value) return;
    loadingStatus.value = true;
    try {
      const result = await client.systemStatus.get();
      if (disposed) return;
      aggregated.value = aggregateSystemStatus(result);
      checkedAt.value = formatDesktopDateTime(new Date());
    } catch (caught) {
      if (disposed) return;
      aggregated.value = undefined;
      checkedAt.value = "";
      error.value = errorMessage(caught, "读取失败");
    } finally {
      loadingStatus.value = false;
    }
  }

  function closeSecurityEditor() {
    if (saving.value) return;
    editorOpen.value = false;
    editableFields.value = [];
    initialSecurity.value = undefined;
    securityDraft.value = undefined;
  }

  function applyAccess(read: boolean, edit: boolean) {
    actions.read = read;
    actions.edit = read && edit;
    if (!read) security.value = undefined;
    if (!actions.edit) {
      // A late preflight, save or read must not restore revoked state.
      if (!read || preflighting.value || editorOpen.value) {
        generation++;
        loadingSecurity.value = false;
      }
      preflighting.value = false;
      saving.value = false;
      closeSecurityEditor();
    }
  }

  function fail(caught: unknown, action: "read" | "edit") {
    if (errorStatus(caught) === 403) applyAccess(action === "edit" && actions.read, false);
    error.value = errorMessage(caught);
  }

  async function loadSecurity() {
    if (!actions.read || loadingSecurity.value) return false;
    const expected = generation;
    loadingSecurity.value = true;
    try {
      const result = await client.identityAdministration.security();
      if (!current(expected)) return false;
      security.value = result;
      return true;
    } catch (caught) {
      if (current(expected)) fail(caught, "read");
      return false;
    } finally {
      if (current(expected)) loadingSecurity.value = false;
    }
  }

  async function selectTab(tab: InfoTab) {
    if (editorOpen.value) return;
    activeTab.value = tab;
    if (tab === "security" && ready.value && !security.value && !checkingAccess.value)
      await loadSecurity();
  }

  async function checkAccess(refresh: boolean) {
    if (checkingAccess.value || editorOpen.value || preflighting.value) return;
    checkingAccess.value = true;
    try {
      if (refresh) await client.permissions.refresh();
      const expected = generation;
      const [read, edit] = await Promise.all([
        client.permissions.can(resource, "read"),
        client.permissions.can(resource, "edit"),
      ]);
      if (current(expected)) applyAccess(read, edit);
    } catch (caught) {
      if (disposed) return;
      applyAccess(false, false);
      error.value = errorMessage(caught);
    } finally {
      checkingAccess.value = false;
    }
    if (!disposed && activeTab.value === "security") await loadSecurity();
  }

  const unsubscribePermissions = client.permissions.subscribe(({ entries }) => {
    if (!ready.value || disposed) return;
    const allowed = (action: string) =>
      entries.some((entry) => entry.resource === resource && entry.action === action);
    applyAccess(allowed("read"), allowed("edit"));
    if (!checkingAccess.value && activeTab.value === "security" && !security.value)
      void loadSecurity();
  });
  const unsubscribeOpened = client.onWindowOpened(({ tab }) => {
    if (tab === "security" || tab === "status") void selectTab(tab);
  });

  async function connect() {
    try {
      const context = await client.ready();
      if (disposed) return;
      theme.initialize(context);
      if (context.params?.tab === "security") activeTab.value = "security";
      ready.value = true;
      await Promise.all([refreshStatus(), checkAccess(false)]);
    } catch (caught) {
      if (!disposed) error.value = errorMessage(caught, "桌面连接失败");
    }
  }
  onMounted(connect);
  onBeforeUnmount(() => {
    disposed = true;
    unsubscribePermissions();
    unsubscribeOpened();
    applyAccess(false, false);
    theme.stop();
    void client.window.setDirty(false).catch(() => undefined);
    client.destroy();
  });

  async function openSecurityEditor() {
    const settings = security.value;
    if (!actions.edit || !settings || busy.value || editorOpen.value) return;
    const expected = generation;
    preflighting.value = true;
    toast.dismiss();
    try {
      const access = await client.identityAdministration.securityEditAccess();
      if (!current(expected) || !actions.edit || activeTab.value !== "security") return;
      editableFields.value = access.editableFields.filter(
        (key) => supportedFields.has(key) && settings.editableFields.includes(key),
      );
      if (!editableFields.value.length) {
        applyAccess(true, false);
        error.value = "当前没有可编辑的安全策略字段";
        return;
      }
      initialSecurity.value = securityValues(settings);
      securityDraft.value = { ...initialSecurity.value };
      editorOpen.value = true;
    } catch (caught) {
      if (current(expected)) fail(caught, "edit");
    } finally {
      if (current(expected)) preflighting.value = false;
    }
  }

  function resetSecurityEditor() {
    if (initialSecurity.value && !saving.value) securityDraft.value = { ...initialSecurity.value };
  }

  async function saveSecurity() {
    if (!actions.edit || saving.value || !initialSecurity.value || !securityDraft.value)
      return false;
    const expected = generation;
    toast.dismiss();
    try {
      const patch = changedSecurityFields(
        initialSecurity.value,
        securityDraft.value,
        editableFields.value,
      );
      if (!Object.keys(patch).length) return false;
      saving.value = true;
      const result = await client.identityAdministration.updateSecurity(patch);
      if (!current(expected) || !result.success || !(await loadSecurity()) || !current(expected))
        return false;
      saving.value = false;
      closeSecurityEditor();
      success.value = "安全策略已保存并读回确认";
      return true;
    } catch (caught) {
      if (current(expected)) fail(caught, "edit");
      return false;
    } finally {
      if (current(expected)) saving.value = false;
    }
  }

  const busy = computed(
    () => checkingAccess.value || loadingSecurity.value || preflighting.value || saving.value,
  );
  return {
    activeTab,
    selectTab,
    ready,
    aggregated,
    checkedAt,
    loadingStatus,
    actions,
    security,
    refreshStatus: () => (ready.value ? refreshStatus() : connect()),
    refreshSecurity: () => (ready.value ? checkAccess(true) : connect()),
    busy,
    editorOpen,
    openSecurityEditor,
    editableFields,
    initialSecurity,
    securityDraft,
    resetSecurityEditor,
    closeSecurityEditor,
    saveSecurity,
    saving,
    dirty,
    toast,
  };
}
function securityValues(settings: SecuritySettings): SecurityValues {
  return {
    allowRootLogin: Boolean(settings.allowRootLogin ?? false),
    sudoElevationTtlMinutes: settings.sudoElevationTtlMinutes ?? 15,
    requireMfaForSudo: Boolean(settings.requireMfaForSudo ?? false),
    loginFailureLimit: settings.loginFailureLimit,
    loginFailureWindowMinutes: settings.loginFailureWindowMinutes,
    loginLockMinutes: settings.loginLockMinutes,
    passwordMaxLength: settings.passwordMaxLength,
    passwordMinLength: settings.passwordMinLength,
    sessionDurationHours: settings.sessionDurationHours,
    sourceFailureLimit: settings.sourceFailureLimit,
    trustedDeviceDays: settings.trustedDeviceDays,
    webPasswordlessEnabled: Boolean(settings.webPasswordlessEnabled ?? false),
    cibaLoginEnabled: Boolean(settings.cibaLoginEnabled ?? true),
    passkeyLoginEnabled: Boolean(settings.passkeyLoginEnabled ?? true),
    passwordLoginEnabled: Boolean(settings.passwordLoginEnabled ?? true),
    requirePasswordlessForAdmins: Boolean(settings.requirePasswordlessForAdmins ?? false),
    cibaChallengeTtlSeconds: settings.cibaChallengeTtlSeconds ?? 120,
    stepUpApprovalEnabled: Boolean(settings.stepUpApprovalEnabled ?? true),
  };
}
