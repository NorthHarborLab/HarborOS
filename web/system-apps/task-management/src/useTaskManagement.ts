import type { ConfiguredTaskExecutorRecord, ScheduledTaskExecutor } from "@mistyberry/desktop-sdk";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { onBeforeUnmount, reactive, ref } from "vue";
import { client, errorMessage } from "./api";
import { emptyDraft } from "./definitions/fields";
import {
  actions as actionNames,
  executorActions as executorActionNames,
  executorResource,
  inputFields,
  resource,
} from "./definitions/permissions";
import type { TaskDraft, TaskRow } from "./definitions/types";

export function useTaskManagement() {
  const ready = ref(false),
    busy = ref(false),
    error = ref(""),
    notice = ref(""),
    editorError = ref(""),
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
    try {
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
    } catch (caught) {
      error.value = errorMessage(caught);
    }
  }
  async function loadConfiguredExecutors() {
    if (!executorActions.read) return [];
    return await client.scheduledTasks.listConfiguredExecutors(true);
  }
  async function edit(row?: TaskRow) {
    if (busy.value) return;
    if (row?.managementMode === "app") {
      error.value = "应用托管的定时任务请前往所属应用配置管理";
      return;
    }
    busy.value = true;
    editorError.value = "";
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
          if (!result.items.length) throw new Error("执行器目录分页不完整，请重试");
          page++;
        }
      }
      editorOpen.value = true;
    } catch (caught) {
      error.value = errorMessage(caught);
    } finally {
      busy.value = false;
    }
  }
  async function save(draft: TaskDraft): Promise<boolean> {
    if (busy.value) return false;
    busy.value = true;
    editorError.value = "";
    try {
      if (editingId.value) {
        if (!draft.revision) throw new Error("缺少任务版本，请重新打开编辑窗口");
        await client.scheduledTasks.update(editingId.value, { ...draft, revision: draft.revision });
      } else {
        await client.scheduledTasks.create(draft);
      }
      editorOpen.value = false;
      selected.value = undefined;
      notice.value = "任务已保存，调度配置即将生效";
      return true;
    } catch (caught) {
      editorError.value = errorMessage(caught);
      return false;
    } finally {
      busy.value = false;
    }
  }
  async function run(row: TaskRow): Promise<boolean> {
    if (busy.value) return false;
    if (row.managementMode === "app") {
      error.value = "应用托管的定时任务请前往所属应用执行";
      return false;
    }
    busy.value = true;
    error.value = "";
    try {
      if (!row.revision) throw new Error("缺少任务版本，请刷新后重试");
      await client.scheduledTasks.run(row.id, row.revision);
      notice.value = "已排队执行，可在执行历史中查看结果";
      selected.value = row;
      return true;
    } catch (caught) {
      error.value = errorMessage(caught);
      return false;
    } finally {
      busy.value = false;
    }
  }
  async function toggle(row: TaskRow): Promise<boolean> {
    if (busy.value) return false;
    if (row.managementMode === "app") {
      error.value = "应用托管的定时任务请前往所属应用启停";
      return false;
    }
    busy.value = true;
    error.value = "";
    try {
      const access = await client.scheduledTasks.editAccess(row.id);
      if (!access.editableFields.includes("enabled")) throw new Error("没有启停任务的字段权限");
      if (!row.revision || row.enabled === undefined) {
        throw new Error("缺少任务状态或版本，请刷新后重试");
      }
      await client.scheduledTasks.update(row.id, { revision: row.revision, enabled: !row.enabled });
      notice.value = row.enabled ? "已暂停自动执行" : "已启用自动执行";
      return true;
    } catch (caught) {
      error.value = errorMessage(caught);
      return false;
    } finally {
      busy.value = false;
    }
  }
  async function remove(row: TaskRow): Promise<boolean> {
    if (busy.value) return false;
    if (row.managementMode === "app") {
      error.value = "应用托管的定时任务请前往所属应用删除";
      return false;
    }
    busy.value = true;
    error.value = "";
    try {
      if (!row.revision) throw new Error("缺少任务版本，请刷新后重试");
      await client.scheduledTasks.remove(row.id, row.revision);
      if (selected.value?.id === row.id) selected.value = undefined;
      notice.value = "已删除手动任务";
      return true;
    } catch (caught) {
      error.value = errorMessage(caught);
      return false;
    } finally {
      busy.value = false;
    }
  }
  return {
    ready,
    busy,
    error,
    notice,
    editorError,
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
