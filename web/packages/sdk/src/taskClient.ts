import type {
  DesktopMethod,
  DesktopTaskCompletion,
  DesktopTaskCreateInput,
  DesktopTaskListOptions,
  DesktopTaskPage,
  DesktopTasks,
  DesktopTaskUpdateInput,
} from "@desktop/contracts";

type Call = <T>(method: DesktopMethod, params?: unknown, timeoutMs?: number) => Promise<T>;

export function createTaskClient(call: Call): DesktopTasks {
  return {
    create: (input: DesktopTaskCreateInput) => call("tasks.create", { input }),
    update: (id: string, input: DesktopTaskUpdateInput) => call("tasks.update", { id, input }),
    complete: (id: string, completion?: DesktopTaskCompletion) =>
      call("tasks.complete", { id, completion }, 60_000),
    fail: (id: string, error: string, retryable?: boolean) =>
      call("tasks.fail", { id, error, retryable }),
    list: (options?: DesktopTaskListOptions): Promise<DesktopTaskPage> =>
      call("tasks.list", { options }),
    open: (id: string) => call("tasks.open", { id }),
  };
}
