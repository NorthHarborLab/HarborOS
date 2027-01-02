import type {
  DesktopAiModel,
  DesktopAiPrice,
  DesktopAiProvider,
  DesktopAiTokenInputTier,
  DesktopAiTokenPricing,
  DesktopAiTokenPricingPeriod,
  DesktopAiTokenPricingTimeOfUse,
} from "@mistyberry/desktop-sdk";
import { isValidIanaTimeZone, parseAiSpeechSettings } from "@mistyberry/desktop-sdk";
import { t } from "../i18n";
import { plainDto } from "./plainDto";
import type { SettingsRow, SettingsSection } from "./types";

export const capabilityKeys = [
  "Text",
  "Vision",
  "Streaming",
  "Thinking",
  "StructuredOutput",
  "ToolCalls",
  "Embedding",
  "Translation",
  "ImageGeneration",
  "ThreeDGeneration",
  "Video",
  "SpeechSynthesis",
] as const;

export type CapabilityKey = (typeof capabilityKeys)[number];

export function getCapabilityOptions(): ReadonlyArray<readonly [CapabilityKey, string]> {
  return [
    ["Text", t("capText")],
    ["Vision", t("capVision")],
    ["Streaming", t("capStreaming")],
    ["Thinking", t("capThinking")],
    ["StructuredOutput", t("capStructuredOutput")],
    ["ToolCalls", t("capToolCalls")],
    ["Embedding", t("capEmbedding")],
    ["Translation", t("capTranslation")],
    ["ImageGeneration", t("capImageGeneration")],
    ["ThreeDGeneration", t("capThreeDGeneration")],
    ["Video", t("capVideo")],
    ["SpeechSynthesis", t("capSpeechSynthesis")],
  ];
}

export type MediaPricingKind = "image" | "video";

export const codePattern = /^[a-z][a-z0-9.-]{1,99}$/;
const secretRecordPattern =
  /^[A-Za-z0-9\u4e00-\u9fff][A-Za-z0-9\u4e00-\u9fff._-]*(?:\/[A-Za-z0-9\u4e00-\u9fff._-]+)*$/u;

export function identity(row: SettingsRow): string {
  return "id" in row ? row.id : row.code;
}

export function rowsFor(
  section: SettingsSection,
  settings?: {
    models?: DesktopAiModel[];
    providers?: DesktopAiProvider[];
  },
): SettingsRow[] {
  if (section === "models") return settings?.models ?? [];
  return settings?.providers ?? [];
}

export function replaceSettingsRow(
  rows: SettingsRow[],
  row: SettingsRow,
  originalIdentity?: string,
): SettingsRow[] {
  const next = rows.map((item) => plainDto(item));
  if (originalIdentity === undefined) return [...next, plainDto(row)];
  const index = next.findIndex((item) => identity(item) === originalIdentity);
  if (index < 0) throw new Error(t("errConfigDeletedRetry"));
  next[index] = plainDto(row);
  return next;
}

export function withoutSettingsRow(rows: SettingsRow[], row: SettingsRow): SettingsRow[] {
  return rows.filter((item) => identity(item) !== identity(row)).map((item) => plainDto(item));
}

export function capabilityTokens(value: string): string[] {
  const known = new Map<string, string>(capabilityKeys.map((key) => [key.toLowerCase(), key]));
  return value
    .split(",")
    .map((item) => item.trim())
    .filter(Boolean)
    .map((item) => known.get(item.toLowerCase()) ?? item);
}

export function capabilityLabel(value: string): string {
  return (
    getCapabilityOptions().find(([key]) => key.toLowerCase() === value.toLowerCase())?.[1] ?? value
  );
}

export function protocolLabel(value: DesktopAiProvider["protocol"]): string {
  if (value === "openai-compatible") return t("protocolOpenAi");
  if (value === "ark") return t("protocolArk");
  if (value === "dashscope") return t("protocolDashscope");
  if (value === "volcengine-speech") return t("protocolSpeech");
  return value;
}

export function hasCapability(value: string, capability: string): boolean {
  return capabilityTokens(value).some((item) => item.toLowerCase() === capability.toLowerCase());
}

export function mediaPricingKinds(capabilities: string): MediaPricingKind[] {
  const kinds: MediaPricingKind[] = [];
  if (hasCapability(capabilities, "ImageGeneration")) kinds.push("image");
  if (hasCapability(capabilities, "Video")) kinds.push("video");
  return kinds;
}

export function validateMediaPricing(
  items: readonly DesktopAiPrice[],
  kinds: readonly MediaPricingKind[],
  allowImageTokenUnit = false,
): string[] {
  const errors: string[] = [];
  const allowedUnits = new Set([
    ...(kinds.includes("image")
      ? allowImageTokenUnit
        ? ["requests", "output_tokens"]
        : ["requests"]
      : []),
    ...(kinds.includes("video") ? ["output_tokens"] : []),
  ]);
  for (const [zeroIndex, item] of items.entries()) {
    const index = zeroIndex + 1;
    if (!allowedUnits.has(item.unit)) errors.push(t("errMediaUnitMismatch", { index }));
    const keys = Object.keys(item.matchParameters);
    const allowedKeys =
      item.unit === "requests" || (allowImageTokenUnit && kinds.includes("image"))
        ? new Set(["size"])
        : new Set(["resolution", "ratio", "duration"]);
    if (keys.some((key) => !allowedKeys.has(key)))
      errors.push(t("errMediaUnsupportedMatchKey", { index }));
    const size = item.matchParameters.size;
    if (size !== undefined && !imageSizeValid(size))
      errors.push(t("errMediaInvalidSize", { index }));
    const resolution = item.matchParameters.resolution;
    if (resolution !== undefined && !["480p", "720p", "1080p"].includes(resolution))
      errors.push(t("errMediaInvalidResolution", { index }));
    const ratio = item.matchParameters.ratio;
    if (
      ratio !== undefined &&
      !["adaptive", "1:1", "4:3", "3:4", "16:9", "9:16", "21:9"].includes(ratio)
    )
      errors.push(t("errMediaInvalidRatio", { index }));
    const duration = item.matchParameters.duration;
    if (
      duration !== undefined &&
      (!/^\d+$/.test(duration) || Number(duration) < 4 || Number(duration) > 30)
    )
      errors.push(t("errMediaInvalidDuration", { index }));
  }
  return errors;
}

export function displayedMaxOutputTokenParameter(
  value: DesktopAiModel["maxOutputTokenParameter"],
): NonNullable<DesktopAiModel["maxOutputTokenParameter"]> {
  return value ?? "max_completion_tokens";
}

export function setCapability(value: string, capability: string, enabled: boolean): string {
  const tokens = capabilityTokens(value).filter(
    (item) => item.toLowerCase() !== capability.toLowerCase(),
  );
  if (enabled) tokens.push(capability);
  return tokens.join(", ");
}

export function normalizeSecretRecords(records: readonly string[]): string[] {
  return [
    ...new Set(
      records.filter(
        (record) =>
          record.length <= 512 &&
          secretRecordPattern.test(record) &&
          !record.split("/").some((segment) => segment === "." || segment === ".."),
      ),
    ),
  ].sort((left, right) => left.localeCompare(right, "en"));
}

export function validateProvider(provider: DesktopAiProvider, creating = false): string[] {
  const errors: string[] = [];
  if (!codePattern.test(provider.code)) errors.push(t("errProviderCodeInvalid"));
  try {
    const url = new URL(provider.baseUrl);
    if (!["https:", "http:"].includes(url.protocol)) throw new Error();
  } catch {
    errors.push(t("errProviderBaseUrlInvalid"));
  }
  if (
    !Number.isInteger(provider.timeoutSeconds) ||
    provider.timeoutSeconds < 1 ||
    provider.timeoutSeconds > 240
  )
    errors.push(t("errProviderTimeoutRange"));
  if (
    !Number.isInteger(provider.maxDataImageBytes) ||
    provider.maxDataImageBytes < 1 ||
    provider.maxDataImageBytes > 1_500_000
  )
    errors.push(t("errProviderMaxImageRange"));
  if (creating && !provider.secretReference?.trim()) errors.push(t("errProviderSecretRequired"));
  if (provider.protocol === "volcengine-speech") {
    if (
      provider.baseUrl !== "https://openspeech.bytedance.com/" &&
      provider.baseUrl !== "https://openspeech.bytedance.com"
    )
      errors.push(t("errSpeechOfficialUrl"));
    if (provider.capabilities !== "SpeechSynthesis") errors.push(t("errSpeechProviderCapOnly"));
    if (provider.allowInsecureHttp) errors.push(t("errSpeechNoInsecureHttp"));
  } else if (hasCapability(provider.capabilities, "SpeechSynthesis")) {
    errors.push(t("errSpeechRequiresDedicatedProtocol"));
  }
  return errors;
}

export function validateModel(
  model: DesktopAiModel,
  providers: readonly DesktopAiProvider[],
): string[] {
  const errors: string[] = [];
  const provider = providers.find((item) => item.code === model.provider);
  if (!codePattern.test(model.id)) errors.push(t("errModelIdInvalid"));
  if (!provider) errors.push(t("errModelProviderRequired"));
  if (!model.upstreamModel.trim() || model.upstreamModel.length > 200)
    errors.push(t("errModelUpstreamLength"));
  if (
    !Number.isInteger(model.maxConcurrent) ||
    model.maxConcurrent < 1 ||
    model.maxConcurrent > 1000
  )
    errors.push(t("errModelConcurrencyRange"));
  if (
    !Number.isInteger(model.requestsPerMinute) ||
    model.requestsPerMinute < 1 ||
    model.requestsPerMinute > 100000
  )
    errors.push(t("errModelRpmRange"));
  const capabilities = capabilityTokens(model.capabilities);
  if (capabilities.length === 0) errors.push(t("errModelCapabilityRequired"));
  if (
    provider?.protocol === "volcengine-speech" ||
    hasCapability(model.capabilities, "SpeechSynthesis")
  ) {
    if (
      provider?.protocol !== "volcengine-speech" ||
      capabilities.length !== 1 ||
      capabilities[0] !== "SpeechSynthesis"
    )
      errors.push(t("errModelSpeechExclusive"));
    if (model.upstreamModel !== "seed-tts-2.0") errors.push(t("errModelSpeechUpstream"));
    try {
      parseAiSpeechSettings(model.speech);
    } catch {
      errors.push(t("errModelSpeechVoices"));
    }
  }
  if (
    model.embeddingProtocol != null &&
    !["ark-text", "ark-multimodal"].includes(model.embeddingProtocol)
  )
    errors.push(t("errModelEmbeddingProtocolInvalid"));
  if (provider?.protocol === "openai-compatible") {
    if (hasCapability(model.capabilities, "Embedding") && capabilities.length > 1)
      errors.push(t("errOpenAiEmbeddingExclusive"));
    if (hasCapability(model.capabilities, "ImageGeneration") && capabilities.length > 1)
      errors.push(t("errOpenAiImageExclusive"));
    if (model.embeddingProtocol != null) errors.push(t("errOpenAiNoArkEmbeddingProtocol"));
    if (
      hasCapability(model.capabilities, "Translation") &&
      !hasCapability(model.capabilities, "Text")
    )
      errors.push(t("errTranslationNeedsText"));
  }
  errors.push(...validateTokenPricing(model.tokenPricing));
  if (hasCapability(model.capabilities, "Embedding"))
    errors.push(...validateEmbeddingPricing(model.embeddingPricing));
  return errors;
}

export function validateTokenPricing(pricing?: DesktopAiTokenPricing | null): string[] {
  if (!pricing) return [];
  const errors: string[] = [];
  if (!/^[A-Z]{3}$/.test(pricing.currency)) errors.push(t("errTokenCurrencyInvalid"));
  const values = [
    pricing.inputCacheHitPerMillion,
    pricing.inputCacheMissPerMillion,
    pricing.outputPerMillion,
  ];
  const rootPriceInvalid = values.some((value) => !tokenPriceValueValid(value));
  if (pricing.timeOfUse && pricing.inputTiers != null) errors.push(t("errTokenModeConflict"));
  if (pricing.inputTiers != null) errors.push(...validateTokenInputTiers(pricing.inputTiers));
  if (rootPriceInvalid)
    errors.push(
      pricing.inputTiers != null
        ? t("errTokenTierCompatPriceRange")
        : t("errTokenDefaultPriceRange"),
    );
  if (pricing.timeOfUse) errors.push(...validateTokenPricingSchedule(pricing.timeOfUse));
  return errors;
}

export function validateEmbeddingPricing(pricing?: DesktopAiModel["embeddingPricing"]): string[] {
  if (!pricing) return [];
  const errors: string[] = [];
  if (!/^[A-Z]{3}$/.test(pricing.currency)) errors.push(t("errEmbeddingCurrencyInvalid"));
  if (![pricing.textPerMillion, pricing.imagePerMillion].every(tokenPriceValueValid))
    errors.push(t("errEmbeddingPriceRange"));
  return errors;
}

export function validateTokenInputTiers(tiers: readonly DesktopAiTokenInputTier[]): string[] {
  const errors: string[] = [];
  if (tiers.length < 1 || tiers.length > 32) errors.push(t("errInputTierCountRange"));
  let previous = 0n;
  for (const [zeroIndex, tier] of tiers.entries()) {
    const index = zeroIndex + 1;
    if (!/^[1-9]\d{0,18}$/.test(tier.maxInputTokens)) {
      errors.push(t("errInputTierUpperBound", { index }));
    } else {
      const upperBound = BigInt(tier.maxInputTokens);
      if (upperBound > 9_223_372_036_854_775_807n)
        errors.push(t("errInputTierUpperBound", { index }));
      else if (upperBound <= previous) errors.push(t("errInputTierIncreasing"));
      previous = upperBound;
    }
    if (
      [
        tier.prices.inputCacheHitPerMillion,
        tier.prices.inputCacheMissPerMillion,
        tier.prices.outputPerMillion,
      ].some((value) => !tokenPriceValueValid(value))
    )
      errors.push(t("errInputTierPriceRange", { index }));
  }
  return [...new Set(errors)];
}

export function validateTokenPricingSchedule(schedule: DesktopAiTokenPricingTimeOfUse): string[] {
  const errors: string[] = [];
  if (!timeZoneValid(schedule.timeZone)) errors.push(t("errScheduleTimeZoneInvalid"));
  if (schedule.excludedDates.length > 3660) errors.push(t("errScheduleExcludedDatesCount"));
  if (schedule.excludedDates.some((value) => !calendarDateValid(value)))
    errors.push(t("errScheduleExcludedDateInvalid"));
  if (new Set(schedule.excludedDates).size !== schedule.excludedDates.length)
    errors.push(t("errScheduleExcludedDateDuplicate"));
  if (schedule.periods.length < 1 || schedule.periods.length > 32)
    errors.push(t("errSchedulePeriodCountRange"));

  const ids = new Set<string>();
  for (const [zeroIndex, period] of schedule.periods.entries()) {
    const index = zeroIndex + 1;
    if (!/^[a-z0-9][a-z0-9-]{0,39}$/.test(period.id) || ids.has(period.id))
      errors.push(t("errSchedulePeriodIdInvalid", { index }));
    ids.add(period.id);
    if (!period.name.trim() || period.name.length > 80)
      errors.push(t("errSchedulePeriodNameLength", { index }));
    if (
      period.daysOfWeek.length === 0 ||
      period.daysOfWeek.some((day) => !Number.isInteger(day) || day < 1 || day > 7) ||
      new Set(period.daysOfWeek).size !== period.daysOfWeek.length
    )
      errors.push(t("errSchedulePeriodDaysInvalid", { index }));
    if (!clockTimeValid(period.startTime) || !clockTimeValid(period.endTime))
      errors.push(t("errSchedulePeriodTimeFormat", { index }));
    else if (period.startTime === period.endTime)
      errors.push(t("errSchedulePeriodTimeEqual", { index }));
    if (
      [
        period.prices.inputCacheHitPerMillion,
        period.prices.inputCacheMissPerMillion,
        period.prices.outputPerMillion,
      ].some((value) => !tokenPriceValueValid(value))
    )
      errors.push(t("errSchedulePeriodPriceRange", { index }));
  }
  if (schedule.periods.every(periodTimesValid) && schedulePeriodsOverlap(schedule.periods))
    errors.push(t("errSchedulePeriodOverlap"));
  return errors;
}

export function tokenPriceValueValid(value: string): boolean {
  return /^(?:(?:0|[1-9]\d{0,11})(?:\.\d{1,12})?|1000000000000(?:\.0{1,12})?)$/.test(value);
}

export function normalizeTokenPrice(value: string): string {
  const trimmed = value.trim();
  if (!trimmed) return "";
  const match = /^(\d*)(\.\d+)?$/.exec(trimmed);
  if (!match) return trimmed;
  const integer = (match[1] ?? "").replace(/^0+(?=\d)/, "") || "0";
  return `${integer}${match[2] ?? ""}`;
}

export function normalizePositiveInteger(value: string): string {
  const trimmed = value.trim();
  if (!trimmed) return "";
  return /^\d+$/.test(trimmed) ? trimmed.replace(/^0+(?=\d)/, "") : trimmed;
}

export function parseExcludedDates(value: string): string[] {
  return [
    ...new Set(
      value
        .split(/[\s,，]+/u)
        .map((item) => item.trim())
        .filter(Boolean),
    ),
  ];
}

export function createTokenPricingPeriod(
  existingIds: readonly string[],
): DesktopAiTokenPricingPeriod {
  let sequence = 1;
  while (existingIds.includes(`period-${sequence}`)) sequence += 1;
  return {
    daysOfWeek: [],
    endTime: "",
    id: `period-${sequence}`,
    name: "",
    prices: {
      inputCacheHitPerMillion: "",
      inputCacheMissPerMillion: "",
      outputPerMillion: "",
    },
    startTime: "",
  };
}

export function createTokenInputTier(pricing: DesktopAiTokenPricing): DesktopAiTokenInputTier {
  return {
    maxInputTokens: "",
    prices: {
      inputCacheHitPerMillion: pricing.inputCacheHitPerMillion,
      inputCacheMissPerMillion: pricing.inputCacheMissPerMillion,
      outputPerMillion: pricing.outputPerMillion,
    },
  };
}

export function tokenPricingWithInputTiers(
  pricing: DesktopAiTokenPricing,
  tiers: DesktopAiTokenInputTier[],
): DesktopAiTokenPricing {
  const first = tiers[0];
  return {
    ...pricing,
    ...(first ? first.prices : {}),
    inputTiers: tiers,
    timeOfUse: null,
  };
}

export function tokenPricingForMode(
  pricing: DesktopAiTokenPricing,
  mode: "fixed" | "scheduled" | "tiered",
): DesktopAiTokenPricing {
  if (mode === "fixed") return { ...pricing, inputTiers: null, timeOfUse: null };
  if (mode === "tiered") {
    if (pricing.inputTiers != null) return tokenPricingWithInputTiers(pricing, pricing.inputTiers);
    return tokenPricingWithInputTiers(pricing, [createTokenInputTier(pricing)]);
  }
  if (pricing.timeOfUse) return { ...pricing, inputTiers: null };
  return {
    ...pricing,
    inputTiers: null,
    timeOfUse: {
      excludedDates: [],
      periods: [createTokenPricingPeriod([])],
      timeZone: "UTC",
    },
  };
}

function timeZoneValid(value: string): boolean {
  return isValidIanaTimeZone(value);
}

function calendarDateValid(value: string): boolean {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value)) return false;
  try {
    return new Date(`${value}T00:00:00Z`).toISOString().slice(0, 10) === value;
  } catch {
    return false;
  }
}

function clockTimeValid(value: string): boolean {
  return /^(?:[01]\d|2[0-3]):[0-5]\d$/.test(value);
}

function periodTimesValid(period: DesktopAiTokenPricingPeriod): boolean {
  return (
    clockTimeValid(period.startTime) &&
    clockTimeValid(period.endTime) &&
    period.startTime !== period.endTime &&
    period.daysOfWeek.length > 0 &&
    period.daysOfWeek.every((day) => Number.isInteger(day) && day >= 1 && day <= 7)
  );
}

function schedulePeriodsOverlap(periods: readonly DesktopAiTokenPricingPeriod[]): boolean {
  const weekMinutes = 7 * 24 * 60;
  const intervals: Array<[number, number]> = [];
  for (const period of periods) {
    const start = timeToMinutes(period.startTime);
    const end = timeToMinutes(period.endTime);
    for (const day of period.daysOfWeek) {
      const absoluteStart = (day - 1) * 1440 + start;
      const absoluteEnd = (day - 1) * 1440 + (end > start ? end : 1440 + end);
      if (absoluteEnd <= weekMinutes) intervals.push([absoluteStart, absoluteEnd]);
      else {
        intervals.push([absoluteStart, weekMinutes]);
        intervals.push([0, absoluteEnd - weekMinutes]);
      }
    }
  }
  intervals.sort((left, right) => left[0] - right[0] || left[1] - right[1]);
  return intervals.some(([start], index) => index > 0 && start < (intervals[index - 1]?.[1] ?? 0));
}

function timeToMinutes(value: string): number {
  const [hour = "0", minute = "0"] = value.split(":");
  return Number(hour) * 60 + Number(minute);
}

export function modelsForSubmission(
  rows: readonly DesktopAiModel[],
  pricingEditable: boolean,
): DesktopAiModel[] {
  return rows.map((item) => {
    const model = plainDto(item);
    if (!hasCapability(model.capabilities, "SpeechSynthesis")) delete model.speech;
    if (!pricingEditable) {
      delete model.embeddingPricing;
      delete model.pricing;
      delete model.tokenPricing;
      if (model.speech) {
        delete model.speech.pricing;
        delete model.speech.clearPricing;
      }
      return model;
    }
    if (mediaPricingKinds(model.capabilities).length === 0) delete model.pricing;
    if (!hasCapability(model.capabilities, "Embedding")) {
      delete model.embeddingPricing;
      delete model.embeddingProtocol;
    }
    return model;
  });
}

function imageSizeValid(value: string): boolean {
  if (["1K", "1.5K", "2K", "3K", "4K"].includes(value)) return true;
  const match = /^(\d{3,4})x(\d{3,4})$/.exec(value);
  if (!match) return false;
  const width = Number(match[1]);
  const height = Number(match[2]);
  return width >= 512 && width <= 4096 && height >= 512 && height <= 4096;
}

export function selectedProviderAfterFilter(
  rows: readonly Pick<DesktopAiProvider, "code">[],
  current: string,
): string {
  return rows.some((provider) => provider.code === current) ? current : (rows[0]?.code ?? "");
}
