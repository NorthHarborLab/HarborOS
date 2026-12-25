import { createSnowflakeId } from "@desktop/core";
import type {
  DesktopTask,
  DesktopTaskListOptions,
  DesktopTaskPage,
  DesktopTasks,
  StorageService,
} from "@desktop/contracts";

const STORAGE_PREFIX = "desktop-task:";
const RESULT_PREFIX = "desktop-task-result:";
const RESULT_CHUNK_BYTES = 128 * 1024;
const MAX_RESULT_BYTES = 4 * 1024 * 1024;
const MAX_HISTORY = 200;

export interface DesktopTaskServiceOptions {
  storage: StorageService;
  openApp(appId: string, params?: Record<string, string | number | boolean | null>): Promise<void>;
  canOpenApp?(appId: string): boolean;
  now?: () => Date;
}

export interface DesktopTaskService {
  forSource(appId: string, instanceId: string, requestCancel?: (id: string) => void): DesktopTasks;
  list(options?: DesktopTaskListOptions): Promise<DesktopTaskPage>;
  open(id: string): Promise<void>;
  cancel(id: string): Promise<void>;
  registerCancellation(id: string, cancel: () => void): () => void;
  interruptInstance(instanceId: string): Promise<void>;
  subscribe(listener: () => void): () => void;
  clear(): Promise<void>;
  clearHistory(ids?: readonly string[]): Promise<void>;
  dispose(): Promise<void>;
}

export function createDesktopTaskService(options: DesktopTaskServiceOptions): DesktopTaskService {
  const listeners = new Set<() => void>();
  const cancellations = new Map<string, () => void>();
  const now = options.now ?? (() => new Date());
  let write = Promise.resolve();
  let disposed = false;

  const queue = <T>(operation: () => Promise<T>): Promise<T> => {
    const next = write.then(operation, operation);
    write = next.then(
      () => undefined,
      () => undefined,
    );
    return next;
  };

  type StoredTask = DesktopTask & { ownerInstanceId: string };

  const initialized = queue(async () => {
    const rows = await storedTasks();
    const stamp = now().toISOString();
    await Promise.all(
      rows
        .filter((task) => task.status === "running")
        .map((task) =>
          save({
            ...task,
            status: "interrupted",
            error: "桌面会话已刷新，任务中断",
            updatedAt: stamp,
            completedAt: stamp,
          }),
        ),
    );
  });

  async function readStored(id: string): Promise<StoredTask> {
    const value = await options.storage.get<StoredTask>(`${STORAGE_PREFIX}${id}`);
    if (!value) throw taskError("NOT_FOUND", "任务不存在", 404);
    return value.value;
  }

  async function read(id: string): Promise<DesktopTask> {
    return publicTask(await readStored(id));
  }

  async function save(task: StoredTask): Promise<DesktopTask> {
    await options.storage.set(`${STORAGE_PREFIX}${task.id}`, task, { ttlMs: null });
    if (task.status !== "running") cancellations.delete(task.id);
    for (const listener of listeners) listener();
    return publicTask(task);
  }

  async function owned(id: string, appId: string, instanceId: string): Promise<StoredTask> {
    const task = await readStored(id);
    if (task.sourceAppId !== appId || task.ownerInstanceId !== instanceId)
      throw taskError("FORBIDDEN", "不能操作其他应用实例的任务", 403);
    return task;
  }

  async function sourceOwned(id: string, appId: string): Promise<StoredTask> {
    const task = await readStored(id);
    if (task.sourceAppId !== appId) throw taskError("FORBIDDEN", "不能读取其他应用的任务", 403);
    return task;
  }

  function forSource(
    appId: string,
    instanceId: string,
    requestCancel?: (id: string) => void,
  ): DesktopTasks {
    if (!appId || !instanceId) throw taskError("INVALID_ARGUMENT", "任务来源不能为空", 400);
    return {
      create: (input) =>
        queue(async () => {
          active();
          const stamp = now().toISOString();
          const task: StoredTask = {
            id: createSnowflakeId(),
            sourceAppId: appId,
            title: input.title,
            detail: input.detail ?? null,
            status: "running",
            progress: null,
            error: null,
            retryable: input.retryable ?? false,
            createdAt: stamp,
            updatedAt: stamp,
            completedAt: null,
            result: null,
            ownerInstanceId: instanceId,
          };
          if (input.cancellable && requestCancel)
            cancellations.set(task.id, () => requestCancel(task.id));
          try {
            await save(task);
          } catch (error) {
            cancellations.delete(task.id);
            throw error;
          }
          await trimHistory();
          return publicTask(task);
        }),
      update: (id, input) =>
        queue(async () => {
          active();
          const task = await owned(id, appId, instanceId);
          if (task.status !== "running") throw conflict("已结束的任务不能更新");
          return save({
            ...task,
            ...input,
            updatedAt: now().toISOString(),
          });
        }),
      complete: (id, completion) =>
        queue(async () => {
          active();
          const task = await owned(id, appId, instanceId);
          if (task.status !== "running") throw conflict("任务已经结束");
          let result = null;
          let detail = task.detail;
          if (completion?.bytes) {
            const retained = await retainResult(id, completion.bytes);
            result = {
              fileName: completion.fileName!,
              mediaType: completion.mediaType ?? "application/octet-stream",
              size: completion.bytes.byteLength,
              available: retained,
            };
            if (!retained)
              detail = `${task.detail ? `${task.detail} · ` : ""}文件未保留，请在来源应用中重新导出`;
          } else if (completion?.fileName && completion.size !== undefined) {
            result = {
              fileName: completion.fileName,
              mediaType: completion.mediaType ?? "application/octet-stream",
              size: completion.size,
              available: false,
            };
            detail = `${task.detail ? `${task.detail} · ` : ""}${completion.unavailableReason ?? "文件未保留，请在来源应用中重新导出"}`;
          } else if (completion?.fileName) {
            throw taskError("INVALID_ARGUMENT", "下载结果缺少文件内容", 400);
          }
          const stamp = now().toISOString();
          try {
            return await save({
              ...task,
              status: "completed",
              progress: result ? 100 : task.progress,
              detail,
              updatedAt: stamp,
              completedAt: stamp,
              result,
            });
          } catch (error) {
            if (result?.available) await removeResult(id);
            throw error;
          }
        }),
      fail: (id, error, retryable) =>
        queue(async () => {
          active();
          const task = await owned(id, appId, instanceId);
          if (task.status !== "running") throw conflict("任务已经结束");
          const stamp = now().toISOString();
          return save({
            ...task,
            status: "failed",
            error,
            retryable: retryable ?? task.retryable,
            updatedAt: stamp,
            completedAt: stamp,
          });
        }),
      list: (listOptions) => listOwned(appId, listOptions),
      open: async (id) => {
        const task = await sourceOwned(id, appId);
        await openTask(task);
      },
    };
  }

  async function list(listOptions: DesktopTaskListOptions = {}): Promise<DesktopTaskPage> {
    await initialized;
    return pageTasks(
      (await storedTasks()).map((task) => ({
        ...publicTask(task),
        cancellable: cancellations.has(task.id),
      })),
      listOptions,
    );
  }

  function pageTasks(rows: DesktopTask[], listOptions: DesktopTaskListOptions): DesktopTaskPage {
    const filtered = listOptions.status
      ? rows.filter((task) => task.status === listOptions.status)
      : rows;
    filtered.sort((left, right) => right.createdAt.localeCompare(left.createdAt));
    const offset = decodeCursor(listOptions.cursor);
    const limit = Math.min(Math.max(listOptions.limit ?? 50, 1), 100);
    const items = filtered.slice(offset, offset + limit);
    return {
      items,
      cursor: offset + limit < filtered.length ? encodeCursor(offset + limit) : null,
    };
  }

  async function storedTasks(): Promise<StoredTask[]> {
    const rows: StoredTask[] = [];
    let cursor: string | undefined;
    do {
      const page = await options.storage.list<StoredTask>({
        prefix: STORAGE_PREFIX,
        cursor,
        limit: 100,
      });
      rows.push(...page.items.map((item) => item.value));
      cursor = page.cursor ?? undefined;
    } while (cursor);
    return rows;
  }

  async function listOwned(
    appId: string,
    listOptions: DesktopTaskListOptions = {},
  ): Promise<DesktopTaskPage> {
    await initialized;
    const rows = (await storedTasks()).filter((task) => task.sourceAppId === appId).map(publicTask);
    return pageTasks(rows, listOptions);
  }

  async function openTask(task: DesktopTask): Promise<void> {
    if (options.canOpenApp && !options.canOpenApp(task.sourceAppId))
      throw taskError("FORBIDDEN", "当前无权打开任务来源应用", 403);
    if (task.status === "completed" && task.result?.available) {
      const bytes = await loadResult(task.id, task.result.size);
      if (!bytes) {
        const internal = await readStored(task.id);
        await save({ ...internal, result: { ...task.result, available: false } });
        throw taskError("NOT_FOUND", "下载文件已被清理，请重新生成", 404);
      }
      download(bytes, task.result.fileName, task.result.mediaType);
      return;
    }
    await options.openApp(task.sourceAppId, {
      taskId: task.id,
      ...(task.retryable && (task.status === "failed" || task.status === "interrupted")
        ? { retryTask: true }
        : {}),
    });
  }

  async function interruptInstance(instanceId: string): Promise<void> {
    await queue(async () => {
      const page = await storedTasks();
      const stamp = now().toISOString();
      await Promise.all(
        page
          .filter((task) => task.ownerInstanceId === instanceId && task.status === "running")
          .map((task) =>
            save({
              ...task,
              status: "interrupted",
              error: "来源应用已关闭，任务中断",
              updatedAt: stamp,
              completedAt: stamp,
            }),
          ),
      );
    });
  }

  async function trimHistory(): Promise<void> {
    const rows = await storedTasks();
    rows.sort((left, right) => right.createdAt.localeCompare(left.createdAt));
    if (rows.length <= MAX_HISTORY) return;
    for (const task of rows.filter((row) => row.status !== "running").slice(MAX_HISTORY)) {
      await options.storage.remove(`${STORAGE_PREFIX}${task.id}`);
      await removeResult(task.id);
    }
  }

  async function clear(): Promise<void> {
    await queue(async () => {
      const page = await storedTasks();
      await Promise.all(page.map((task) => options.storage.remove(`${STORAGE_PREFIX}${task.id}`)));
      await Promise.all(page.map((task) => removeResult(task.id)));
      for (const listener of listeners) listener();
    });
  }

  async function clearHistory(ids?: readonly string[]): Promise<void> {
    await queue(async () => {
      active();
      const rows = await storedTasks();
      const selected = ids ? rows.filter((task) => ids.includes(task.id)) : rows;
      if (ids && selected.some((task) => task.status === "running"))
        throw conflict("进行中的任务不能清理");
      try {
        for (const task of selected.filter((item) => item.status !== "running")) {
          const keys = [`${STORAGE_PREFIX}${task.id}`];
          let cursor: string | undefined;
          do {
            const page = await options.storage.list({
              prefix: `${RESULT_PREFIX}${task.id}:`,
              cursor,
              limit: 100,
            });
            keys.push(...page.items.map((item) => item.key));
            cursor = page.cursor ?? undefined;
          } while (cursor);
          await options.storage.batch(keys.map((key) => ({ type: "remove" as const, key })));
        }
      } finally {
        for (const listener of listeners) listener();
      }
    });
  }

  async function dispose(): Promise<void> {
    if (disposed) return;
    await queue(async () => {
      if (disposed) return;
      const page = await storedTasks();
      const stamp = now().toISOString();
      await Promise.all(
        page
          .filter((task) => task.status === "running")
          .map((task) =>
            save({
              ...task,
              status: "interrupted",
              error: "桌面会话已结束，任务中断",
              updatedAt: stamp,
              completedAt: stamp,
            }),
          ),
      );
      disposed = true;
      cancellations.clear();
      listeners.clear();
    });
  }

  function active(): void {
    if (disposed) throw taskError("SESSION_ENDED", "桌面会话已结束", 409);
  }

  async function retainResult(id: string, bytes: Uint8Array): Promise<boolean> {
    if (bytes.byteLength > MAX_RESULT_BYTES) return false;
    const operations = [];
    for (
      let offset = 0, chunk = 0;
      offset < bytes.byteLength;
      offset += RESULT_CHUNK_BYTES, chunk++
    )
      operations.push({
        type: "set" as const,
        key: resultKey(id, chunk),
        value: encodeBytes(bytes.subarray(offset, offset + RESULT_CHUNK_BYTES)),
        ttlMs: null,
      });
    try {
      await options.storage.batch(operations);
      return true;
    } catch (error) {
      if (isQuota(error)) return false;
      throw error;
    }
  }

  async function loadResult(id: string, size: number): Promise<Uint8Array | undefined> {
    const output = new Uint8Array(size);
    let offset = 0;
    for (let chunk = 0; chunk < Math.ceil(size / RESULT_CHUNK_BYTES); chunk++) {
      const stored = await options.storage.get<string>(resultKey(id, chunk));
      if (!stored) return undefined;
      const bytes = decodeBytes(stored.value);
      if (offset + bytes.byteLength > size) return undefined;
      output.set(bytes, offset);
      offset += bytes.byteLength;
    }
    return offset === size ? output : undefined;
  }

  async function removeResult(id: string): Promise<void> {
    let cursor: string | undefined;
    do {
      const page = await options.storage.list({
        prefix: `${RESULT_PREFIX}${id}:`,
        cursor,
        limit: 100,
      });
      await Promise.all(page.items.map((item) => options.storage.remove(item.key)));
      cursor = page.cursor ?? undefined;
    } while (cursor);
  }

  return {
    forSource,
    list,
    open: async (id) => openTask(await read(id)),
    async cancel(id) {
      const task = await readStored(id);
      if (task.status !== "running") throw conflict("任务已经结束");
      const cancel = cancellations.get(id);
      if (!cancel) throw conflict("该任务当前不能取消");
      cancel();
    },
    registerCancellation(id, cancel) {
      cancellations.set(id, cancel);
      for (const listener of listeners) listener();
      return () => {
        if (cancellations.get(id) === cancel) cancellations.delete(id);
      };
    },
    interruptInstance,
    subscribe(listener) {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    clear,
    clearHistory,
    dispose,
  };
}

function download(bytes: Uint8Array, fileName: string, mediaType: string): void {
  const url = URL.createObjectURL(new Blob([bytes.slice().buffer], { type: mediaType }));
  const anchor = document.createElement("a");
  anchor.href = url;
  anchor.download = fileName;
  anchor.rel = "noopener";
  anchor.click();
  setTimeout(() => URL.revokeObjectURL(url), 0);
}

function publicTask(task: DesktopTask & { ownerInstanceId: string }): DesktopTask {
  const { ownerInstanceId, ...value } = task;
  void ownerInstanceId;
  return value;
}

function encodeBytes(bytes: Uint8Array): string {
  let binary = "";
  for (let offset = 0; offset < bytes.length; offset += 8192)
    binary += String.fromCharCode(...bytes.subarray(offset, offset + 8192));
  return btoa(binary);
}

function decodeBytes(value: string): Uint8Array {
  const binary = atob(value);
  return Uint8Array.from(binary, (character) => character.charCodeAt(0));
}

function resultKey(id: string, chunk: number): string {
  return `${RESULT_PREFIX}${id}:${String(chunk).padStart(3, "0")}`;
}

function isQuota(error: unknown): boolean {
  return Boolean(
    error && typeof error === "object" && "code" in error && error.code === "QUOTA_EXCEEDED",
  );
}

function encodeCursor(offset: number): string {
  return btoa(String(offset));
}

function decodeCursor(cursor?: string): number {
  if (!cursor) return 0;
  const value = Number(atob(cursor));
  if (!Number.isSafeInteger(value) || value < 0)
    throw taskError("INVALID_ARGUMENT", "游标无效", 400);
  return value;
}

function conflict(message: string): Error {
  return taskError("CONFLICT", message, 409);
}

function taskError(code: string, message: string, status: number): Error {
  return Object.assign(new Error(message), { code, status });
}
