import type { DesktopScheduledTasks, DesktopScheduledTaskMethod } from "@desktop/contracts";

export function createScheduledTasksClient(
  call: <T>(method: DesktopScheduledTaskMethod, params: object) => Promise<T>,
): DesktopScheduledTasks {
  return {
    list: (query) => call("scheduledTasks.list", { query }),
    get: (id) => call("scheduledTasks.get", { id }),
    executors: (query) => call("scheduledTasks.executors", { query }),
    history: (id, query) => call("scheduledTasks.history", { id, query }),
    createAccess: () => call("scheduledTasks.createAccess", {}),
    editAccess: (id) => call("scheduledTasks.editAccess", { id }),
    create: (input) => call("scheduledTasks.create", { input }),
    update: (id, input) => call("scheduledTasks.update", { id, input }),
    remove: (id, revision) => call("scheduledTasks.remove", { id, revision }),
    run: (id, revision) => call("scheduledTasks.run", { id, revision }),
    listConfiguredExecutors: (enabledOnly) =>
      call(
        "scheduledTasks.listConfiguredExecutors",
        enabledOnly === undefined ? {} : { enabledOnly },
      ),
    getConfiguredExecutor: (id) => call("scheduledTasks.getConfiguredExecutor", { id }),
    createConfiguredExecutor: (input) => call("scheduledTasks.createConfiguredExecutor", { input }),
    updateConfiguredExecutor: (id, input) =>
      call("scheduledTasks.updateConfiguredExecutor", { id, input }),
    deleteConfiguredExecutor: (id) => call("scheduledTasks.deleteConfiguredExecutor", { id }),
    secretOptions: () => call("scheduledTasks.secretOptions", {}),
  };
}
