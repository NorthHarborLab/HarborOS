import {
  useAppFeedback,
  useAppLoading,
  type DesktopAiCliCatalog,
  type DesktopAiCliEngineCode,
  type DesktopAiCliEngineSetting,
  type DesktopAiCliEnginesResult,
  type DesktopAiModel,
  type DesktopAiProvider,
  type DesktopAiSettings,
  type DesktopOpenParams,
} from "@mistyberry/desktop-sdk";
import { computed, ref } from "vue";
import { connectAi, isConflictError } from "./api";
import { editableFieldsAfterAccess, settingsAfterRefresh } from "./definitions/permissions";
import {
  cliEnginesUpdatePayload,
  normalizeCliEngineSettings,
  settingsAtomicUpdatePayload,
  settingsUpdatePayload,
} from "./definitions/settingsPayload";
import { modelsForSubmission, normalizeSecretRecords, rowsFor } from "./definitions/settingsRules";
import type { SettingsRow, SettingsSection } from "./definitions/types";
import { t } from "./i18n";

export type AiSettingsField = SettingsSection | "cliEngines";

export function useAiSettingsManagement() {
  const client = connectAi();
  const feedback = useAppFeedback(client);
  const appLoading = useAppLoading({ delayMs: 100 });

  const snapshot = ref<DesktopAiSettings>();
  const editableFields = ref<string[]>([]);
  const ready = ref(false);
  const initFailed = ref(false);
  const loading = ref(false);
  const saving = ref(false);
  const canEditAction = ref(false);
  const providerSecretRecords = ref<string[]>([]);
  const providerSecretRecordsLoading = ref(false);
  const openParams = ref<DesktopOpenParams>();
  const cliProbe = ref<DesktopAiCliEnginesResult>();
  const cliProbeLoading = ref(false);
  const cliCatalogs = ref<Partial<Record<DesktopAiCliEngineCode, DesktopAiCliCatalog>>>({});
  const cliCatalogLoading = ref<Partial<Record<DesktopAiCliEngineCode, boolean>>>({});
  const notifiedCatalogWarnings = new Map<DesktopAiCliEngineCode, string>();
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

  async function loadCliEngines(
    refresh = false,
    options?: { notifySuccess?: boolean },
  ): Promise<boolean> {
    if (!readable("cliEngines")) return false;
    cliProbeLoading.value = true;
    try {
      cliProbe.value = await client.aiAdmin.cliEngines({ refresh });
      if (options?.notifySuccess) {
        await feedback.tip.success(t("cliProbeRefreshed"));
      }
      return true;
    } catch (probeError) {
      cliProbe.value = undefined;
      await feedback.notifyError(probeError, t("cliProbeFailed"));
      return false;
    } finally {
      cliProbeLoading.value = false;
    }
  }

  async function loadCliCatalog(engine: DesktopAiCliEngineCode, refresh = false): Promise<boolean> {
    if (!readable("cliEngines")) return false;
    cliCatalogLoading.value = { ...cliCatalogLoading.value, [engine]: true };
    try {
      const catalog = await client.aiAdmin.discoverCliEngine(engine, { refresh });
      cliCatalogs.value = { ...cliCatalogs.value, [engine]: catalog };
      if (catalog.warnings.length > 0) {
        const joined = catalog.warnings.join("；");
        if (refresh || notifiedCatalogWarnings.get(engine) !== joined) {
          notifiedCatalogWarnings.set(engine, joined);
          await feedback.tip.warning(joined);
        }
      } else {
        notifiedCatalogWarnings.delete(engine);
      }
      return true;
    } catch (discoverError) {
      const catalogs = { ...cliCatalogs.value };
      delete catalogs[engine];
      cliCatalogs.value = catalogs;
      await feedback.notifyError(discoverError, t("cliCatalogFailed"));
      return false;
    } finally {
      cliCatalogLoading.value = { ...cliCatalogLoading.value, [engine]: false };
    }
  }

  async function initialize(): Promise<void> {
    loading.value = true;
    initFailed.value = false;
    try {
      await appLoading.withLoading(async () => {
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
      }, t("connectingSettings"));
    } catch (loadError) {
      initFailed.value = true;
      await feedback.notifyError(loadError, t("loadSettingsFailed"));
    } finally {
      loading.value = false;
    }
  }

  async function reload(options?: { silentSuccess?: boolean }): Promise<boolean> {
    loading.value = true;
    try {
      await appLoading.withLoading(async () => {
        await Promise.all([fetchSnapshot(), refreshEditAccess()]);
        if (readable("cliEngines")) {
          await loadCliEngines(false);
        }
      }, t("refreshingSettings"));
      if (!options?.silentSuccess) {
        await feedback.tip.success(t("settingsRefreshed"));
      }
      return true;
    } catch (loadError) {
      await feedback.notifyError(loadError, t("refreshSettingsFailed"));
      return false;
    } finally {
      loading.value = false;
    }
  }

  async function promptConflictRefresh(): Promise<boolean> {
    const result = await feedback.message.confirm({
      type: "warning",
      title: t("conflictTitle"),
      content: t("conflictContent"),
      buttons: [
        { id: "cancel", label: t("keepDraft"), variant: "secondary" },
        {
          id: "refresh",
          label: t("refreshLatestVersion"),
          variant: "primary",
          autofocus: true,
        },
      ],
    });
    if (result.buttonId !== "refresh") return false;
    const refreshed = await reload({ silentSuccess: true });
    if (refreshed) {
      await feedback.tip.info(t("conflictVersionRefreshed"));
    }
    return refreshed;
  }

  async function persist(
    section: SettingsSection,
    rows: SettingsRow[],
    mode: "save" | "delete" = "save",
  ): Promise<boolean> {
    const version = snapshot.value?.version;
    if (version === undefined) return false;
    saving.value = true;
    try {
      await appLoading.withLoading(
        async () => {
          await refreshEditAccess();
          if (!editable(section)) throw new Error(t("noEditPermission"));
          const submitted =
            section === "models"
              ? modelsForSubmission(rows as DesktopAiModel[], pricingCanSubmit())
              : rows;
          const saved = await client.aiAdmin.updateSettings(
            settingsUpdatePayload(version, section, submitted),
          );
          snapshot.value = { ...saved, editableFields: [] };
          await refreshEditAccess();
        },
        mode === "delete" ? t("deletingModel") : t("savingSettings"),
      );
      if (mode === "delete") {
        await feedback.tip.success(
          section === "providers" ? t("providerDeleted") : t("modelDeleted"),
        );
      } else {
        await feedback.tip.success(section === "providers" ? t("providerSaved") : t("modelSaved"));
      }
      return true;
    } catch (saveError) {
      if (isConflictError(saveError)) {
        await promptConflictRefresh();
      } else {
        await feedback.notifyError(
          saveError,
          mode === "delete" ? t("deleteFailed") : t("saveSettingsFailed"),
        );
      }
      return false;
    } finally {
      saving.value = false;
    }
  }

  async function persistProviderRemoval(
    nextProviders: readonly DesktopAiProvider[],
    nextModels?: readonly DesktopAiModel[],
  ): Promise<boolean> {
    const version = snapshot.value?.version;
    if (version === undefined) return false;
    saving.value = true;
    try {
      await appLoading.withLoading(async () => {
        await refreshEditAccess();
        if (!editable("providers")) throw new Error(t("noEditProviderPermission"));
        if (nextModels !== undefined && !editable("models")) {
          throw new Error(t("noEditProviderModelsPermission"));
        }
        const payload = settingsAtomicUpdatePayload(version, {
          providers: nextProviders,
          ...(nextModels === undefined
            ? {}
            : { models: modelsForSubmission(nextModels, pricingCanSubmit()) }),
        });
        const saved = await client.aiAdmin.updateSettings(payload);
        snapshot.value = { ...saved, editableFields: [] };
        await refreshEditAccess();
      }, t("deletingProvider"));
      await feedback.tip.success(t("providerDeleted"));
      return true;
    } catch (saveError) {
      if (isConflictError(saveError)) {
        await promptConflictRefresh();
      } else {
        await feedback.notifyError(saveError, t("deleteFailed"));
      }
      return false;
    } finally {
      saving.value = false;
    }
  }

  async function persistCliEngines(
    nextCliEngines: readonly DesktopAiCliEngineSetting[],
    activeEngine?: DesktopAiCliEngineCode,
  ): Promise<boolean> {
    const version = snapshot.value?.version;
    if (version === undefined) return false;
    saving.value = true;
    try {
      await appLoading.withLoading(async () => {
        await refreshEditAccess();
        if (!editable("cliEngines")) throw new Error(t("noEditCliPermission"));
        const saved = await client.aiAdmin.updateSettings(
          cliEnginesUpdatePayload(version, nextCliEngines),
        );
        snapshot.value = { ...saved, editableFields: [] };
        await refreshEditAccess();
        await loadCliEngines(true);
        if (activeEngine) {
          await loadCliCatalog(activeEngine, true);
        }
      }, t("savingSettings"));
      await feedback.tip.success(t("cliEngineSaved"));
      return true;
    } catch (saveError) {
      if (isConflictError(saveError)) {
        await promptConflictRefresh();
      } else {
        await feedback.notifyError(saveError, t("saveSettingsFailed"));
      }
      return false;
    } finally {
      saving.value = false;
    }
  }

  function rows(section: SettingsSection): SettingsRow[] {
    return rowsFor(section, snapshot.value);
  }

  async function loadProviderSecretRecords(options?: { notifySuccess?: boolean }): Promise<void> {
    if (providerSecretRecordsLoading.value) return;
    providerSecretRecordsLoading.value = true;
    try {
      providerSecretRecords.value = normalizeSecretRecords(
        await client.aiAdmin.providerSecretRecords(),
      );
      if (options?.notifySuccess) {
        await feedback.tip.success(t("secretRecordsRefreshed"));
      }
    } catch (loadError) {
      await feedback.notifyError(loadError, t("loadSecretRecordsFailed"));
    } finally {
      providerSecretRecordsLoading.value = false;
    }
  }

  function destroy(): void {
    stopWindowOpened?.();
    appLoading.reset();
    client.destroy();
  }

  return {
    client,
    feedback,
    appLoading,
    snapshot,
    editableFields,
    ready,
    initFailed,
    loading,
    saving,
    openParams,
    readableSections,
    cliEngineSettings,
    cliProbe,
    cliProbeLoading,
    cliCatalogs,
    cliCatalogLoading,
    readable,
    editable,
    initialize,
    reload,
    loadCliEngines,
    loadCliCatalog,
    clearCatalogs: () => {
      cliCatalogs.value = {};
    },
    persist,
    persistCliEngines,
    persistProviderRemoval,
    rows,
    providerSecretRecords,
    providerSecretRecordsLoading,
    loadProviderSecretRecords,
    destroy,
  };
}
