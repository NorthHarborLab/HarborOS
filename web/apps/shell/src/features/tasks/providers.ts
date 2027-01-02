import type { DesktopLocalDeleteJob } from "@desktop/contracts";
import { parseLocalDeleteJob, parseLocalPage } from "../storageAdmin/localFiles";
import { request, requestBlob } from "../auth/api";
import { parseAiJson } from "../aiAdmin/json";
import {
  defined,
  fieldDetail,
  identifier,
  labelValue,
  optionalInteger,
  optionalText,
  optionalTimestamp,
  pageEnvelope,
  parseAiJob,
  parseAuditExport,
  record,
  stringArray,
  visibleTimestamp,
  type AiJobDto,
  type AuditExportDto,
} from "./providerParsing";
import {
  ACTIVE_TASK_STATUSES,
  serverTaskId,
  statusText,
  type ServerTaskProvider,
  type ServerTaskResource,
  type UnifiedTask,
  type UnifiedTaskStatus,
} from "./models";

interface ProviderOptions {
  permissions(): readonly string[];
}

export function createServerTaskProviders(options: ProviderOptions): ServerTaskProvider[] {
  return [
    aiJobProvider(options),
    localDeleteProvider(),
    auditExportProvider(options, "person"),
    auditExportProvider(options, "system"),
  ];
}

function aiJobProvider(options: ProviderOptions): ServerTaskProvider {
  const resource = "ai.job" as const;
  const endpoint = "/api/ai/jobs";
  return {
    resource,
    permission: "ai.job/read",
    async list(offset, limit, view) {
      const page = Math.floor(offset / limit) + 1;
      const value = await aiJson(`${endpoint}?page=${page}&pageSize=${limit}&view=${view}`);
      const envelope = pageEnvelope(value, parseAiJob);
      return {
        total: envelope.total,
        items: envelope.items.map((item) =>
          aiJobTask(
            item,
            envelope.readableFields,
            envelope.exportableFields,
            options.permissions(),
          ),
        ),
      };
    },
    async detail(id) {
      const value = record(await aiJson(`${endpoint}/${encodeURIComponent(id)}`));
      const item = parseAiJob(value);
      return aiJobTask(
        item,
        Object.keys(value),
        stringArray(value.exportableFields),
        options.permissions(),
      );
    },
    async cancel(id) {
      await aiJson(`${endpoint}/${encodeURIComponent(id)}/cancel`, {
        method: "POST",
        body: "{}",
      });
    },
    async download(id, format = "json") {
      if (format !== "json" && format !== "text") throw new Error("不支持的任务结果格式");
      return [
        await fetchDownload(
          `${endpoint}/${encodeURIComponent(id)}/result?format=${format}`,
          `ai-job-${id}.${format === "text" ? "txt" : "json"}`,
        ),
      ];
    },
  };
}

function aiJobTask(
  item: AiJobDto,
  readableFields: readonly string[],
  exportableFields: readonly string[],
  permissions: readonly string[],
): UnifiedTask {
  const id = identifier(item.id);
  const rawStatus = optionalText(item.status);
  const status = normalizeStatus(rawStatus ?? "unknown");
  const cancellationRequested = item.cancellationRequested === true;
  const downloadFormats = [{ label: "下载 JSON", value: "json" }];
  if (
    item.result?.message?.parts.some(
      (part) => part.type === "text" && typeof part.text === "string" && part.text.trim(),
    )
  )
    downloadFormats.push({ label: "下载文本", value: "text" });
  return task({
    resource: "ai.job",
    id,
    title: "AI 异步任务",
    detail: readableFields.includes("invocationId")
      ? labelValue("调用", optionalText(item.invocationId))
      : null,
    status,
    rawStatus: rawStatus ?? null,
    statusReadable: rawStatus !== undefined,
    createdAt: visibleTimestamp(item.createdAt, readableFields, "createdAt"),
    completedAt: visibleTimestamp(item.completedAt, readableFields, "completedAt"),
    error: readableFields.includes("errorCode") ? (optionalText(item.errorCode) ?? null) : null,
    cancellationRequested,
    canCancel:
      permissions.includes("ai.job/cancel") &&
      !cancellationRequested &&
      ["queued", "running"].includes(status),
    canDownload:
      permissions.includes("ai.job/download") &&
      status === "succeeded" &&
      exportableFields.includes("result"),
    details: [
      fieldDetail("尝试次数", item.attemptCount),
      fieldDetail("错误代码", item.errorCode),
      fieldDetail("结果", item.result),
    ].filter(defined),
    downloadFormats,
  });
}

function auditExportProvider(
  options: ProviderOptions,
  kind: "person" | "system",
): ServerTaskProvider {
  const permissionResource = kind === "person" ? "audit.event" : "audit.system";
  const resource = `${permissionResource}-export` as ServerTaskResource;
  const endpoint = "/api/audit/exports";
  return {
    resource,
    permission: `${permissionResource}/export`,
    async list(offset, limit, view) {
      const value = await json(
        `${endpoint}?kind=${kind}&offset=${offset}&limit=${limit}&view=${view}`,
      );
      const envelope = pageEnvelope(value, parseAuditExport);
      return {
        total: envelope.total,
        items: envelope.items.map((item) => auditTask(item, resource, kind, options.permissions())),
      };
    },
    async detail(id) {
      return auditTask(
        parseAuditExport(await json(`${endpoint}/${encodeURIComponent(id)}`)),
        resource,
        kind,
        options.permissions(),
      );
    },
    async cancel(id) {
      await json(`${endpoint}/${encodeURIComponent(id)}/cancel`, { method: "POST", body: "{}" });
    },
    async download(id) {
      const current = parseAuditExport(await json(`${endpoint}/${encodeURIComponent(id)}`));
      if (optionalText(current.status) === "succeeded")
        await json(`${endpoint}/${encodeURIComponent(id)}/publish`, {
          method: "POST",
          body: "{}",
        });
      return [
        await fetchDownload(
          `${endpoint}/${encodeURIComponent(id)}/download`,
          `audit-${kind}-${id}.csv`,
        ),
      ];
    },
  };
}

function auditTask(
  item: AuditExportDto,
  resource: ServerTaskResource,
  kind: "person" | "system",
  permissions: readonly string[],
): UnifiedTask {
  const id = identifier(item.id);
  const status = normalizeStatus(optionalText(item.status) ?? "unknown");
  const cancellationRequested = item.cancellationRequested === true;
  const allowed = permissions.includes(
    `${kind === "person" ? "audit.event" : "audit.system"}/export`,
  );
  return task({
    resource,
    id,
    title: kind === "person" ? "人员审计导出" : "系统操作审计导出",
    detail: typeof item.rowCount === "number" ? `${item.rowCount} 行` : null,
    status,
    rawStatus: item.status,
    progress: optionalInteger(item.progress) ?? null,
    createdAt: optionalTimestamp(item.createdAt),
    completedAt: optionalTimestamp(item.completedAt),
    error: optionalText(item.errorMessage) ?? optionalText(item.errorCode) ?? null,
    cancellationRequested,
    canCancel: allowed && !cancellationRequested && ACTIVE_TASK_STATUSES.has(status),
    canDownload:
      allowed &&
      ["succeeded", "published"].includes(String(item.status)) &&
      Date.parse(item.expiresAt) > Date.now(),
    details: [
      fieldDetail("数据行数", item.rowCount),
      fieldDetail("尝试次数", item.attemptCount),
      fieldDetail("过期时间", item.expiresAt),
    ].filter(defined),
  });
}

function task(input: {
  resource: ServerTaskResource;
  id: string;
  title: string;
  detail: string | null;
  status: UnifiedTaskStatus;
  rawStatus: string | null;
  statusReadable?: boolean;
  progress?: number | null;
  createdAt: string | null;
  completedAt: string | null;
  error: string | null;
  cancellationRequested: boolean;
  canCancel: boolean;
  canDownload: boolean;
  details?: ReadonlyArray<{ label: string; value: string }>;
  downloadFormats?: ReadonlyArray<{ label: string; value: string }>;
}): UnifiedTask {
  return {
    id: serverTaskId(input.resource, input.id),
    businessId: input.id,
    resource: input.resource,
    sourceAppId: null,
    sourceLabel: resourceLabel(input.resource),
    title: input.title,
    detail: input.detail,
    status: input.status,
    rawStatus: input.rawStatus,
    statusLabel: input.statusReadable === false ? "无权查看" : statusText(input.status),
    statusReadable: input.statusReadable !== false,
    progress: input.progress ?? (input.status === "succeeded" ? 100 : null),
    error: input.error,
    cancellationRequested: input.cancellationRequested,
    createdAt: input.createdAt,
    updatedAt: input.completedAt ?? input.createdAt,
    completedAt: input.completedAt,
    canCancel: input.canCancel,
    canDownload: input.canDownload,
    canOpen: true,
    details: input.details ?? [],
    downloadFormats: input.downloadFormats,
  };
}

function normalizeStatus(value: string): UnifiedTaskStatus {
  if (value === "pending" || value === "submitting") return "queued";
  if (value === "processing") return "running";
  if (
    [
      "queued",
      "running",
      "retrying",
      "succeeded",
      "published",
      "failed",
      "cancelled",
      "timed-out",
      "interrupted",
      "unknown",
    ].includes(value)
  )
    return value as UnifiedTaskStatus;
  return "unknown";
}

function resourceLabel(resource: ServerTaskResource): string {
  return (
    {
      "ai.job": "AI 任务",
      "storage.local-delete": "MistyBerry File",
      "audit.event-export": "人员审计",
      "audit.system-export": "系统操作审计",
    } satisfies Record<ServerTaskResource, string>
  )[resource];
}

async function json(path: string, init?: RequestInit): Promise<unknown> {
  return await request(path, init, (text) => JSON.parse(text) as unknown);
}

async function aiJson(path: string, init?: RequestInit): Promise<unknown> {
  return await request(path, init, parseAiJson);
}

async function fetchDownload(
  path: string,
  fileName: string,
): Promise<{ blob: Blob; fileName: string }> {
  const blob = await requestBlob(path);
  return { blob, fileName };
}

function localDeleteProvider(): ServerTaskProvider {
  const endpoint = "/api/storage/local-files/delete-jobs";
  const resource = "storage.local-delete";
  function toTask(job: DesktopLocalDeleteJob): UnifiedTask {
    const succeeded = job.restoredCount ?? job.deletedCount;
    const processed = succeeded + job.failedCount;
    const action =
      job.purgeMode === "all"
        ? "清空回收站"
        : job.purgeMode === "selected"
          ? "回收站永久删除"
          : job.restoredCount !== undefined
            ? "从回收站还原"
            : job.permanent
              ? "永久删除"
              : "移入回收站";
    return task({
      resource,
      id: job.id,
      title: `${action} ${job.total} 项`,
      detail: `已处理 ${processed}/${job.total} 项，成功 ${succeeded} 项，失败 ${job.failedCount} 项`,
      progress: Math.min(100, Math.round((processed * 10000) / Math.max(1, job.total)) / 100),
      status: job.status,
      rawStatus: job.status,
      createdAt: job.createdAt,
      completedAt: job.completedAt,
      error: job.error,
      cancellationRequested: false,
      canCancel: false,
      canDownload: false,
      details: [
        { label: "成功", value: String(succeeded) },
        { label: "失败", value: String(job.failedCount) },
      ],
    });
  }
  return {
    resource,
    permission: "storage.local-file/delete",
    async list(offset, limit, view) {
      const page = Math.floor(offset / limit) + 1;
      const result = parseLocalPage(
        await json(endpoint + "?page=" + page + "&pageSize=" + limit + "&view=" + view),
        parseLocalDeleteJob,
      );
      return { items: result.items.map(toTask), total: result.total };
    },
    async detail(id) {
      return toTask(parseLocalDeleteJob(await json(endpoint + "/" + encodeURIComponent(id))));
    },
  };
}
