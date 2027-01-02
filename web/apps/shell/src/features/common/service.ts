import { ref, type Ref } from "vue";
import { createSnowflakeId, type AppManifest, type DesktopWindow } from "@desktop/core";
import type {
  DesktopAttachment,
  DesktopAttachmentPickOptions,
  DesktopDataInvalidation,
  DesktopDiagnosticReport,
  DesktopNamedWorkspace,
  DesktopReminder,
  DesktopReminderInput,
  StorageService,
} from "@desktop/contracts";
import type { DesktopLayout } from "../desktop/layout";
import {
  parseWorkspace,
  restoreWindow,
  snapshotWorkspace,
  type Workspace,
} from "../desktop/workspace";

const REMINDER_PREFIX = "common-reminder:";
const WORKSPACES_KEY = "named-workspaces:v1";
const MAX_ATTACHMENT_BYTES = 20 * 1024 * 1024;

interface StoredWorkspace extends DesktopNamedWorkspace {
  workspace: Workspace;
  layout: DesktopLayout;
}

export interface PickerRequest {
  options: Required<Pick<DesktopAttachmentPickOptions, "multiple" | "maxFiles" | "maxFileBytes">> &
    DesktopAttachmentPickOptions;
  resolve(value: DesktopAttachment[]): void;
  reject(reason: Error): void;
}

export interface CommonServiceOptions {
  storage(): StorageService | undefined;
  environmentId(): string;
  desktopVersion(): string;
  apps(): AppManifest[];
  windows: DesktopWindow[];
  layout(): DesktopLayout;
  updateLayout(value: DesktopLayout): void;
  open(
    app: AppManifest,
    params?: Record<string, string | number | boolean | null>,
  ): Promise<DesktopWindow | undefined>;
  close(item: DesktopWindow, force?: boolean): Promise<boolean>;
  reorder(): void;
  confirm(message: string, title: string, confirmText: string): Promise<boolean>;
  emitReminder(value: DesktopReminder): void;
  emitInvalidation(value: DesktopDataInvalidation): void;
  storageStatus(): DesktopDiagnosticReport["storage"];
}

function failure(code: string, message: string, status = 400): Error {
  return Object.assign(new Error(message), { code, status });
}

function cleanName(value: string, label: string): string {
  const result = value.trim();
  if (!result || result.length > 60)
    throw failure("INVALID_ARGUMENT", `${label}需要填写且最多 60 个字符`);
  return result;
}

function validResource(value: string): string {
  const result = value.trim().toLowerCase();
  if (!/^[a-z][a-z0-9]*(?:[._:-][a-z0-9]+){0,7}$/.test(result) || result.length > 120)
    throw failure("INVALID_ARGUMENT", "资源名称格式无效");
  return result;
}

function clone<T>(value: T): T {
  return JSON.parse(JSON.stringify(value)) as T;
}

export function createCommonServices(options: CommonServiceOptions) {
  const reminders = ref<DesktopReminder[]>([]);
  const reminderCenterOpen = ref(false);
  const workspaceManagerOpen = ref(false);
  const feedbackOpen = ref(false);
  const feedbackDescription = ref("");
  const picker = ref<PickerRequest>();
  const preview = ref<DesktopAttachment>();
  let epoch = 0;
  let timer: ReturnType<typeof setInterval> | undefined;
  let workspaceWrite = Promise.resolve();

  async function initialize(): Promise<void> {
    const expected = ++epoch;
    reminders.value = [];
    const storage = options.storage();
    if (!storage) return;
    let cursor: string | undefined;
    const values: DesktopReminder[] = [];
    do {
      const page = await storage.list<DesktopReminder>({
        prefix: REMINDER_PREFIX,
        cursor,
        limit: 100,
      });
      values.push(...page.items.map((item) => item.value).filter(validReminder));
      cursor = page.cursor ?? undefined;
    } while (cursor && expected === epoch);
    if (expected !== epoch) return;
    reminders.value = values.sort((a, b) => a.dueAt.localeCompare(b.dueAt));
    await processDue();
    clearInterval(timer);
    timer = setInterval(() => void processDue(), 1_000);
  }

  function reset(reason = "桌面会话已结束"): void {
    epoch++;
    clearInterval(timer);
    timer = undefined;
    reminders.value = [];
    reminderCenterOpen.value = false;
    workspaceManagerOpen.value = false;
    feedbackOpen.value = false;
    picker.value?.reject(failure("SESSION_ENDED", reason, 409));
    picker.value = undefined;
    preview.value = undefined;
  }

  async function saveReminder(value: DesktopReminder): Promise<void> {
    const storage = options.storage();
    if (!storage) throw failure("NOT_READY", "桌面服务尚未就绪", 409);
    await storage.set(`${REMINDER_PREFIX}${value.id}`, value, { ttlMs: null });
    const index = reminders.value.findIndex((item) => item.id === value.id);
    if (index >= 0) reminders.value[index] = value;
    else reminders.value.push(value);
    reminders.value.sort((a, b) => a.dueAt.localeCompare(b.dueAt));
  }

  async function processDue(): Promise<void> {
    const due = reminders.value.filter(
      (item) => item.status === "scheduled" && Date.parse(item.dueAt) <= Date.now(),
    );
    for (const item of due) {
      const fired = { ...item, status: "fired" as const };
      await saveReminder(fired);
      options.emitReminder(clone(fired));
    }
  }

  function reminderApi(appId: string) {
    const owned = (id: string) => {
      const value = reminders.value.find((item) => item.id === id && item.appId === appId);
      if (!value) throw failure("NOT_FOUND", "提醒不存在", 404);
      return value;
    };
    return {
      async schedule(input: DesktopReminderInput): Promise<DesktopReminder> {
        const title = cleanName(input?.title ?? "", "提醒标题");
        const due = Date.parse(input?.dueAt ?? "");
        if (!Number.isFinite(due) || due < Date.now() - 60_000)
          throw failure("INVALID_ARGUMENT", "提醒时间无效或已经过期");
        if (input.body !== undefined && input.body.length > 500)
          throw failure("INVALID_ARGUMENT", "提醒内容最多 500 个字符");
        const value: DesktopReminder = {
          id: createSnowflakeId(),
          appId,
          title,
          ...(input.body?.trim() ? { body: input.body.trim() } : {}),
          dueAt: new Date(due).toISOString(),
          ...(input.openParams ? { openParams: { ...input.openParams } } : {}),
          createdAt: new Date().toISOString(),
          status: "scheduled",
        };
        await saveReminder(value);
        return value;
      },
      list: async () => reminders.value.filter((item) => item.appId === appId).map(clone),
      async cancel(id: string): Promise<void> {
        owned(id);
        await options.storage()?.remove(`${REMINDER_PREFIX}${id}`);
        reminders.value = reminders.value.filter((item) => item.id !== id);
      },
      async snooze(id: string, minutes: number): Promise<DesktopReminder> {
        const value = {
          ...owned(id),
          dueAt: new Date(Date.now() + minutes * 60_000).toISOString(),
          status: "scheduled" as const,
        };
        await saveReminder(value);
        return value;
      },
      async dismiss(id: string): Promise<void> {
        await saveReminder({ ...owned(id), status: "dismissed" });
      },
      async openCenter(): Promise<void> {
        reminderCenterOpen.value = true;
      },
    };
  }

  function publish(resource: string, sourceAppId: string, sourceInstanceId?: string): void {
    options.emitInvalidation({
      resource: validResource(resource),
      eventId: `local:${createSnowflakeId()}`,
      sourceAppId,
      ...(sourceInstanceId ? { sourceInstanceId } : {}),
      occurredAt: new Date().toISOString(),
    });
  }

  function pick(input: DesktopAttachmentPickOptions = {}): Promise<DesktopAttachment[]> {
    if (picker.value) return Promise.reject(failure("BUSY", "另一个附件选择器正在使用中", 409));
    const maxFiles = input.multiple ? Math.min(Math.max(input.maxFiles ?? 5, 1), 20) : 1;
    const maxFileBytes = Math.min(
      Math.max(input.maxFileBytes ?? MAX_ATTACHMENT_BYTES, 1),
      MAX_ATTACHMENT_BYTES,
    );
    return new Promise((resolve, reject) => {
      picker.value = {
        options: { ...input, multiple: input.multiple === true, maxFiles, maxFileBytes },
        resolve,
        reject,
      };
    });
  }

  function completePicker(files: File[]): void {
    const request = picker.value;
    if (!request) return;
    const selected = files.slice(0, request.options.maxFiles);
    const tooLarge = selected.find((file) => file.size > request.options.maxFileBytes);
    if (tooLarge) throw failure("FILE_TOO_LARGE", `“${tooLarge.name}”超过单文件大小限制`);
    const accept = request.options.accept?.map((value) => value.toLowerCase()) ?? [];
    const rejected = selected.find((file) => accept.length && !accepted(file, accept));
    if (rejected) throw failure("FILE_TYPE_NOT_ALLOWED", `“${rejected.name}”的文件类型不受支持`);
    picker.value = undefined;
    request.resolve(
      selected.map((file) => ({
        id: createSnowflakeId(),
        name: file.name,
        type: file.type || "application/octet-stream",
        size: file.size,
        lastModified: file.lastModified,
        blob: file,
      })),
    );
  }

  function cancelPicker(): void {
    const request = picker.value;
    picker.value = undefined;
    request?.resolve([]);
  }

  function previewAttachment(value: DesktopAttachment): void {
    if (!value || !(value.blob instanceof Blob) || value.blob.size > MAX_ATTACHMENT_BYTES)
      throw failure("INVALID_ARGUMENT", "附件预览数据无效");
    preview.value = value;
  }

  async function readWorkspaces(): Promise<StoredWorkspace[]> {
    const value = await options.storage()?.get<StoredWorkspace[]>(WORKSPACES_KEY);
    if (!Array.isArray(value?.value)) return [];
    return value.value
      .filter((item) => item && typeof item.id === "string" && typeof item.name === "string")
      .slice(0, 20);
  }

  async function writeWorkspaces(values: StoredWorkspace[]): Promise<void> {
    workspaceWrite = workspaceWrite
      .catch(() => undefined)
      .then(async () => {
        await options.storage()?.set(WORKSPACES_KEY, values, { ttlMs: null });
      });
    await workspaceWrite;
  }

  const publicWorkspace = (value: StoredWorkspace): DesktopNamedWorkspace => ({
    id: value.id,
    name: value.name,
    windowCount: value.workspace.windows.length,
    createdAt: value.createdAt,
    updatedAt: value.updatedAt,
  });

  const workspaces = {
    async list(): Promise<DesktopNamedWorkspace[]> {
      return (await readWorkspaces()).map(publicWorkspace);
    },
    async save(name: string): Promise<DesktopNamedWorkspace> {
      const normalized = cleanName(name, "工作区名称");
      const values = await readWorkspaces();
      if (values.some((item) => item.name === normalized))
        throw failure("CONFLICT", "已存在同名工作区", 409);
      if (values.length >= 20) throw failure("LIMIT_EXCEEDED", "最多保存 20 个命名工作区", 409);
      const stamp = new Date().toISOString();
      const value: StoredWorkspace = {
        id: createSnowflakeId(),
        name: normalized,
        createdAt: stamp,
        updatedAt: stamp,
        windowCount: options.windows.length,
        workspace: snapshotWorkspace(options.windows),
        layout: clone(options.layout()),
      };
      await writeWorkspaces([...values, value]);
      return publicWorkspace(value);
    },
    async rename(id: string, name: string): Promise<DesktopNamedWorkspace> {
      const normalized = cleanName(name, "工作区名称");
      const values = await readWorkspaces();
      if (values.some((item) => item.id !== id && item.name === normalized))
        throw failure("CONFLICT", "已存在同名工作区", 409);
      const index = values.findIndex((item) => item.id === id);
      if (index < 0) throw failure("NOT_FOUND", "工作区不存在", 404);
      values[index] = { ...values[index]!, name: normalized, updatedAt: new Date().toISOString() };
      await writeWorkspaces(values);
      return publicWorkspace(values[index]!);
    },
    async apply(id: string): Promise<void> {
      const value = (await readWorkspaces()).find((item) => item.id === id);
      if (!value) throw failure("NOT_FOUND", "工作区不存在", 404);
      if (
        options.windows.some((item) => item.dirty) &&
        !(await options.confirm(
          "切换工作区会关闭当前窗口，未保存内容将丢失。仍然继续？",
          "切换工作区",
          "仍然切换",
        ))
      )
        return;
      for (const item of [...options.windows]) await options.close(item, true);
      options.updateLayout(clone(value.layout));
      for (const saved of parseWorkspace(value.workspace)) {
        const app = options.apps().find((item) => item.id === saved.appId);
        const window = app ? await options.open(app) : undefined;
        if (window) restoreWindow(window, saved, { width: innerWidth, height: innerHeight });
      }
      options.reorder();
      workspaceManagerOpen.value = false;
    },
    async remove(id: string): Promise<void> {
      const values = await readWorkspaces();
      if (!values.some((item) => item.id === id)) throw failure("NOT_FOUND", "工作区不存在", 404);
      await writeWorkspaces(values.filter((item) => item.id !== id));
    },
    async openManager(): Promise<void> {
      workspaceManagerOpen.value = true;
    },
  };

  async function openReminder(value: DesktopReminder): Promise<void> {
    const app = options.apps().find((item) => item.id === value.appId);
    if (app) await options.open(app, { ...(value.openParams ?? {}), reminderId: value.id });
    await reminderApi(value.appId).dismiss(value.id);
  }

  async function report(): Promise<DesktopDiagnosticReport> {
    return {
      generatedAt: new Date().toISOString(),
      desktopVersion: options.desktopVersion(),
      environmentId: options.environmentId(),
      browser: navigator.userAgent,
      online: navigator.onLine,
      storage: options.storageStatus(),
      modules: options.apps().map((app) => ({
        id: app.id,
        version: app.version,
        state: options.windows.some((item) => item.app.id === app.id)
          ? ("open" as const)
          : ("available" as const),
      })),
      windows: options.windows.map((item) => ({
        appId: item.app.id,
        status: item.status,
        dirty: item.dirty,
      })),
    };
  }

  async function downloadReport(description = ""): Promise<void> {
    const value = {
      report: await report(),
      ...(description.trim() ? { description: description.trim().slice(0, 2_000) } : {}),
    };
    const url = URL.createObjectURL(
      new Blob([JSON.stringify(value, null, 2)], { type: "application/json" }),
    );
    try {
      const link = document.createElement("a");
      link.href = url;
      link.download = `mistyberry-diagnostics-${new Date().toISOString().slice(0, 10)}.json`;
      link.click();
    } finally {
      setTimeout(() => URL.revokeObjectURL(url));
    }
  }

  return {
    reminders,
    reminderCenterOpen,
    workspaceManagerOpen,
    feedbackOpen,
    feedbackDescription,
    picker: picker as Ref<PickerRequest | undefined>,
    preview,
    initialize,
    reset,
    processDue,
    reminderApi,
    openReminder,
    publish,
    pick,
    completePicker,
    cancelPicker,
    previewAttachment,
    workspaces,
    report,
    downloadReport,
  };
}

function validReminder(value: DesktopReminder): boolean {
  return Boolean(
    value &&
    typeof value.id === "string" &&
    typeof value.appId === "string" &&
    Number.isFinite(Date.parse(value.dueAt)),
  );
}

function accepted(file: File, accept: string[]): boolean {
  const name = file.name.toLowerCase();
  const type = file.type.toLowerCase();
  return accept.some((value) =>
    value.startsWith(".")
      ? name.endsWith(value)
      : value.endsWith("/*")
        ? type.startsWith(value.slice(0, -1))
        : type === value,
  );
}
