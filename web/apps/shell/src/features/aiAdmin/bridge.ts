import { desktopCliEngines, type DesktopAiCliEngineCode } from "@desktop/contracts";
import type {
  DesktopAiAdmin,
  DesktopAiJob,
  DesktopAiUsageSummary,
  DesktopAiAdminKind,
  DesktopAiInvocationQuery,
  DesktopAiModel,
  DesktopAiRequest,
  DesktopAiSettings,
  DesktopAiStreamEvent,
  DesktopAiUsageQuery,
  DesktopAiInvocation,
  DesktopAiPage,
} from "@desktop/contracts";
import { formatDesktopDate } from "@desktop/ui/dateTime";
import { ApiError } from "../auth/api";
import { requestUrl } from "../auth/requestUrl";
import { createSnowflakeId, type AppManifest } from "@desktop/core";
import {
  appAccess,
  kernelClient,
  pageOf,
  required,
  unsupported,
} from "../identityAdministration/kernel";

const reads: Record<DesktopAiAdminKind, string> = {
  settings: "ai.settings/read",
  playground: "ai.model/read",
  invocations: "ai.invocation/read",
  jobs: "ai.job/read",
};
export function canUseAiManagement(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  kind: DesktopAiAdminKind,
  permission: string,
) {
  return appAccess((app) => !!kind && app.aiManagement === kind)(
    running,
    installed,
    permissions,
    permission,
  );
}
interface ProviderInput {
  name: string;
  protocol: string;
  baseUrl: string;
  secretKeyRef: string | null;
  enabled: boolean;
  metadataJson?: string | null;
}
interface Provider extends ProviderInput {
  id: string;
  updatedAtMs: number;
}
interface ModelInput {
  providerId: string;
  logicalName: string;
  upstreamModel: string;
  inputPricePer1M: string;
  outputPricePer1M: string;
  isDefault: boolean;
  enabled: boolean;
  metadataJson?: string | null;
}
interface Model extends ModelInput {
  id: string;
  providerName: string;
}
interface CliEngineConfig {
  code: DesktopAiCliEngineCode;
  displayName?: string | null;
  enabled: boolean;
  executablePath?: string | null;
  updatedAtMs?: number;
}
interface Config {
  providers: Provider[];
  models: Model[];
  cliEngines?: CliEngineConfig[];
}
interface Tokens {
  promptTokens: number;
  completionTokens: number;
}
interface Completion extends Tokens {
  modelLogicalName: string;
  reply: string;
  costDecimal: string;
  durationMs: number;
}
interface Invocation extends Omit<Completion, "reply"> {
  id: string;
  callerSource: string;
  providerName?: string;
  provider?: string;
  providerId?: string;
  costCurrency?: string;
  currency?: string;
  upstreamModel: string;
  status: string;
  errorMessage: string | null;
  createdAtMs: number;
}
interface Ledger {
  items: Invocation[];
  totalCostDecimal: string;
}
type Chat = DesktopAiRequest & { temperature?: number | null };
type SettingsModel = DesktopAiModel & { isDefault?: boolean; kernelId?: string };
interface AiBridge extends DesktopAiAdmin {
  config(): Promise<Config>;
  createProvider(input: ProviderInput): Promise<Provider>;
  updateProvider(id: string, input: ProviderInput): Promise<Provider>;
  deleteProvider(id: string): Promise<void>;
  createModel(input: ModelInput): Promise<Model>;
  updateModel(id: string, input: ModelInput): Promise<Model>;
  deleteModel(id: string): Promise<void>;
  complete(input: Chat): ReturnType<DesktopAiAdmin["complete"]>;
  invocations(
    query: DesktopAiInvocationQuery,
  ): Promise<DesktopAiPage<DesktopAiInvocation> & { totalCostDecimal: string }>;
}
const root = "/api/system/ai";
const fields = ["providers", "models", "cliEngines"];
function tokens({ promptTokens, completionTokens }: Tokens) {
  return {
    inputTokens: String(promptTokens),
    outputTokens: String(completionTokens),
    totalTokens: String(promptTokens + completionTokens),
  };
}
const normalizeStatus = (status: string) =>
  status === "success" || status === "completed" ? "succeeded" : status;

function summary(rows: Invocation[]) {
  const total = rows.reduce(
    (sum, item) => ({
      promptTokens: sum.promptTokens + item.promptTokens,
      completionTokens: sum.completionTokens + item.completionTokens,
    }),
    { promptTokens: 0, completionTokens: 0 },
  );
  const succeeded = rows.filter((row) => normalizeStatus(row.status) === "succeeded").length;
  const unknown = rows.filter((row) => row.status === "unknown").length;
  return {
    ...tokens(total),
    requestCount: String(rows.length),
    succeededCount: String(succeeded),
    failedCount: String(rows.length - succeeded - unknown),
    unknownCount: String(unknown),
    usageUnknownCount: "0",
    costUnknownCount: String(rows.filter((row) => !knownCost(row)).length),
    cacheHitInputTokens: null,
    cacheMissInputTokens: null,
    images: null,
    characters: null,
    videoSeconds: null,
  };
}
const cliProvider = (row: Invocation) =>
  desktopCliEngines.find((id) => row.modelLogicalName.startsWith(id + ":"));
const isCliRow = (row: Invocation) => !!cliProvider(row);
const providerOf = (row: Invocation) =>
  row.providerName || row.provider || row.providerId || cliProvider(row) || "—";
const currencyOf = (row: Invocation) =>
  row.costCurrency || row.currency || (isCliRow(row) ? "" : "USD");
const knownCost = (row: Invocation) => /^-?\d+(?:\.\d+)?$/.test(row.costDecimal);
const billableCost = (row: Invocation) =>
  knownCost(row) &&
  !(isCliRow(row) && !row.costCurrency && !row.currency && /^0(?:\.0+)?$/.test(row.costDecimal));
const dayOf = (row: Invocation) => formatDesktopDate(row.createdAtMs);

function groups(rows: Invocation[], key: (row: Invocation) => string) {
  const values = new Map<string, Invocation[]>();
  for (const row of rows) {
    const name = key(row);
    const group = values.get(name);
    if (group) group.push(row);
    else values.set(name, [row]);
  }
  return [...values];
}

// Keep decimal strings exact even for sub-cent amounts and differently scaled prices.
function decimalTotal(rows: Invocation[]) {
  const values = rows.map((row) => row.costDecimal);
  const scale = Math.max(0, ...values.map((value) => value.split(".")[1]?.length ?? 0));
  const sum = values.reduce((total, value) => {
    const [whole, fraction = ""] = value.split(".");
    return total + BigInt(whole + fraction.padEnd(scale, "0"));
  }, 0n);
  if (!scale) return String(sum);
  const digits = (sum < 0n ? -sum : sum).toString().padStart(scale + 1, "0");
  return (sum < 0n ? "-" : "") + digits.slice(0, -scale) + "." + digits.slice(-scale);
}

function breakdowns(rows: Invocation[]) {
  return groups(rows.filter(billableCost), currencyOf).map(([currency, group]) => ({
    currency,
    aiAmount: decimalTotal(group),
    aiCalculatedCount: String(group.length),
    videoConfirmedAmount: "0",
    videoConfirmedCount: "0",
    videoEstimatedAmount: "0",
    videoEstimatedCount: "0",
  }));
}

function period(rows: Invocation[]) {
  const costs = breakdowns(rows).map(({ currency, aiAmount }) => ({ currency, amount: aiAmount }));
  return { ...summary(rows), costs };
}

function usageSummary(rows: Invocation[]): DesktopAiUsageSummary {
  const days = groups(rows, dayOf).sort(([a], [b]) => a.localeCompare(b));
  const rank = (items: Invocation[]) => ({ ...summary(items), costs: breakdowns(items) });
  const totals = period(rows);
  const result = {
    ...totals,
    totalCostDecimal: totals.costs.length === 1 ? totals.costs[0]?.amount : undefined,
    costBreakdowns: breakdowns(rows),
    dailyUsage: days.map(([date, items]) => ({ date, ...summary(items) })),
    dailyCosts: days.map(([date, items]) => ({
      date,
      costs: breakdowns(items),
      costUnknownCount: summary(items).costUnknownCount,
    })),
    modelSummaries: groups(rows, (row) => row.modelLogicalName).map(([model, items]) => ({
      model,
      source: "ai" as const,
      ...rank(items),
    })),
    providerSummaries: groups(rows, providerOf).map(([provider, items]) => ({
      provider,
      ...rank(items),
    })),
    sceneSummaries: groups(rows, (row) => row.callerSource).map(([scene, items]) => ({
      scene,
      ...rank(items),
    })),
    sources: [{ source: "ai" as const, ...totals }],
  };
  return {
    id: "summary",
    ...result,
    readableFields: [...Object.keys(result), "model", "provider", "scene", "source"],
  };
}
function filter(rows: Invocation[], query: DesktopAiInvocationQuery | DesktopAiUsageQuery) {
  return rows.filter(
    (row) =>
      (!query.model || row.modelLogicalName === query.model) &&
      (!query.provider || providerOf(row) === query.provider) &&
      (!query.source || query.source === "ai") &&
      (!query.scene || row.callerSource === query.scene) &&
      (!query.status || normalizeStatus(row.status) === normalizeStatus(String(query.status))) &&
      (!query.from || row.createdAtMs >= Date.parse(query.from)) &&
      (!query.to || row.createdAtMs <= Date.parse(query.to)),
  );
}
function parseMetadata(raw?: string | null): Record<string, unknown> {
  if (!raw) return {};
  try {
    const parsed: unknown = JSON.parse(raw);
    if (parsed && typeof parsed === "object" && !Array.isArray(parsed)) {
      return parsed as Record<string, unknown>;
    }
  } catch {
    // Ignore malformed metadata JSON and fall back to core columns.
  }
  return {};
}
function providerCode(row: Provider): string {
  const meta = parseMetadata(row.metadataJson);
  return typeof meta.code === "string" && meta.code.length > 0 ? meta.code : row.id;
}

function providerBody({
  name,
  protocol,
  baseUrl,
  secretKeyRef,
  enabled,
  metadataJson,
}: ProviderInput): ProviderInput {
  return {
    name,
    protocol,
    baseUrl,
    secretKeyRef,
    enabled,
    ...(metadataJson !== undefined && metadataJson !== null ? { metadataJson } : {}),
  };
}
function modelBody({
  providerId,
  logicalName,
  upstreamModel,
  inputPricePer1M,
  outputPricePer1M,
  isDefault,
  enabled,
  metadataJson,
}: ModelInput): ModelInput {
  return {
    providerId,
    logicalName,
    upstreamModel,
    inputPricePer1M,
    outputPricePer1M,
    isDefault,
    enabled,
    ...(metadataJson !== undefined && metadataJson !== null ? { metadataJson } : {}),
  };
}

export function createAiManagementBridge(options: {
  kind: DesktopAiAdminKind;
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
  onChanged(): Promise<void>;
  emitStream(event: DesktopAiStreamEvent): void;
}): AiBridge {
  const client = (...kinds: DesktopAiAdminKind[]) =>
    kernelClient(options, () => kinds.includes(options.kind) && options.can(reads[options.kind]));
  const settings = client("settings");
  const playground = client("playground");
  const invocations = client("invocations");
  const configReader = client("settings", "playground");
  let stream: AbortController | undefined;
  let snapshot: { version: string; config: Config } | undefined;
  const providersByModel = new Map<string, string>();
  async function config() {
    const data = await configReader.send<Config>(root + "/config");
    providersByModel.clear();
    for (const row of data.models) providersByModel.set(row.logicalName, row.providerName);
    return data;
  }
  const ledger = () => invocations.send<Ledger>(root + "/invocations");
  const saveProvider = (input: ProviderInput, id?: string) =>
    settings.send<Provider>(
      root + "/providers" + (id ? "/" + encodeURIComponent(id) : ""),
      id ? "PUT" : "POST",
      providerBody(input),
    );
  const saveModel = (input: ModelInput, id?: string) =>
    settings.send<Model>(
      root + "/models" + (id ? "/" + encodeURIComponent(id) : ""),
      id ? "PUT" : "POST",
      modelBody(input),
    );
  const remove = (resource: "providers" | "models", id: string) =>
    settings.send<void>(root + "/" + resource + "/" + encodeURIComponent(id), "DELETE");

  async function readSettings(): Promise<DesktopAiSettings> {
    settings.ensure();
    const data = await config();
    snapshot = { version: createSnowflakeId(), config: data };
    const providerCodesById = new Map(data.providers.map((row) => [row.id, providerCode(row)]));
    return {
      id: "global",
      version: snapshot.version,
      readableFields: [...fields],
      editableFields: [...fields],
      providers: data.providers.map((row) => {
        const meta = parseMetadata(row.metadataJson);
        return {
          code: providerCodesById.get(row.id) ?? row.id,
          displayName: row.name,
          enabled: row.enabled,
          baseUrl: row.baseUrl,
          secretReference: row.secretKeyRef,
          protocol: "openai-compatible",
          kernelProtocol: row.protocol,
          capabilities: typeof meta.capabilities === "string" ? meta.capabilities : "text",
          timeoutSeconds:
            typeof meta.timeoutSeconds === "number" && meta.timeoutSeconds > 0
              ? meta.timeoutSeconds
              : 60,
          allowInsecureHttp:
            typeof meta.allowInsecureHttp === "boolean"
              ? meta.allowInsecureHttp
              : row.baseUrl.startsWith("http:"),
          maxDataImageBytes:
            typeof meta.maxDataImageBytes === "number" ? meta.maxDataImageBytes : 0,
        };
      }),
      models: data.models.map((row): SettingsModel => {
        const meta = parseMetadata(row.metadataJson);
        const tokenPricing =
          meta.tokenPricing && typeof meta.tokenPricing === "object"
            ? (meta.tokenPricing as SettingsModel["tokenPricing"])
            : meta.embeddingPricing || meta.pricing
              ? null
              : {
                  // The kernel supplies unit prices without a currency.
                  currency: "XXX",
                  inputCacheHitPerMillion: row.inputPricePer1M,
                  inputCacheMissPerMillion: row.inputPricePer1M,
                  outputPerMillion: row.outputPricePer1M,
                };
        return {
          id: row.logicalName,
          kernelId: row.id,
          provider: providerCodesById.get(row.providerId) ?? row.providerId,
          upstreamModel: row.upstreamModel,
          isDefault: row.isDefault,
          enabled: row.enabled,
          capabilities: typeof meta.capabilities === "string" ? meta.capabilities : "text",
          maxConcurrent: typeof meta.maxConcurrent === "number" ? meta.maxConcurrent : 1,
          requestsPerMinute:
            typeof meta.requestsPerMinute === "number" ? meta.requestsPerMinute : 0,
          tokenPricing,
          ...(meta.embeddingPricing !== undefined
            ? { embeddingPricing: meta.embeddingPricing as SettingsModel["embeddingPricing"] }
            : {}),
          ...(meta.pricing !== undefined
            ? { pricing: meta.pricing as SettingsModel["pricing"] }
            : {}),
          ...(meta.maxOutputTokenParameter !== undefined
            ? {
                maxOutputTokenParameter:
                  meta.maxOutputTokenParameter as SettingsModel["maxOutputTokenParameter"],
              }
            : {}),
          ...(meta.speech !== undefined ? { speech: meta.speech as SettingsModel["speech"] } : {}),
        };
      }),
      ...(data.cliEngines
        ? {
            cliEngines: data.cliEngines.map((row) => ({
              code: row.code,
              displayName: row.displayName ?? null,
              enabled: row.enabled,
              executablePath: row.executablePath ?? null,
            })),
          }
        : {}),
    };
  }
  async function chat(input: Chat, signal = options.signal) {
    playground.ensure();
    const messages = input.messages.map((message) => {
      if (message.role === "Tool" || message.parts.some((part) => part.type !== "text"))
        throw new Error("unsupported_chat_content");
      return {
        role: message.role.toLowerCase(),
        content: message.parts.map((part) => part.text).join(""),
      };
    });
    const result = await playground.send<Completion>(
      root + "/chat",
      "POST",
      { modelLogicalName: input.model, messages, temperature: input.temperature ?? null },
      signal,
    );
    signal.throwIfAborted();
    return {
      model: result.modelLogicalName,
      provider: providersByModel.get(result.modelLogicalName) ?? "",
      message: {
        role: "Assistant" as const,
        parts: [{ type: "text" as const, text: result.reply }],
      },
      usage: tokens(result),
      finishReason: "stop",
      costDecimal: result.costDecimal,
      durationMs: result.durationMs,
    };
  }
  return {
    config,
    createProvider: (input) => settings.write(() => saveProvider(input)),
    updateProvider: (id, input) => settings.write(() => saveProvider(input, id)),
    deleteProvider: (id) => settings.write(() => remove("providers", id)),
    createModel: (input) => settings.write(() => saveModel(input)),
    updateModel: (id, input) => settings.write(() => saveModel(input, id)),
    deleteModel: (id) => settings.write(() => remove("models", id)),
    async providerSecretRecords() {
      const { items } = await settings.send<{ items: { secretKey: string }[] }>(
        "/api/system/secrets",
      );
      return items.map((item) => item.secretKey);
    },
    settings: readSettings,
    async settingsEditAccess() {
      settings.ensure();
      return { editableFields: [...fields] };
    },
    updateSettings: (input) =>
      settings.write(async () => {
        // A desktop save replaces each supplied collection. Refuse a stale snapshot before diffing.
        const current = await config();
        if (
          !snapshot ||
          snapshot.version !== input.version ||
          JSON.stringify(snapshot.config) !== JSON.stringify(current)
        )
          throw Object.assign(new Error("settings_changed"), { status: 409, code: "CONFLICT" });
        if (input.cliEngines?.length) {
          await settings.send(root + "/cli/engines", "PUT", {
            cliEngines: input.cliEngines.map((item) => ({
              code: item.code,
              displayName: item.displayName ?? null,
              enabled: item.enabled,
              executablePath: item.executablePath ?? null,
            })),
          });
        }
        const ids = new Map<string, string>();
        for (const row of current.providers) {
          ids.set(row.id, row.id);
          ids.set(providerCode(row), row.id);
        }
        for (const provider of input.providers ?? []) {
          const old = current.providers.find(
            (row) => row.id === provider.code || providerCode(row) === provider.code,
          );
          const hasRichProviderMeta =
            (old?.metadataJson !== undefined && old?.metadataJson !== null) ||
            provider.capabilities !== "text" ||
            provider.timeoutSeconds !== 60 ||
            provider.maxDataImageBytes > 0;
          const next: ProviderInput = {
            name: provider.displayName ?? provider.code,
            protocol: old?.protocol === "mock" ? "mock" : provider.protocol,
            baseUrl: provider.baseUrl,
            secretKeyRef: provider.secretReference ?? null,
            enabled: provider.enabled,
            ...(hasRichProviderMeta
              ? {
                  metadataJson: JSON.stringify({
                    code: provider.code,
                    capabilities: provider.capabilities,
                    timeoutSeconds: provider.timeoutSeconds,
                    allowInsecureHttp: provider.allowInsecureHttp,
                    maxDataImageBytes: provider.maxDataImageBytes,
                  }),
                }
              : {}),
          };
          if (!old || JSON.stringify(providerBody(old)) !== JSON.stringify(next)) {
            ids.set(provider.code, (await saveProvider(next, old?.id)).id);
          }
        }
        if (input.models) {
          const keep = new Set<string>();
          for (const model of input.models as SettingsModel[]) {
            const old = current.models.find((row) =>
              model.kernelId ? row.id === model.kernelId : row.logicalName === model.id,
            );
            if (old) keep.add(old.id);
            const hasRichModelMeta =
              (old?.metadataJson !== undefined && old?.metadataJson !== null) ||
              model.capabilities !== "text" ||
              (model.tokenPricing != null && model.tokenPricing.currency !== "XXX") ||
              model.embeddingPricing !== undefined ||
              model.pricing !== undefined ||
              model.maxOutputTokenParameter !== undefined ||
              model.speech !== undefined;
            const next: ModelInput = {
              providerId: required(ids.get(model.provider)),
              logicalName: model.id,
              upstreamModel: model.upstreamModel,
              inputPricePer1M:
                model.tokenPricing?.inputCacheMissPerMillion ?? old?.inputPricePer1M ?? "0",
              outputPricePer1M:
                model.tokenPricing?.outputPerMillion ?? old?.outputPricePer1M ?? "0",
              isDefault: model.isDefault ?? old?.isDefault ?? false,
              enabled: model.enabled,
              ...(hasRichModelMeta
                ? {
                    metadataJson: JSON.stringify({
                      capabilities: model.capabilities,
                      maxConcurrent: model.maxConcurrent,
                      requestsPerMinute: model.requestsPerMinute,
                      tokenPricing: model.tokenPricing ?? null,
                      embeddingPricing: model.embeddingPricing ?? null,
                      pricing: model.pricing ?? null,
                      maxOutputTokenParameter: model.maxOutputTokenParameter ?? null,
                      speech: model.speech ?? null,
                    }),
                  }
                : {}),
            };
            if (!old || JSON.stringify(modelBody(old)) !== JSON.stringify(next))
              await saveModel(next, old?.id);
          }
          for (const old of current.models) if (!keep.has(old.id)) await remove("models", old.id);
        }
        if (input.providers) {
          for (const old of current.providers)
            if (
              !input.providers.some((row) => row.code === old.id || row.code === providerCode(old))
            )
              await remove("providers", old.id);
        }
        return readSettings();
      }),
    async models() {
      const { providers, models } = await config();
      return {
        items: models.map((row) => {
          const provider = providers.find((p) => p.id === row.providerId);
          const meta = parseMetadata(row.metadataJson);
          return {
            id: row.logicalName,
            provider: row.providerName,
            upstreamModel: row.upstreamModel,
            protocol: provider?.protocol,
            enabled: row.enabled && !!provider?.enabled,
            capabilities: typeof meta.capabilities === "string" ? meta.capabilities : "text",
            source: "ai" as const,
            isDefault: row.isDefault,
          };
        }),
      };
    },
    complete: chat,
    async stream(input, requestId) {
      playground.ensure();
      if (stream) throw Object.assign(new Error("busy"), { status: 409, code: "BUSY" });
      stream = new AbortController();
      try {
        const result = await chat(input, AbortSignal.any([stream.signal, options.signal]));
        options.emitStream({
          requestId,
          event: "textdelta",
          data: JSON.stringify({ kind: "TextDelta", textDelta: result.message.parts[0]?.text }),
          done: false,
        });
        options.emitStream({
          requestId,
          event: "usage",
          data: JSON.stringify({ kind: "Usage", usage: result.usage }),
          done: false,
        });
        options.emitStream({ requestId, event: "done", data: "", done: true });
      } finally {
        stream = undefined;
      }
    },
    async cancelStream() {
      stream?.abort();
    },
    async invocations(query) {
      const { items, totalCostDecimal } = await ledger();
      const page = Number(query.page ?? 1),
        pageSize = Number(query.pageSize ?? 20);
      const rows = filter(items, query).map((row) => ({
        ...row,
        createdAt: new Date(row.createdAtMs).toISOString(),
        source: "ai" as const,
        scene: row.callerSource,
        provider: providerOf(row),
        costCurrency: currencyOf(row),
        model: row.modelLogicalName,
        status: normalizeStatus(row.status),
        ...tokens(row),
        costAmount: row.costDecimal,
        costStatus: "calculated" as const,
      }));
      return {
        ...pageOf(rows, { page, pageSize }),
        page,
        pageSize,
        totalCostDecimal,
        readableFields:
          rows.length > 0
            ? Object.keys(rows[0]!)
            : [
                "id",
                "source",
                "scene",
                "provider",
                "model",
                "status",
                "inputTokens",
                "outputTokens",
                "totalTokens",
                "costAmount",
                "costCurrency",
                "costStatus",
                "createdAt",
              ],
      };
    },
    async usage(query) {
      return usageSummary(filter((await ledger()).items, query));
    },
    async usageOverview() {
      const { items } = await ledger();
      const todayDate = formatDesktopDate(Date.now());
      const allTime = period(items);
      return {
        id: "overview",
        scope: "recent",
        todayDate,
        allTime,
        today: period(items.filter((row) => dayOf(row) === todayDate)),
        readableFields: [...Object.keys(allTime), "today", "allTime", "todayDate", "cliQuotas"],
      };
    },
    embedding: unsupported,
    createMediaTest: unsupported,
    mediaTest: unsupported,
    mediaTestContent: unsupported,
    createJob: unsupported,
    async jobs(query) {
      const jobs = client("jobs", "invocations");
      const load = (path: string) =>
        jobs.send<DesktopAiPage<DesktopAiJob>>(requestUrl(path, query));
      const data = await load(root + "/jobs").catch((error: unknown) => {
        // Kernels that only register the shared Task Center route.
        if (error instanceof ApiError && error.status === 404) return load("/api/ai/jobs");
        throw error;
      });
      return {
        ...data,
        total: data.total ?? data.items.length,
        page: data.page ?? Number(query.page ?? 1),
        pageSize: data.pageSize ?? Number(query.pageSize ?? 20),
      };
    },
    job: unsupported,
    cancelJob: unsupported,
    cliQuotas: (values) =>
      invocations.send(
        requestUrl(
          root + "/cli/quotas",
          values
            ? {
                engine: values.engine,
                refresh: values.refresh === undefined ? undefined : String(values.refresh),
              }
            : undefined,
        ),
      ),
    cliEngines: (values) =>
      settings.send(
        requestUrl(
          root + "/cli/engines",
          values?.refresh === undefined ? undefined : { refresh: String(values.refresh) },
        ),
      ),
    discoverCliEngine: (engine, values) =>
      settings.send(
        requestUrl(
          `${root}/cli/engines/${encodeURIComponent(engine)}/discover`,
          values?.refresh === undefined ? undefined : { refresh: String(values.refresh) },
        ),
        "POST",
      ),
    cliExtensions: (engine, kind) =>
      settings.send(
        `${root}/cli/engines/${encodeURIComponent(engine)}/extensions/${encodeURIComponent(kind)}`,
        "POST",
      ),
    changeCliExtension: (engine, kind, input) =>
      settings.write(() =>
        settings.send(
          `${root}/cli/engines/${encodeURIComponent(engine)}/extensions/${encodeURIComponent(kind)}/change`,
          "POST",
          input,
        ),
      ),
    cliExtensionLifecycle: unsupported,
  };
}
