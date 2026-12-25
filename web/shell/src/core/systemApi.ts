import { harborEnv } from "@harbor/app-sdk/svelte";
import { HarborApiError } from "./api";

export interface SecretRecordDto {
  readonly id: string;
  readonly secretKey: string;
  readonly name: string;
  readonly category: string;
  readonly description: string;
  readonly allowedAppIds: readonly string[];
  readonly createdAtMs: number;
  readonly updatedAtMs: number;
}

export interface SecretRevealDto {
  readonly id: string;
  readonly secretKey: string;
  readonly plaintext: string;
}

export interface AuditEventDto {
  readonly id: string;
  readonly category: string;
  readonly action: string;
  readonly actorUsername: string;
  readonly target: string;
  readonly outcome: string;
  readonly detail: string;
  readonly clientIp: string;
  readonly createdAtMs: number;
}

export interface CronJobDto {
  readonly id: string;
  readonly ownerAppId: string;
  readonly name: string;
  readonly cronExpression: string;
  readonly targetEndpoint: string;
  readonly payloadJson: string | null;
  readonly enabled: boolean;
  readonly nextRunMs: number | null;
  readonly lastStatus: string | null;
  readonly updatedAtMs: number;
}

export interface CronRunDto {
  readonly id: string;
  readonly jobId: string;
  readonly triggerKind: string;
  readonly status: string;
  readonly outputSummary: string;
  readonly startedAtMs: number;
  readonly durationMs: number;
}

export interface NotificationChannelDto {
  readonly id: string;
  readonly name: string;
  readonly kind: "webhook" | "telegram" | "smtp";
  readonly endpointOrTarget: string;
  readonly secretKeyRef: string | null;
  readonly minSeverity: "info" | "warning" | "critical";
  readonly enabled: boolean;
  readonly updatedAtMs: number;
}

export interface InboxMessageDto {
  readonly id: string;
  readonly severity: "info" | "warning" | "critical";
  readonly source: string;
  readonly title: string;
  readonly body: string;
  readonly isRead: boolean;
  readonly createdAtMs: number;
}

export interface AiProviderDto {
  readonly id: string;
  readonly name: string;
  readonly protocol: string;
  readonly baseUrl: string;
  readonly secretKeyRef: string | null;
  readonly enabled: boolean;
  readonly updatedAtMs: number;
}

export interface AiModelDto {
  readonly id: string;
  readonly providerId: string;
  readonly providerName: string;
  readonly logicalName: string;
  readonly upstreamModel: string;
  readonly inputPricePer1M: string;
  readonly outputPricePer1M: string;
  readonly isDefault: boolean;
  readonly enabled: boolean;
}

export interface AiInvocationDto {
  readonly id: string;
  readonly callerSource: string;
  readonly modelLogicalName: string;
  readonly upstreamModel: string;
  readonly promptTokens: number;
  readonly completionTokens: number;
  readonly costDecimal: string;
  readonly durationMs: number;
  readonly status: string;
  readonly errorMessage: string | null;
  readonly createdAtMs: number;
}

export interface AiChatMessageInput {
  readonly role: "system" | "user" | "assistant";
  readonly content: string;
}

export interface AiChatCompletionDto {
  readonly modelLogicalName: string;
  readonly reply: string;
  readonly promptTokens: number;
  readonly completionTokens: number;
  readonly costDecimal: string;
  readonly durationMs: number;
}

async function sysRequest<T>(method: string, url: string, body?: unknown): Promise<T> {
  const headers: Record<string, string> = {
    "Accept-Language": harborEnv.locale,
  };
  if (body !== undefined) {
    headers["Content-Type"] = "application/json";
  }

  const resp = await fetch(url, {
    method,
    headers,
    credentials: "same-origin",
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });

  if (resp.status === 204) {
    return undefined as T;
  }

  const text = await resp.text();
  let parsed: unknown = null;
  if (text) {
    try {
      parsed = JSON.parse(text);
    } catch {
      parsed = null;
    }
  }

  if (!resp.ok) {
    const err = parsed as { code?: string; message?: string } | null;
    throw new HarborApiError(
      resp.status,
      err?.code ?? `http_${resp.status}`,
      err?.message ?? `HTTP ${resp.status}`,
    );
  }
  return parsed as T;
}

export const systemApi = {
  // Secret Vault
  listSecrets: () => sysRequest<{ items: SecretRecordDto[] }>("GET", "/api/system/secrets"),
  createSecret: (input: {
    secretKey: string;
    name: string;
    category: string;
    description: string;
    plaintext: string;
    allowedAppIds: string[];
  }) => sysRequest<SecretRecordDto>("POST", "/api/system/secrets", input),
  updateSecret: (
    id: string,
    input: {
      name: string;
      category: string;
      description: string;
      plaintext?: string | null;
      allowedAppIds: string[];
    },
  ) => sysRequest<SecretRecordDto>("PUT", `/api/system/secrets/${encodeURIComponent(id)}`, input),
  revealSecret: (id: string) =>
    sysRequest<SecretRevealDto>("POST", `/api/system/secrets/${encodeURIComponent(id)}/reveal`),
  deleteSecret: (id: string) =>
    sysRequest<void>("DELETE", `/api/system/secrets/${encodeURIComponent(id)}`),

  // System Audit (Monthly Rolling DB)
  listAuditMonths: () =>
    sysRequest<{ months: string[] }>("GET", "/api/system/audit/months"),
  queryAudits: (params: { month?: string; category?: string; search?: string; limit?: number }) => {
    const qs = new URLSearchParams();
    if (params.month) qs.set("month", params.month);
    if (params.category) qs.set("category", params.category);
    if (params.search) qs.set("search", params.search);
    if (params.limit) qs.set("limit", String(params.limit));
    const suffix = qs.toString() ? `?${qs.toString()}` : "";
    return sysRequest<{ items: AuditEventDto[]; activeMonth: string }>(
      "GET",
      `/api/system/audit/events${suffix}`,
    );
  },

  // Cron Task Scheduler
  listCronJobs: () => sysRequest<{ items: CronJobDto[] }>("GET", "/api/system/tasks"),
  createCronJob: (input: {
    name: string;
    cronExpression: string;
    targetEndpoint: string;
    payloadJson: string | null;
    enabled: boolean;
  }) => sysRequest<CronJobDto>("POST", "/api/system/tasks", input),
  updateCronJob: (
    id: string,
    input: {
      name: string;
      cronExpression: string;
      targetEndpoint: string;
      payloadJson: string | null;
      enabled: boolean;
    },
  ) => sysRequest<CronJobDto>("PUT", `/api/system/tasks/${encodeURIComponent(id)}`, input),
  runCronJobNow: (id: string) =>
    sysRequest<CronRunDto>("POST", `/api/system/tasks/${encodeURIComponent(id)}/run`),
  listCronRuns: (id: string) =>
    sysRequest<{ items: CronRunDto[] }>("GET", `/api/system/tasks/${encodeURIComponent(id)}/runs`),
  deleteCronJob: (id: string) =>
    sysRequest<void>("DELETE", `/api/system/tasks/${encodeURIComponent(id)}`),

  // Notification Channels & Desktop Inbox
  listChannels: () =>
    sysRequest<{ items: NotificationChannelDto[] }>("GET", "/api/system/notifications/channels"),
  createChannel: (input: {
    name: string;
    kind: "webhook" | "telegram" | "smtp";
    endpointOrTarget: string;
    secretKeyRef: string | null;
    minSeverity: "info" | "warning" | "critical";
    enabled: boolean;
  }) => sysRequest<NotificationChannelDto>("POST", "/api/system/notifications/channels", input),
  updateChannel: (
    id: string,
    input: {
      name: string;
      kind: "webhook" | "telegram" | "smtp";
      endpointOrTarget: string;
      secretKeyRef: string | null;
      minSeverity: "info" | "warning" | "critical";
      enabled: boolean;
    },
  ) =>
    sysRequest<NotificationChannelDto>(
      "PUT",
      `/api/system/notifications/channels/${encodeURIComponent(id)}`,
      input,
    ),
  deleteChannel: (id: string) =>
    sysRequest<void>("DELETE", `/api/system/notifications/channels/${encodeURIComponent(id)}`),
  sendTestNotification: (title: string, body: string, severity: "info" | "warning" | "critical") =>
    sysRequest<InboxMessageDto>("POST", "/api/system/notifications/test", {
      title,
      body,
      severity,
    }),

  listInbox: () =>
    sysRequest<{ items: InboxMessageDto[]; unreadCount: number }>("GET", "/api/desktop/inbox"),
  markInboxRead: (id: string) =>
    sysRequest<void>("POST", `/api/desktop/inbox/${encodeURIComponent(id)}/read`),
  markAllInboxRead: () => sysRequest<void>("POST", "/api/desktop/inbox/read-all"),

  // AI Settings & Playground
  listAiConfig: () =>
    sysRequest<{ providers: AiProviderDto[]; models: AiModelDto[] }>("GET", "/api/system/ai/config"),
  createAiProvider: (input: {
    name: string;
    protocol: string;
    baseUrl: string;
    secretKeyRef: string | null;
    enabled: boolean;
  }) => sysRequest<AiProviderDto>("POST", "/api/system/ai/providers", input),
  updateAiProvider: (
    id: string,
    input: {
      name: string;
      protocol: string;
      baseUrl: string;
      secretKeyRef: string | null;
      enabled: boolean;
    },
  ) => sysRequest<AiProviderDto>("PUT", `/api/system/ai/providers/${encodeURIComponent(id)}`, input),
  deleteAiProvider: (id: string) =>
    sysRequest<void>("DELETE", `/api/system/ai/providers/${encodeURIComponent(id)}`),

  createAiModel: (input: {
    providerId: string;
    logicalName: string;
    upstreamModel: string;
    inputPricePer1M: string;
    outputPricePer1M: string;
    isDefault: boolean;
    enabled: boolean;
  }) => sysRequest<AiModelDto>("POST", "/api/system/ai/models", input),
  updateAiModel: (
    id: string,
    input: {
      providerId: string;
      logicalName: string;
      upstreamModel: string;
      inputPricePer1M: string;
      outputPricePer1M: string;
      isDefault: boolean;
      enabled: boolean;
    },
  ) => sysRequest<AiModelDto>("PUT", `/api/system/ai/models/${encodeURIComponent(id)}`, input),
  deleteAiModel: (id: string) =>
    sysRequest<void>("DELETE", `/api/system/ai/models/${encodeURIComponent(id)}`),

  listAiInvocations: () =>
    sysRequest<{ items: AiInvocationDto[]; totalCostDecimal: string }>(
      "GET",
      "/api/system/ai/invocations",
    ),
  invokeAiChat: (input: {
    modelLogicalName: string;
    messages: AiChatMessageInput[];
    temperature?: number;
  }) => sysRequest<AiChatCompletionDto>("POST", "/api/system/ai/chat", input),
};
