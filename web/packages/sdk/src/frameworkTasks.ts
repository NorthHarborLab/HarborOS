import type {
  DesktopTask,
  DesktopTaskCompletion,
  DesktopTaskCreateInput,
  DesktopTasks,
} from "@desktop/contracts";

const bindings: DesktopTasks[] = [];
const MAX_RETAINED_RESULT_BYTES = 4 * 1024 * 1024;

/** Registers task APIs for framework-owned work such as grid exports. */
export function bindDesktopFrameworkTasks(tasks: DesktopTasks): () => void {
  bindings.push(tasks);
  let active = true;
  return () => {
    if (!active) return;
    active = false;
    const index = bindings.lastIndexOf(tasks);
    if (index >= 0) bindings.splice(index, 1);
  };
}

/** Returns task APIs owned by the most recently created live desktop client. */
export function desktopFrameworkTasks(): DesktopTasks | undefined {
  return bindings.at(-1);
}

export interface DesktopTrackedTask {
  task: DesktopTask;
  update(progress: number | null, detail?: string | null): Promise<DesktopTask>;
  complete(completion?: DesktopTaskCompletion): Promise<DesktopTask>;
  fail(error: unknown, retryable?: boolean): Promise<DesktopTask>;
}

export async function createDesktopTrackedTask(
  tasks: DesktopTasks,
  input: DesktopTaskCreateInput,
): Promise<DesktopTrackedTask> {
  const task = await tasks.create(input);
  return {
    task,
    update: (progress, detail) =>
      tasks.update(task.id, { progress, ...(detail === undefined ? {} : { detail }) }),
    complete: (completion) => tasks.complete(task.id, completion),
    fail: (error, retryable) => tasks.fail(task.id, errorMessage(error), retryable),
  };
}

export async function runDesktopTask<T>(
  tasks: DesktopTasks,
  input: DesktopTaskCreateInput,
  operation: (task: DesktopTrackedTask) => Promise<T>,
  completion?: (result: T) => DesktopTaskCompletion | Promise<DesktopTaskCompletion>,
): Promise<T> {
  const tracked = await createDesktopTrackedTask(tasks, input);
  let result: T;
  try {
    result = await operation(tracked);
  } catch (error) {
    await tracked.fail(error, input.retryable).catch(() => undefined);
    throw error;
  }
  let completed: DesktopTaskCompletion | undefined;
  try {
    completed = completion ? await completion(result) : undefined;
  } catch {
    await tracked
      .update(null, "任务已完成，但无法读取生成文件，未保留下载副本")
      .catch(() => undefined);
    await tracked.complete().catch(() => undefined);
    return result;
  }
  const bounded = boundedCompletion(completed);
  try {
    await tracked.complete(bounded);
  } catch {
    if (bounded?.bytes)
      await tracked
        .complete({
          fileName: bounded.fileName,
          mediaType: bounded.mediaType,
          size: bounded.bytes.byteLength,
          unavailableReason: "文件已生成，但任务中心未能保留副本",
        })
        .catch(() => undefined);
  }
  return result;
}

function boundedCompletion(
  completion: DesktopTaskCompletion | undefined,
): DesktopTaskCompletion | undefined {
  if (!completion?.bytes || completion.bytes.byteLength <= MAX_RETAINED_RESULT_BYTES)
    return completion;
  return {
    fileName: completion.fileName,
    mediaType: completion.mediaType,
    size: completion.bytes.byteLength,
    unavailableReason: "文件已直接下载；超过任务中心保留上限，未保存副本",
  };
}

function errorMessage(error: unknown): string {
  return error instanceof Error ? error.message : "Task failed";
}
