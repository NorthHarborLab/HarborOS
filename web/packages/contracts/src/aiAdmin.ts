export type DesktopAiAdminKind = "settings" | "playground" | "invocations" | "jobs";

export type DesktopAiAdminMethod =
  | "aiAdmin.settings.providerSecretRecords"
  | "aiAdmin.settings.get"
  | "aiAdmin.settings.editAccess"
  | "aiAdmin.settings.update"
  | "aiAdmin.models.list"
  | "aiAdmin.playground.complete"
  | "aiAdmin.playground.stream"
  | "aiAdmin.playground.cancelStream"
  | "aiAdmin.playground.embeddings.create"
  | "aiAdmin.playground.mediaTests.create"
  | "aiAdmin.playground.mediaTests.get"
  | "aiAdmin.playground.mediaTests.content"
  | "aiAdmin.jobs.create"
  | "aiAdmin.jobs.list"
  | "aiAdmin.jobs.get"
  | "aiAdmin.jobs.cancel"
  | "aiAdmin.invocations.list"
  | "aiAdmin.usage.get"
  | "aiAdmin.usage.overview"
  | "aiAdmin.usage.cliQuotasGet"
  | "aiAdmin.cli.engines"
  | "aiAdmin.cli.catalog"
  | "aiAdmin.cli.extensionsList"
  | "aiAdmin.cli.changeExtension"
  | "aiAdmin.cli.extensionLifecycle";

export const desktopCliEngines = [
  "agy",
  "codex",
  "opencode",
  "deepseek-harness",
  "cursor",
] as const;
export type DesktopAiCliEngineCode = (typeof desktopCliEngines)[number];

export function isDesktopCliEngine(value: unknown): value is DesktopAiCliEngineCode {
  return desktopCliEngines.some((code) => code === value);
}
export type DesktopAiCliExtensionKind = "mcp" | "plugin" | "hook";

export interface DesktopAiCliEngineSetting {
  code: DesktopAiCliEngineCode;
  displayName?: string | null;
  enabled: boolean;
  executablePath?: string | null;
}

export interface DesktopAiCliEngineStatus {
  engine: DesktopAiCliEngineCode;
  displayName: string;
  enabled: boolean;
  available: boolean;
  executablePath: string | null;
  configuredExecutablePath: string | null;
  version: string | null;
  supportedModes: string[];
  supportedEfforts: string[];
}

export interface DesktopAiCliEnginesResult {
  engines: DesktopAiCliEngineStatus[];
  capturedAt: string;
  fromCache: boolean;
}

export interface DesktopAiCliModel {
  id: string;
  displayName: string;
  description?: string | null;
  isDefault: boolean;
  efforts: string[];
  defaultEffort: string | null;
  inputModalities?: string[] | null;
  serviceTiers?: string[] | null;
}

export interface DesktopAiCliCommand {
  name: string;
  description: string;
  inputHint?: string | null;
  scope: string;
}

export interface DesktopAiCliQuota {
  label: string;
  remainingPercent: number;
  resetsAt: string | null;
}

export interface DesktopAiCliCatalog {
  engine: DesktopAiCliEngineCode;
  protocol: string;
  accountType: string | null;
  loginRequired: boolean;
  models: DesktopAiCliModel[];
  modes: string[];
  commands: DesktopAiCliCommand[];
  quotas: DesktopAiCliQuota[];
  capturedAt: string;
  fromCache: boolean;
  warnings: string[];
}

export interface DesktopAiCliEngineQuotaSummary {
  engine: DesktopAiCliEngineCode;
  displayName: string;
  enabled: boolean;
  available: boolean;
  version: string | null;
  accountType: string | null;
  loginRequired: boolean;
  quotas: DesktopAiCliQuota[];
  capturedAt: string;
  fromCache: boolean;
  warnings: string[];
}

export interface DesktopAiCliQuotasResponse {
  engines: DesktopAiCliEngineQuotaSummary[];
  capturedAt: string;
}

export interface DesktopAiCliHookInfo {
  eventName: string;
  handlerType: string;
  source: string;
  trustStatus: string;
  managed: boolean;
  displayOrder: number;
}

export interface DesktopAiCliExtensionItem {
  name: string;
  transport: string;
  enabled: boolean;
  hook?: DesktopAiCliHookInfo;
  manageable?: boolean;
  lifecycle?: "install" | "remove";
}

export interface DesktopAiCliExtensionCatalog {
  engine: DesktopAiCliEngineCode;
  kind: DesktopAiCliExtensionKind;
  items: DesktopAiCliExtensionItem[];
}

export interface DesktopAiCliExtensionChangeInput {
  name: string;
  enabled: boolean;
  reviewId: string | null;
}

export interface DesktopAiCliExtensionChangeResult {
  engine: DesktopAiCliEngineCode;
  kind: DesktopAiCliExtensionKind;
  name: string;
  enabled: boolean;
  reviewId: string | null;
}

export interface DesktopAiCliExtensionLifecycleInput {
  name: string;
  operation: "install" | "remove";
  reviewId: string | null;
}

export interface DesktopAiCliExtensionLifecycleResult {
  engine: DesktopAiCliEngineCode;
  kind: "mcp" | "plugin";
  name: string;
  operation: "install" | "remove";
  reviewId: string | null;
}

export interface DesktopAiPrice {
  currency: "CNY" | "USD";
  matchParameters: Record<string, string>;
  model: string;
  unit: "input_tokens" | "output_tokens" | "requests" | "total_tokens" | "video_seconds";
  unitPrice: string;
  unitQuantity: string;
}
export interface DesktopAiProvider {
  allowInsecureHttp: boolean;
  baseUrl: string;
  capabilities: string;
  code: string;
  displayName?: string;
  enabled: boolean;
  secretReference?: string | null;
  maxDataImageBytes: number;
  protocol: "ark" | "dashscope" | "openai-compatible" | "volcengine-speech";
  timeoutSeconds: number;
}
export interface DesktopAiTokenPricing {
  currency: string;
  inputTiers?: DesktopAiTokenInputTier[] | null;
  inputCacheHitPerMillion: string;
  inputCacheMissPerMillion: string;
  outputPerMillion: string;
  timeOfUse?: DesktopAiTokenPricingTimeOfUse | null;
}
export interface DesktopAiTokenInputTier {
  maxInputTokens: string;
  prices: Omit<DesktopAiTokenPricing, "currency" | "inputTiers" | "timeOfUse">;
}
export interface DesktopAiTokenPricingTimeOfUse {
  excludedDates: string[];
  periods: DesktopAiTokenPricingPeriod[];
  timeZone: string;
}
export interface DesktopAiTokenPricingPeriod {
  daysOfWeek: number[];
  endTime: string;
  id: string;
  name: string;
  prices: Omit<DesktopAiTokenPricing, "currency" | "inputTiers" | "timeOfUse">;
  startTime: string;
}
export interface DesktopAiModel {
  capabilities: string;
  embeddingPricing?: DesktopAiEmbeddingPricing | null;
  embeddingProtocol?: "ark-text" | "ark-multimodal" | null;
  enabled: boolean;
  id: string;
  maxConcurrent: number;
  maxOutputTokenParameter?: "max_tokens" | "max_completion_tokens" | null;
  pricing?: DesktopAiPrice[];
  provider: string;
  requestsPerMinute: number;
  speech?: DesktopAiSpeechSettings | null;
  tokenPricing?: DesktopAiTokenPricing | null;
  upstreamModel: string;
}
export interface DesktopAiSpeechSettings {
  clearPricing?: boolean;
  voices: Array<{ id: string; name: string }>;
  pricing?: { currency: "CNY" | "USD"; perThousandCharacters: string } | null;
}
export interface DesktopAiEmbeddingPricing {
  currency: string;
  imagePerMillion: string;
  textPerMillion: string;
}
export interface DesktopAiSettings {
  id: "global";
  version?: string;
  readableFields: string[];
  editableFields: string[];
  providers?: DesktopAiProvider[];
  models?: DesktopAiModel[];
  cliEngines?: DesktopAiCliEngineSetting[];
}
export interface DesktopAiSettingsUpdate {
  version: string;
  providers?: DesktopAiProvider[];
  models?: DesktopAiModel[];
  cliEngines?: DesktopAiCliEngineSetting[];
}
export interface DesktopAiMessagePart {
  type: "text" | "image";
  text?: string;
  url?: string;
  detail?: "auto" | "high" | "low";
}
export interface DesktopAiMessage {
  role: "Assistant" | "System" | "Tool" | "User";
  parts: DesktopAiMessagePart[];
}
export interface DesktopAiRequest {
  maxOutputTokens?: number;
  messages: DesktopAiMessage[];
  mode: "complete" | "stream";
  model: string;
  requiredCapabilities: string;
  scene: string;
  thinkingEnabled?: boolean | null;
  translation?: DesktopAiTranslationOptions | null;
}
export interface DesktopAiTranslationOptions {
  sourceLanguage?: string | null;
  targetLanguage: string;
}
export interface DesktopAiCompletion {
  finishReason?: string;
  message?: DesktopAiMessage;
  model: string;
  provider: string;
  providerRequestId?: string;
  reasoningContent?: string | null;
  usage?: DesktopAiUsage;
}
export interface DesktopAiUsage {
  cacheHitInputTokens?: string | null;
  cacheMissInputTokens?: string | null;
  inputTokens: string;
  outputTokens: string;
  totalTokens: string;
}
export type DesktopAiMediaTestKind = "3d" | "image" | "video";
export type DesktopAiMediaTestStatus =
  | "failed"
  | "pending"
  | "processing"
  | "succeeded"
  | "unknown";
export interface DesktopAiMediaTestRequest {
  duration?: number | null;
  inputImageUrl?: string | null;
  kind: DesktopAiMediaTestKind;
  model: string;
  prompt?: string | null;
  ratio?: "adaptive" | "1:1" | "4:3" | "3:4" | "16:9" | "9:16" | "21:9" | null;
  requestId: string;
  resolution?: "480p" | "720p" | "1080p" | null;
  scene: string;
  seed?: number | null;
  size?: string | null;
  watermark?: boolean | null;
}
export interface DesktopAiMediaTestOutput {
  type: DesktopAiMediaTestKind;
  url: string;
}
export interface DesktopAiMediaTestUsage {
  images?: string | null;
  outputTokens?: string | null;
  videoSeconds?: string | null;
}
export interface DesktopAiMediaTestCost {
  amount?: string | null;
  currency?: string | null;
  status: "calculated" | "unknown";
  unit?: "output_tokens" | "requests" | null;
  unitPrice?: string | null;
  unitQuantity?: string | null;
}
export interface DesktopAiMediaTest {
  completedAt?: string | null;
  cost?: DesktopAiMediaTestCost | null;
  createdAt: string;
  errorCode?: string | null;
  id: string;
  kind: DesktopAiMediaTestKind;
  model?: string;
  outputs?: DesktopAiMediaTestOutput[] | null;
  provider?: string;
  requestId: string;
  scene?: string;
  status: DesktopAiMediaTestStatus;
  usage?: DesktopAiMediaTestUsage | null;
}
export interface DesktopAiMediaTestResult {
  item: DesktopAiMediaTest;
  readableFields: string[];
}
export interface DesktopAiMediaTestContent {
  bytes: ArrayBuffer;
  contentType: string;
  fileName: string;
}
export type DesktopAiEmbeddingPart =
  | { text: string; type: "text" }
  | { dataUrl: string; type: "image" };
export interface DesktopAiEmbeddingRequest {
  dimensions?: 1024 | 2048;
  instructions?: string | null;
  model: string;
  multiVector?: boolean;
  parts: DesktopAiEmbeddingPart[];
  requestId: string;
  scene: string;
  sparse?: boolean;
}
export interface DesktopAiSparseEmbeddingValue {
  index: number;
  value: number;
}
export interface DesktopAiEmbeddingData {
  dense: number[];
  index: number;
  multiVector?: number[][];
  sparse?: DesktopAiSparseEmbeddingValue[];
}
export interface DesktopAiEmbeddingUsage {
  imageTokens?: string;
  inputTokens: string;
  textTokens?: string;
  totalTokens: string;
}
export interface DesktopAiEmbeddingCost {
  amount?: string | null;
  currency?: string | null;
  reason?: string | null;
  status: "calculated" | "unknown";
}
export interface DesktopAiEmbeddingResult {
  cost?: DesktopAiEmbeddingCost;
  data: DesktopAiEmbeddingData[];
  dimensions: number;
  id: string;
  model: string;
  provider: string;
  usage: DesktopAiEmbeddingUsage;
}
export interface DesktopAiStreamItem {
  event: string;
  data: string;
}
export interface DesktopAiStreamPayload {
  finishReason?: string | null;
  kind?: "Completed" | "ReasoningDelta" | "Started" | "TextDelta" | "ToolCallDelta" | "Usage";
  model?: string | null;
  provider?: string | null;
  providerRequestId?: string | null;
  reasoningDelta?: string | null;
  textDelta?: string | null;
  toolCall?: DesktopJson | null;
  usage?: DesktopAiUsage | null;
}
export interface DesktopAiStreamEvent extends DesktopAiStreamItem {
  requestId: string;
  done: boolean;
}
export interface DesktopAiOption {
  id: string;
  capabilities?: string;
  embeddingProtocol?: "ark-text" | "ark-multimodal" | null;
  enabled?: boolean;
  provider?: string;
  upstreamModel?: string;
  protocol?: string;
  source?: "ai" | "video" | "image" | "3d" | "embedding" | "speech";
}
export interface DesktopAiPage<T> {
  items: T[];
  page: number;
  pageSize: number;
  total: number;
  readableFields?: string[];
}
export interface DesktopAiInvocation extends Record<string, unknown> {
  images?: string | null;
  characters?: string | null;
  cacheHitInputCost?: string | null;
  cacheHitInputTokens?: string | null;
  cacheMissInputCost?: string | null;
  cacheMissInputTokens?: string | null;
  costAmount?: string | null;
  costCurrency?: string | null;
  costReason?: string | null;
  costStatus?: "calculated" | "unknown";
  id: string;
  inputCost?: string | null;
  createdAt: string;
  outputCost?: string | null;
  pricingCalendarVersion?: string | null;
  pricingCurrency?: string | null;
  pricingEvaluatedAt?: string | null;
  pricingInputCacheHitPerMillion?: string | null;
  pricingInputCacheMissPerMillion?: string | null;
  pricingOutputPerMillion?: string | null;
  pricingPeriod?: "default" | "off-peak" | "peak" | "scheduled" | "standard" | "unknown";
  pricingPeriodName?: string | null;
  source?: "ai" | "video" | "image" | "3d" | "embedding" | "speech";
}
export interface DesktopAiJob extends Record<string, unknown> {
  id: string;
  status?: string;
  cancellationRequested?: boolean;
  result?: DesktopAiCompletion | null;
}
export interface DesktopAiCurrencyCost {
  amount: string;
  currency: string;
}
export interface DesktopAiCostBreakdown {
  aiAmount: string;
  aiCalculatedCount: string;
  currency: string;
  videoConfirmedAmount: string;
  videoConfirmedCount: string;
  videoEstimatedAmount: string;
  videoEstimatedCount: string;
}
export interface DesktopAiDailyCost {
  costUnknownCount?: string;
  costs?: DesktopAiCostBreakdown[];
  date: string;
}
export interface DesktopAiDailyUsage {
  cacheHitInputTokens?: string | null;
  cacheMissInputTokens?: string | null;
  characters?: string | null;
  costUnknownCount?: string;
  date: string;
  failedCount?: string;
  images?: string | null;
  inputTokens?: string | null;
  outputTokens?: string | null;
  requestCount?: string;
  succeededCount?: string;
  totalTokens?: string | null;
  unknownCount?: string;
  usageUnknownCount?: string;
  videoSeconds?: string | null;
}
export interface DesktopAiModelUsageSummary {
  cacheHitInputTokens?: string | null;
  cacheMissInputTokens?: string | null;
  images?: string | null;
  characters?: string | null;
  costUnknownCount?: string;
  costs?: DesktopAiCostBreakdown[];
  failedCount?: string;
  inputTokens?: string | null;
  model: string;
  outputTokens?: string | null;
  requestCount?: string;
  source: "ai" | "video" | "image" | "3d" | "embedding" | "speech";
  succeededCount?: string;
  totalTokens?: string | null;
  unknownCount?: string;
  usageUnknownCount?: string;
  videoSeconds?: string | null;
}
export interface DesktopAiProviderUsageSummary {
  cacheHitInputTokens?: string | null;
  cacheMissInputTokens?: string | null;
  characters?: string | null;
  costUnknownCount?: string;
  costs?: DesktopAiCostBreakdown[];
  failedCount?: string;
  images?: string | null;
  inputTokens?: string | null;
  outputTokens?: string | null;
  provider: string;
  requestCount?: string;
  succeededCount?: string;
  totalTokens?: string | null;
  unknownCount?: string;
  usageUnknownCount?: string;
  videoSeconds?: string | null;
}
export interface DesktopAiSceneUsageSummary {
  cacheHitInputTokens?: string | null;
  cacheMissInputTokens?: string | null;
  characters?: string | null;
  costUnknownCount?: string;
  costs?: DesktopAiCostBreakdown[];
  failedCount?: string;
  images?: string | null;
  inputTokens?: string | null;
  outputTokens?: string | null;
  requestCount?: string;
  scene: string;
  succeededCount?: string;
  totalTokens?: string | null;
  unknownCount?: string;
  usageUnknownCount?: string;
  videoSeconds?: string | null;
}
export interface DesktopAiUsageSourceSummary extends Record<string, unknown> {
  cacheHitInputTokens?: string | null;
  cacheMissInputTokens?: string | null;
  images?: string | null;
  characters?: string | null;
  costs?: DesktopAiCurrencyCost[];
  failedCount?: string;
  inputTokens?: string | null;
  outputTokens?: string | null;
  requestCount?: string;
  source?: "ai" | "video" | "image" | "3d" | "embedding" | "speech";
  succeededCount?: string;
  totalTokens?: string | null;
  unknownCount?: string;
  usageUnknownCount?: string;
  costUnknownCount?: string;
  videoSeconds?: string | null;
}
export interface DesktopAiUsageSummary extends Record<string, unknown> {
  cacheHitInputTokens?: string | null;
  cacheMissInputTokens?: string | null;
  images?: string | null;
  characters?: string | null;
  costBreakdowns?: DesktopAiCostBreakdown[];
  costs?: DesktopAiCurrencyCost[];
  dailyCosts?: DesktopAiDailyCost[];
  dailyUsage?: DesktopAiDailyUsage[];
  id: "summary";
  modelSummaries?: DesktopAiModelUsageSummary[];
  providerSummaries?: DesktopAiProviderUsageSummary[];
  readableFields?: string[];
  sceneSummaries?: DesktopAiSceneUsageSummary[];
  sources?: DesktopAiUsageSourceSummary[];
}
export interface DesktopAiUsagePeriodSummary {
  requestCount?: string;
  succeededCount?: string;
  failedCount?: string;
  unknownCount?: string;
  inputTokens?: string | null;
  outputTokens?: string | null;
  totalTokens?: string | null;
  costUnknownCount?: string;
  costs?: DesktopAiCurrencyCost[];
}
export interface DesktopAiUsageOverview {
  id: "overview";
  scope?: string;
  todayDate?: string;
  today?: DesktopAiUsagePeriodSummary;
  allTime?: DesktopAiUsagePeriodSummary;
  readableFields?: string[];
}
export interface DesktopAiInvocationQuery extends Record<string, string | number | undefined> {
  from?: string;
  to?: string;
}
export interface DesktopAiUsageQuery extends Record<string, string | undefined> {
  from?: string;
  model?: string;
  scene?: string;
  to?: string;
}

export type DesktopJson =
  | null
  | boolean
  | number
  | string
  | DesktopJson[]
  | { [key: string]: DesktopJson };

export interface DesktopAiAdmin {
  providerSecretRecords(): Promise<string[]>;
  settings(): Promise<DesktopAiSettings>;
  settingsEditAccess(): Promise<{ editableFields: string[] }>;
  updateSettings(input: DesktopAiSettingsUpdate): Promise<DesktopAiSettings>;
  models(): Promise<{ items: DesktopAiOption[] }>;
  complete(input: DesktopAiRequest): Promise<DesktopAiCompletion>;
  stream(input: DesktopAiRequest, requestId: string): Promise<void>;
  cancelStream(): Promise<void>;
  embedding(input: DesktopAiEmbeddingRequest): Promise<DesktopAiEmbeddingResult>;
  createMediaTest(input: DesktopAiMediaTestRequest): Promise<DesktopAiMediaTestResult>;
  mediaTest(id: string): Promise<DesktopAiMediaTestResult>;
  mediaTestContent(id: string, index: number): Promise<DesktopAiMediaTestContent>;
  createJob(input: DesktopAiRequest): Promise<DesktopAiJob>;
  jobs(query: Record<string, string | number | undefined>): Promise<DesktopAiPage<DesktopAiJob>>;
  job(id: string): Promise<DesktopAiJob>;
  cancelJob(id: string): Promise<DesktopAiJob>;
  invocations(query: DesktopAiInvocationQuery): Promise<DesktopAiPage<DesktopAiInvocation>>;
  usage(query: DesktopAiUsageQuery): Promise<DesktopAiUsageSummary>;
  usageOverview(): Promise<DesktopAiUsageOverview>;
  cliQuotas(options?: {
    engine?: DesktopAiCliEngineCode;
    refresh?: boolean;
  }): Promise<DesktopAiCliQuotasResponse>;
  cliEngines(options?: { refresh?: boolean }): Promise<DesktopAiCliEnginesResult>;
  discoverCliEngine(
    engine: DesktopAiCliEngineCode,
    options?: { refresh?: boolean },
  ): Promise<DesktopAiCliCatalog>;
  cliExtensions(
    engine: DesktopAiCliEngineCode,
    kind: DesktopAiCliExtensionKind,
  ): Promise<DesktopAiCliExtensionCatalog>;
  changeCliExtension(
    engine: DesktopAiCliEngineCode,
    kind: DesktopAiCliExtensionKind,
    input: DesktopAiCliExtensionChangeInput,
  ): Promise<DesktopAiCliExtensionChangeResult>;
  cliExtensionLifecycle(
    engine: DesktopAiCliEngineCode,
    kind: "mcp" | "plugin",
    input: DesktopAiCliExtensionLifecycleInput,
  ): Promise<DesktopAiCliExtensionLifecycleResult>;
}
export type DesktopAiClient = Omit<DesktopAiAdmin, "stream"> & {
  stream(input: DesktopAiRequest, onEvent: (event: DesktopAiStreamEvent) => void): Promise<void>;
};
