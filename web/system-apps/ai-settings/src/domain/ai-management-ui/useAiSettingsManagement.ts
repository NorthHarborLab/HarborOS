import type {
  DesktopAiCliCatalog,
  DesktopAiCliEngineCode,
  DesktopAiCliEngineSetting,
  DesktopAiCliEnginesResult,
  DesktopAiModel,
  DesktopAiProvider,
  DesktopAiSettings,
  DesktopOpenParams,
} from "@mistyberry/desktop-sdk";
import { computed, ref } from "vue";
import { connectAi, errorMessage } from "./api";
import { editableFieldsAfterAccess, settingsAfterRefresh } from "./definitions/permissions";
import { modelsForSubmission, normalizeSecretRecords, rowsFor } from "./definitions/settingsRules";
import {
  cliEnginesUpdatePayload,
  normalizeCliEngineSettings,
  settingsAtomicUpdatePayload,
  settingsUpdatePayload,
} from "./definitions/settingsPayload";
import type { SettingsRow, SettingsSection } from "./definitions/types";

export type AiSettingsField = SettingsSection | "cliEngines";

export function useAiSettingsManagement() {
  const client = connectAi();
  const snapshot = ref<DesktopAiSettings>();
  const editableFields = ref<string[]>([]);
  const ready = ref(false);
  const loading = ref(false);
  const saving = ref(false);
  const error = ref("");
  const conflict = ref(false);
  const canEditAction = ref(false);
  const providerSecretRecords = ref<string[]>([]);
  const providerSecretRecordsError = ref("");
  const providerSecretRecordsLoading = ref(false);
  const openParams = ref<DesktopOpenParams>();
  const cliProbe = ref<DesktopAiCliEnginesResult>();
  const cliProbeLoading = ref(false);
  const cliProbeError = ref("");
  const cliCatalogs = ref<Partial<Record<DesktopAiCliEngineCode, DesktopAiCliCatalog>>>({});
  const cliCatalogLoading = ref<Partial<Record<DesktopAiCliEngineCode, boolean>>>({});
  const cliCatalogErrors = ref<Partial<Record<DesktopAiCliEngineCode, string>>>({});
  let stopWindowOpened: (() => void) | undefined;

  const readableSections = computed(() =>
    (["providers", "models"] as const).filter((section) =>
      snapshot.value?.readableFields.includes(section),
    ),
  );
  const cliEngineSettings = computed(() => normalizeCliEngineSettings(snapshot.value?.cliEngines));

  function readable(section: AiSettingsField): boolean {
    return snapshot.value?.readableFields.includes(section) === true;
  }

  function editable(section: AiSettingsField): boolean {
    return (
      canEditAction.value &&
      editableFields.value.includes(section) &&
      snapshot.value?.version !== undefined
    );
  }

  function pricingCanSubmit(): boolean {
    return (
      editableFields.value.includes("pricing") &&
      snapshot.value?.readableFields.includes("pricing") === true
    );
  }

  async function refreshEditAccess(): Promise<void> {
    const permitted = await client.permissions.can("ai.settings", "edit");
    canEditAction.value = permitted;
    if (!permitted) {
      editableFields.value = editableFieldsAfterAccess(false, undefined);
      return;
    }
    try {
      editableFields.value = editableFieldsAfterAccess(
        true,
        (await client.aiAdmin.settingsEditAccess()).editableFields,
      );
    } catch (accessError) {
      editableFields.value = [];
      if (Reflect.get(Object(accessError), "status") !== 403) throw accessError;
      canEditAction.value = false;
    }
  }

  async function fetchSnapshot(): Promise<void> {
    const next = await client.aiAdmin.settings();
    const refreshed = settingsAfterRefresh(next, editableFields.value);
    editableFields.value = refreshed.editableFields;
    snapshot.value = refreshed.snapshot;
  }

  async function loadCliEngines(refresh = false): Promise<void> {
    if (!readable("cliEngines")) return;
    cliProbeLoading.value = true;
    cliProbeError.value = "";
    try {
      cliProbe.value = await client.aiAdmin.cliEngines({ refresh });
    } catch (probeError) {
      cliProbeError.value = errorMessage(probeError);
    } finally {
      cliProbeLoading.value = false;
    }
  }

  async function loadCliCatalog(engine: DesktopAiCliEngineCode, refresh = false): Promise<void> {
    if (!readable("cliEngines")) return;
    cliCatalogLoading.value = { ...cliCatalogLoading.value, [engine]: true };
    cliCatalogErrors.value = { ...cliCatalogErrors.value, [engine]: "" };
    try {
      const catalog = await client.aiAdmin.discoverCliEngine(engine, { refresh });
      cliCatalogs.value = { ...cliCatalogs.value, [engine]: catalog };
    } catch (discoverError) {
      cliCatalogErrors.value = {
        ...cliCatalogErrors.value,
        [engine]: errorMessage(discoverError),
      };
    } finally {
      cliCatalogLoading.value = { ...cliCatalogLoading.value, [engine]: false };
    }
  }

  async function initialize(): Promise<void> {
    loading.value = true;
    error.value = "";
    try {
      const context = await client.initialize();
      openParams.value = context.params;
      stopWindowOpened?.();
      stopWindowOpened = client.window.onOpened((params) => {
        openParams.value = params;
      });
      await Promise.all([fetchSnapshot(), refreshEditAccess()]);
      if (readable("cliEngines")) {
        void loadCliEngines(false);
      }
      ready.value = true;
    } catch (loadError) {
      error.value = errorMessage(loadError);
    } finally {
      loading.value = false;
    }
  }

  async function reload(): Promise<boolean> {
    loading.value = true;
    error.value = "";
    try {
      await Promise.all([fetchSnapshot(), refreshEditAccess()]);
      if (readable("cliEngines")) {
        await loadCliEngines(false);
      }
      conflict.value = false;
      return true;
    } catch (loadError) {
      error.value = errorMessage(loadError);
      return false;
    } finally {
      loading.value = false;
    }
  }

  async function persist(section: SettingsSection, rows: SettingsRow[]): Promise<boolean> {
    if (snapshot.value?.version === undefined) return false;
    saving.value = true;
    error.value = "";
    conflict.value = false;
    try {
      await refreshEditAccess();
      if (!editable(section)) throw new Error("当前账号没有编辑该配置的权限");
      const submitted =
        section === "models"
          ? modelsForSubmission(rows as DesktopAiModel[], pricingCanSubmit())
          : rows;
      const saved = await client.aiAdmin.updateSettings(
        settingsUpdatePayload(snapshot.value.version, section, submitted),
      );
      snapshot.value = { ...saved, editableFields: [] };
      await refreshEditAccess();
      return true;
    } catch (saveError) {
      conflict.value = Reflect.get(Object(saveError), "status") === 409;
      error.value = errorMessage(saveError);
      return false;
    } finally {
      saving.value = false;
    }
  }

  async function persistProviderRemoval(
    nextProviders: readonly DesktopAiProvider[],
    nextModels?: readonly DesktopAiModel[],
  ): Promise<boolean> {
    if (snapshot.value?.version === undefined) return false;
    saving.value = true;
    error.value = "";
    conflict.value = false;
    try {
      await refreshEditAccess();
      if (!editable("providers")) throw new Error("当前账号没有编辑供应商的权限");
      if (nextModels !== undefined && !editable("models"))
        throw new Error("该供应商下仍有已登记模型，且当前账号没有编辑模型的权限");
      const payload = settingsAtomicUpdatePayload(snapshot.value.version, {
        providers: nextProviders,
        ...(nextModels === undefined
          ? {}
          : { models: modelsForSubmission(nextModels, pricingCanSubmit()) }),
      });
      const saved = await client.aiAdmin.updateSettings(payload);
      snapshot.value = { ...saved, editableFields: [] };
      await refreshEditAccess();
      return true;
    } catch (saveError) {
      conflict.value = Reflect.get(Object(saveError), "status") === 409;
      error.value = errorMessage(saveError);
      return false;
    } finally {
      saving.value = false;
    }
  }

  async function persistCliEngines(
    nextCliEngines: readonly DesktopAiCliEngineSetting[],
    activeEngine?: DesktopAiCliEngineCode,
  ): Promise<boolean> {
    if (snapshot.value?.version === undefined) return false;
    saving.value = true;
    error.value = "";
    conflict.value = false;
    try {
      await refreshEditAccess();
      if (!editable("cliEngines")) throw new Error("当前账号没有编辑本机 CLI 引擎的权限");
      const saved = await client.aiAdmin.updateSettings(
        cliEnginesUpdatePayload(snapshot.value.version, nextCliEngines),
      );
      snapshot.value = { ...saved, editableFields: [] };
      await refreshEditAccess();
      await loadCliEngines(true);
      if (activeEngine) {
        await loadCliCatalog(activeEngine, true);
      }
      return true;
    } catch (saveError) {
      conflict.value = Reflect.get(Object(saveError), "status") === 409;
      error.value = errorMessage(saveError);
      return false;
    } finally {
      saving.value = false;
    }
  }

  async function refreshConflictVersion(): Promise<boolean> {
    if (!conflict.value) return false;
    const refreshed = await reload();
    if (refreshed) error.value = "已刷新到最新配置版本，请检查当前草稿后再次保存";
    return refreshed;
  }

  function rows(section: SettingsSection): SettingsRow[] {
    return rowsFor(section, snapshot.value);
  }

  async function loadProviderSecretRecords(): Promise<void> {
    if (providerSecretRecordsLoading.value) return;
    providerSecretRecordsLoading.value = true;
    providerSecretRecordsError.value = "";
    try {
      providerSecretRecords.value = normalizeSecretRecords(
        await client.aiAdmin.providerSecretRecords(),
      );
    } catch (loadError) {
      providerSecretRecordsError.value = errorMessage(loadError);
    } finally {
      providerSecretRecordsLoading.value = false;
    }
  }

  function destroy(): void {
    stopWindowOpened?.();
    client.destroy();
  }

  return {
    client,
    snapshot,
    editableFields,
    ready,
    loading,
    saving,
    error,
    conflict,
    openParams,
    readableSections,
    cliEngineSettings,
    cliProbe,
    cliProbeLoading,
    cliProbeError,
    cliCatalogs,
    cliCatalogLoading,
    cliCatalogErrors,
    readable,
    editable,
    initialize,
    reload,
    loadCliEngines,
    loadCliCatalog,
    persist,
    persistCliEngines,
    persistProviderRemoval,
    refreshConflictVersion,
    rows,
    providerSecretRecords,
    providerSecretRecordsError,
    providerSecretRecordsLoading,
    loadProviderSecretRecords,
    destroy,
  };
}
