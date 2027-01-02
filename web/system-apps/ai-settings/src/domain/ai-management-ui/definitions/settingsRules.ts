import type {
  DesktopAiModel,
  DesktopAiPrice,
  DesktopAiProvider,
  DesktopAiTokenPricing,
  DesktopAiTokenInputTier,
  DesktopAiTokenPricingPeriod,
  DesktopAiTokenPricingTimeOfUse,
} from "@mistyberry/desktop-sdk";
import { plainDto } from "./plainDto";
import { isValidIanaTimeZone, parseAiSpeechSettings } from "@mistyberry/desktop-sdk";
import type { SettingsRow, SettingsSection } from "./types";

export const capabilityOptions = [
  ["Text", "文本生成"],
  ["Vision", "图片理解"],
  ["Streaming", "流式响应"],
  ["Thinking", "思考推理"],
  ["StructuredOutput", "结构化输出"],
  ["ToolCalls", "工具调用"],
  ["Embedding", "向量"],
  ["Translation", "文本翻译"],
  ["ImageGeneration", "图片生成"],
  ["ThreeDGeneration", "3D 生成"],
  ["Video", "视频生成"],
  ["SpeechSynthesis", "语音合成"],
] as const;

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
  if (index < 0) throw new Error("配置已被删除，请刷新后重试");
  next[index] = plainDto(row);
  return next;
}

export function withoutSettingsRow(rows: SettingsRow[], row: SettingsRow): SettingsRow[] {
  return rows.filter((item) => identity(item) !== identity(row)).map((item) => plainDto(item));
}

export function capabilityTokens(value: string): string[] {
  const known = new Map(capabilityOptions.map(([key]) => [key.toLowerCase(), key]));
  return value
    .split(",")
    .map((item) => item.trim())
    .filter(Boolean)
    .map((item) => known.get(item.toLowerCase()) ?? item);
}

export function capabilityLabel(value: string): string {
  return capabilityOptions.find(([key]) => key.toLowerCase() === value.toLowerCase())?.[1] ?? value;
}

export function protocolLabel(value: DesktopAiProvider["protocol"]): string {
  if (value === "openai-compatible") return "OpenAI 兼容";
  if (value === "ark") return "火山方舟";
  if (value === "dashscope") return "阿里云百炼";
  if (value === "volcengine-speech") return "火山语音";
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
  for (const [index, item] of items.entries()) {
    const prefix = `第 ${index + 1} 条费率`;
    if (!allowedUnits.has(item.unit)) errors.push(`${prefix}的计量单位与模型能力不匹配`);
    const keys = Object.keys(item.matchParameters);
    const allowedKeys =
      item.unit === "requests" || (allowImageTokenUnit && kinds.includes("image"))
        ? new Set(["size"])
        : new Set(["resolution", "ratio", "duration"]);
    if (keys.some((key) => !allowedKeys.has(key))) errors.push(`${prefix}包含不支持的匹配参数`);
    const size = item.matchParameters.size;
    if (size !== undefined && !imageSizeValid(size)) errors.push(`${prefix}的 size 无效`);
    const resolution = item.matchParameters.resolution;
    if (resolution !== undefined && !["480p", "720p", "1080p"].includes(resolution))
      errors.push(`${prefix}的 resolution 无效`);
    const ratio = item.matchParameters.ratio;
    if (
      ratio !== undefined &&
      !["adaptive", "1:1", "4:3", "3:4", "16:9", "9:16", "21:9"].includes(ratio)
    )
      errors.push(`${prefix}的 ratio 无效`);
    const duration = item.matchParameters.duration;
    if (
      duration !== undefined &&
      (!/^\d+$/.test(duration) || Number(duration) < 4 || Number(duration) > 30)
    )
      errors.push(`${prefix}的 duration 须为 4 到 30 的整数`);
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
  ].sort((left, right) => left.localeCompare(right));
}

export function validateProvider(provider: DesktopAiProvider, creating = false): string[] {
  const errors: string[] = [];
  if (!codePattern.test(provider.code)) errors.push("供应商代码格式无效");
  try {
    const url = new URL(provider.baseUrl);
    if (!["https:", "http:"].includes(url.protocol)) throw new Error();
  } catch {
    errors.push("请输入完整的 HTTP 或 HTTPS 地址");
  }
  if (
    !Number.isInteger(provider.timeoutSeconds) ||
    provider.timeoutSeconds < 1 ||
    provider.timeoutSeconds > 240
  )
    errors.push("超时秒数须在 1 到 240 之间");
  if (
    !Number.isInteger(provider.maxDataImageBytes) ||
    provider.maxDataImageBytes < 1 ||
    provider.maxDataImageBytes > 1_500_000
  )
    errors.push("Data Image 上限须在 1 到 1500000 字节之间");
  if (creating && !provider.secretReference?.trim())
    errors.push("请选择包含供应商 API Key 的密钥记录");
  if (provider.protocol === "volcengine-speech") {
    if (
      provider.baseUrl !== "https://openspeech.bytedance.com/" &&
      provider.baseUrl !== "https://openspeech.bytedance.com"
    )
      errors.push("火山语音须使用官方地址 https://openspeech.bytedance.com/");
    if (provider.capabilities !== "SpeechSynthesis")
      errors.push("火山语音供应商仅支持语音合成能力");
    if (provider.allowInsecureHttp) errors.push("火山语音不支持 HTTP 测试端点");
  } else if (hasCapability(provider.capabilities, "SpeechSynthesis")) {
    errors.push("语音合成须使用独立火山语音协议");
  }
  return errors;
}

export function validateModel(
  model: DesktopAiModel,
  providers: readonly DesktopAiProvider[],
): string[] {
  const errors: string[] = [];
  const provider = providers.find((item) => item.code === model.provider);
  if (!codePattern.test(model.id)) errors.push("逻辑模型 ID 格式无效");
  if (!provider) errors.push("请选择已接入的供应商");
  if (!model.upstreamModel.trim() || model.upstreamModel.length > 200)
    errors.push("上游模型 ID 须为 1 到 200 个字符");
  if (
    !Number.isInteger(model.maxConcurrent) ||
    model.maxConcurrent < 1 ||
    model.maxConcurrent > 1000
  )
    errors.push("最大并发须在 1 到 1000 之间");
  if (
    !Number.isInteger(model.requestsPerMinute) ||
    model.requestsPerMinute < 1 ||
    model.requestsPerMinute > 100000
  )
    errors.push("每分钟请求须在 1 到 100000 之间");
  const capabilities = capabilityTokens(model.capabilities);
  if (capabilities.length === 0) errors.push("至少选择一项能力");
  if (
    provider?.protocol === "volcengine-speech" ||
    hasCapability(model.capabilities, "SpeechSynthesis")
  ) {
    if (
      provider?.protocol !== "volcengine-speech" ||
      capabilities.length !== 1 ||
      capabilities[0] !== "SpeechSynthesis"
    )
      errors.push("语音合成须使用独立火山语音供应商且不能混用其他能力");
    if (model.upstreamModel !== "seed-tts-2.0") errors.push("当前语音资源须为 seed-tts-2.0");
    try {
      parseAiSpeechSettings(model.speech);
    } catch {
      errors.push("请配置一至六十四个有效且不重复的音色，并检查字符报价");
    }
  }
  if (
    model.embeddingProtocol != null &&
    !["ark-text", "ark-multimodal"].includes(model.embeddingProtocol)
  )
    errors.push("向量接口协议无效");
  if (provider?.protocol === "openai-compatible") {
    if (hasCapability(model.capabilities, "Embedding") && capabilities.length > 1)
      errors.push("OpenAI 向量模型不能与其他能力混用");
    if (hasCapability(model.capabilities, "ImageGeneration") && capabilities.length > 1)
      errors.push("OpenAI 图片生成模型不能与其他能力混用");
    if (model.embeddingProtocol != null)
      errors.push("OpenAI 向量模型固定使用标准 /embeddings 接口，不能设置方舟向量协议");
    if (
      hasCapability(model.capabilities, "Translation") &&
      !hasCapability(model.capabilities, "Text")
    )
      errors.push("翻译模型须同时勾选文字生成能力");
  }
  errors.push(...validateTokenPricing(model.tokenPricing));
  if (hasCapability(model.capabilities, "Embedding"))
    errors.push(...validateEmbeddingPricing(model.embeddingPricing));
  return errors;
}

export function validateTokenPricing(pricing?: DesktopAiTokenPricing | null): string[] {
  if (!pricing) return [];
  const errors: string[] = [];
  if (!/^[A-Z]{3}$/.test(pricing.currency)) errors.push("Token 价格币种须为三位大写代码");
  const values = [
    pricing.inputCacheHitPerMillion,
    pricing.inputCacheMissPerMillion,
    pricing.outputPerMillion,
  ];
  const rootPriceInvalid = values.some((value) => !tokenPriceValueValid(value));
  if (pricing.timeOfUse && pricing.inputTiers != null)
    errors.push("Token 价格不能同时配置时段与输入长度阶梯");
  if (pricing.inputTiers != null) errors.push(...validateTokenInputTiers(pricing.inputTiers));
  if (rootPriceInvalid)
    errors.push(
      pricing.inputTiers != null
        ? "Token 阶梯兼容价格须为 0 至 1000000000000，且最多保留 12 位小数"
        : "Token 默认价格须为 0 至 1000000000000，且最多保留 12 位小数",
    );
  if (pricing.timeOfUse) errors.push(...validateTokenPricingSchedule(pricing.timeOfUse));
  return errors;
}

export function validateEmbeddingPricing(pricing?: DesktopAiModel["embeddingPricing"]): string[] {
  if (!pricing) return [];
  const errors: string[] = [];
  if (!/^[A-Z]{3}$/.test(pricing.currency)) errors.push("向量价格币种须为三位大写代码");
  if (![pricing.textPerMillion, pricing.imagePerMillion].every(tokenPriceValueValid))
    errors.push("向量价格须为 0 至 1000000000000，且最多保留 12 位小数");
  return errors;
}

export function validateTokenInputTiers(tiers: readonly DesktopAiTokenInputTier[]): string[] {
  const errors: string[] = [];
  if (tiers.length < 1 || tiers.length > 32) errors.push("输入长度阶梯须配置 1 到 32 条");
  let previous = 0n;
  for (const [index, tier] of tiers.entries()) {
    const prefix = `第 ${index + 1} 个输入长度阶梯`;
    if (!/^[1-9]\d{0,18}$/.test(tier.maxInputTokens)) {
      errors.push(`${prefix}上界须为 1 至 9223372036854775807 的规范正整数`);
    } else {
      const upperBound = BigInt(tier.maxInputTokens);
      if (upperBound > 9_223_372_036_854_775_807n)
        errors.push(`${prefix}上界须为 1 至 9223372036854775807 的规范正整数`);
      else if (upperBound <= previous) errors.push("输入长度阶梯上界须严格递增");
      previous = upperBound;
    }
    if (
      [
        tier.prices.inputCacheHitPerMillion,
        tier.prices.inputCacheMissPerMillion,
        tier.prices.outputPerMillion,
      ].some((value) => !tokenPriceValueValid(value))
    )
      errors.push(`${prefix}价格须为 0 至 1000000000000，且最多保留 12 位小数`);
  }
  return [...new Set(errors)];
}

export function validateTokenPricingSchedule(schedule: DesktopAiTokenPricingTimeOfUse): string[] {
  const errors: string[] = [];
  if (!timeZoneValid(schedule.timeZone)) errors.push("计价时区须为 UTC 或有效的 IANA 时区");
  if (schedule.excludedDates.length > 3660) errors.push("排除日期最多可配置 3660 个");
  if (schedule.excludedDates.some((value) => !calendarDateValid(value)))
    errors.push("排除日期须为有效的 YYYY-MM-DD 日期");
  if (new Set(schedule.excludedDates).size !== schedule.excludedDates.length)
    errors.push("排除日期不能重复");
  if (schedule.periods.length < 1 || schedule.periods.length > 32)
    errors.push("时段规则须配置 1 到 32 条");

  const ids = new Set<string>();
  for (const [index, period] of schedule.periods.entries()) {
    const prefix = `第 ${index + 1} 个时段`;
    if (!/^[a-z0-9][a-z0-9-]{0,39}$/.test(period.id) || ids.has(period.id))
      errors.push(`${prefix}的内部 ID 无效或重复`);
    ids.add(period.id);
    if (!period.name.trim() || period.name.length > 80)
      errors.push(`${prefix}名称须为 1 到 80 个字符`);
    if (
      period.daysOfWeek.length === 0 ||
      period.daysOfWeek.some((day) => !Number.isInteger(day) || day < 1 || day > 7) ||
      new Set(period.daysOfWeek).size !== period.daysOfWeek.length
    )
      errors.push(`${prefix}须选择有效且不重复的星期`);
    if (!clockTimeValid(period.startTime) || !clockTimeValid(period.endTime))
      errors.push(`${prefix}的开始和结束时间须为 HH:mm`);
    else if (period.startTime === period.endTime) errors.push(`${prefix}的开始和结束时间不能相同`);
    if (
      [
        period.prices.inputCacheHitPerMillion,
        period.prices.inputCacheMissPerMillion,
        period.prices.outputPerMillion,
      ].some((value) => !tokenPriceValueValid(value))
    )
      errors.push(`${prefix}价格须为 0 至 1000000000000，且最多保留 12 位小数`);
  }
  if (schedule.periods.every(periodTimesValid) && schedulePeriodsOverlap(schedule.periods))
    errors.push("时段规则在一周内不能重叠，相邻时段可以首尾衔接");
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
