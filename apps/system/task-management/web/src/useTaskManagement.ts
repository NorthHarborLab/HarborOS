import {
  useAppFeedback,
  useAppLoading,
  type ConfiguredTaskExecutorRecord,
  type ScheduledTaskExecutor,
} from "@mistyberry/desktop-sdk";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { onBeforeUnmount, reactive, ref } from "vue";
import { client } from "./api";
import { emptyDraft } from "./definitions/fields";
import {
  actions as actionNames,
  executorActions as executorActionNames,
  executorResource,
  inputFields,
  resource,
} from "./definitions/permissions";
import type { TaskDraft, TaskRow } from "./definitions/types";
import { t } from "./i18n";

export function useTaskManagement() {
  const ready = ref(false),
    busy = ref(false),
    initFailed = ref(false),
    editorOpen = ref(false);
  const editingId = ref<string>();
  const editableFields = ref<string[]>([]),
    initial = ref<TaskDraft>(emptyDraft()),
    executors = ref<ScheduledTaskExecutor[]>([]),
    configuredExecutors = ref<ConfiguredTaskExecutorRecord[]>([]),
    selected = ref<TaskRow>();
  const actions = reactive({ read: false, create: false, edit: false, delete: false, run: false });
  const executorActions = reactive({ read: false, create: false, edit: false, delete: false });
  const visible = reactive({ name: false, lastStatus: false });
  const permissionRevision = ref(0);
  const loading = useAppLoading({ delayMs: 100, initialLoading: true });
  const feedback = useAppFeedback(client);

  let readFieldKey = "";
  let disposed = false;
  const theme = bindModuleTheme(client);
  const stop = client.permissions.subscribe((snapshot) => {
    for (const action of actionNames) {
      actions[action] = snapshot.entries.some(
        (entry) => entry.resource === resource && entry.action === action,
      );
    }
    for (const action of executorActionNames) {
      executorActions[action] = snapshot.entries.some(
        (entry) => entry.resource === executorResource && entry.action === action,
      );
    }
    const read = snapshot.entries.find(
      (entry) => entry.resource === resource && entry.action === "read",
    );
    const nextReadFieldKey = [...(read?.visibleFields ?? [])].sort().join("\u0000");
    const readFieldsChanged = readFieldKey !== nextReadFieldKey;
    readFieldKey = nextReadFieldKey;
    visible.name = read?.visibleFields.includes("name") === true;
    visible.lastStatus = read?.visibleFields.includes("lastStatus") === true;
    if (!actions.read || readFieldsChanged) selected.value = undefined;
    const editorAction = editingId.value ? "edit" : "create";
    const nextFields =
      snapshot.entries
        .find((entry) => entry.resource === resource && entry.action === editorAction)
        ?.editableFields.filter((field) =>
          inputFields.includes(field as (typeof inputFields)[number]),
        ) ?? [];
    if (
      editorOpen.value &&
      (!actions[editorAction] ||
        !actions.read ||
        readFieldsChanged ||
        [...nextFields].sort().join("\u0000") !== [...editableFields.value].sort().join("\u0000"))
    ) {
      editorOpen.value = false;
      editingId.value = undefined;
    }
    permissionRevision.value++;
  });
  onBeforeUnmount(() => {
    disposed = true;
    stop();
    theme.stop();
  });

  async function initialize() {
    initFailed.value = false;
    try {
      await loading.withLoading(async () => {
        const context = await client.ready();
        if (disposed) return;
        theme.initialize(context);
        for (const action of actionNames) {
          actions[action] = await client.permissions.can(resource, action);
        }
        for (const action of executorActionNames) {
          executorActions[action] = await client.permissions.can(executorResource, action);
        }
        visible.name = client.permissions.canView(resource, "name");
        visible.lastStatus = client.permissions.canView(resource, "lastStatus");
        ready.value = true;
      }, t("loadingApp"));
    } catch (caught) {
      initFailed.value = true;
      await feedback.notifyError(caught, t("loadTasksFailed"));
    } finally {
      loading.reset();
    }
  }

  async function loadConfiguredExecutors() {
    if (!executorActions.read) return [];
    return await client.scheduledTasks.listConfiguredExecutors(true);
  }

  async function edit(row?: TaskRow) {
    if (busy.value) return;
    if (row?.managementMode === "app") {
      await feedback.tip.warning(t("appManagedEditWarn"));
      return;
    }
    busy.value = true;
    try {
      const access = row
        ? await client.scheduledTasks.editAccess(row.id)
        : await client.scheduledTasks.createAccess();
      const record = row ? await client.scheduledTasks.get(row.id) : emptyDraft();
      editableFields.value = access.editableFields;
      initial.value = record;
      editingId.value = row?.id;
      executors.value = [];
      configuredExecutors.value = await loadConfiguredExecutors().catch(() => []);
      if (
        access.editableFields.includes("targetService") &&
        access.editableFields.includes("executorKey")
      ) {
        let page = 1;
        while (true) {
          const result = await client.scheduledTasks.executors({ page, pageSize: 100 });
          executors.value.push(...result.items);
          if (executors.value.length >= result.total) break;
          if (!result.items.length) throw new Error(t("executorCatalogIncomplete"));
          page++;
        }
      }
      editorOpen.value = true;
    } catch (caught) {
      await feedback.notifyError(caught, t("openEditorFailed"));
    } finally {
      busy.value = false;
    }
  }

  async function save(draft: TaskDraft): Promise<boolean> {
    if (busy.value) return false;
    busy.value = true;
    try {
      if (editingId.value) {
        if (!draft.revision) throw new Error(t("missingTaskRevisionEdit"));
        await client.scheduledTasks.update(editingId.value, { ...draft, revision: draft.revision });
      } else {
        await client.scheduledTasks.create(draft);
      }
      editorOpen.value = false;
      selected.value = undefined;
      await feedback.tip.success(t("taskSavedSuccess"));
      return true;
    } catch (caught) {
      await feedback.notifyError(caught, t("saveTaskFailed"));
      return false;
    } finally {
      busy.value = false;
    }
  }

  async function run(row: TaskRow): Promise<boolean> {
    if (busy.value) return false;
    if (row.managementMode === "app") {
      await feedback.tip.warning(t("appManagedRunWarn"));
      return false;
    }
    busy.value = true;
    try {
      if (!row.revision) throw new Error(t("missingTaskRevisionRefresh"));
      await client.scheduledTasks.run(row.id, row.revision);
      await feedback.tip.success(t("taskQueuedSuccess"));
      selected.value = row;
      return true;
    } catch (caught) {
      await feedback.notifyError(caught, t("runTaskFailed"));
      return false;
    } finally {
      busy.value = false;
    }
  }

  async function toggle(row: TaskRow): Promise<boolean> {
    if (busy.value) return false;
    if (row.managementMode === "app") {
      await feedback.tip.warning(t("appManagedToggleWarn"));
      return false;
    }
    busy.value = true;
    try {
      const access = await client.scheduledTasks.editAccess(row.id);
      if (!access.editableFields.includes("enabled")) throw new Error(t("missingTogglePermission"));
      if (!row.revision || row.enabled === undefined) {
        throw new Error(t("missingTaskStateRevision"));
      }
      await client.scheduledTasks.update(row.id, { revision: row.revision, enabled: !row.enabled });
      await feedback.tip.success(t(row.enabled ? "taskPausedSuccess" : "taskEnabledSuccess"));
      return true;
    } catch (caught) {
      await feedback.notifyError(caught, t("toggleTaskFailed"));
      return false;
    } finally {
      busy.value = false;
    }
  }

  async function remove(row: TaskRow): Promise<boolean> {
    if (busy.value) return false;
    if (row.managementMode === "app") {
      await feedback.tip.warning(t("appManagedRemoveWarn"));
      return false;
    }
    busy.value = true;
    try {
      if (!row.revision) throw new Error(t("missingTaskRevisionRefresh"));
      await client.scheduledTasks.remove(row.id, row.revision);
      if (selected.value?.id === row.id) selected.value = undefined;
      await feedback.tip.success(t("taskDeletedSuccess"));
      return true;
    } catch (caught) {
      await feedback.notifyError(caught, t("deleteTaskFailed"));
      return false;
    } finally {
      busy.value = false;
    }
  }

  return {
    ready,
    busy,
    initFailed,
    loading,
    feedback,
    editorOpen,
    editingId,
    editableFields,
    initial,
    executors,
    configuredExecutors,
    selected,
    actions,
    executorActions,
    visible,
    permissionRevision,
    initialize,
    edit,
    save,
    run,
    toggle,
    remove,
  };
}
