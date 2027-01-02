import { isDesktopCliEngine, isDevExtensionBindingName, isEntityId } from "@desktop/contracts";
import type {
  DesktopAiAdmin,
  DesktopAiAdminMethod,
  DesktopAiCliEngineCode,
  DesktopAiCliExtensionChangeInput,
  DesktopAiCliExtensionKind,
  DesktopAiCliExtensionLifecycleInput,
  DesktopAiEmbeddingRequest,
  DesktopAiMediaTestRequest,
} from "@desktop/contracts";
import { parseAiSpeechSettings } from "./aiSpeechSettings";

function invalid(message = "AI 管理请求参数无效"): Error {
  return Object.assign(new Error(message), { code: "INVALID_REQUEST", status: 400 });
}
function object(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}
function exact(source: Record<string, unknown>, keys: readonly string[]): void {
  if (Object.keys(source).some((key) => !keys.includes(key)))
    throw invalid("AI 管理请求包含未允许字段");
}
function text(value: unknown, maximum = 200): string {
  if (typeof value !== "string" || !value || value.length > maximum) throw invalid();
  return value;
}
function id(value: unknown): string {
  const result = text(value, 36);
  if (!isEntityId(result)) throw invalid();
  return result;
}
function page(
  source: Record<string, unknown>,
  extraKeys: readonly string[] = [],
): Record<string, string | number | undefined> {
  exact(source, ["page", "pageSize", "search", "status", "model", "scene", "source", ...extraKeys]);
  if (
    !Number.isSafeInteger(source.page) ||
    Number(source.page) < 1 ||
    !Number.isSafeInteger(source.pageSize) ||
    Number(source.pageSize) < 1 ||
    Number(source.pageSize) > 100
  )
    throw invalid();
  const result: Record<string, string | number | undefined> = {
    page: Number(source.page),
    pageSize: Number(source.pageSize),
  };
  for (const key of ["search", "status", "model", "scene", "source", ...extraKeys])
    if (source[key] !== undefined) result[key] = text(source[key], 200);
  return result;
}
function validateUtcRange(result: Record<string, string | number | undefined>) {
  const timestamps = [result.from, result.to].filter(
    (value): value is string => value !== undefined,
  );
  for (const value of timestamps)
    if (
      !/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|\+00:00)$/u.test(value) ||
      !Number.isFinite(Date.parse(value))
    )
      throw invalid("AI 调用时间范围必须使用 UTC ISO 8601 格式");
  if (typeof result.from === "string" && typeof result.to === "string") {
    const span = Date.parse(result.to) - Date.parse(result.from);
    if (span <= 0 || span > 366 * 24 * 60 * 60 * 1000) throw invalid("AI 调用时间范围无效");
  }
}
function invocationPage(source: Record<string, unknown>) {
  const result = page(source, ["from", "to"]);
  validateUtcRange(result);
  return result;
}
function input(source: Record<string, unknown>): Record<string, unknown> {
  exact(source, ["input"]);
  return object(source.input);
}
function keys(source: Record<string, unknown>, allowed: readonly string[]): void {
  exact(source, allowed);
}
function aiRequest(value: Record<string, unknown>): never {
  keys(value, [
    "maxOutputTokens",
    "messages",
    "mode",
    "model",
    "requiredCapabilities",
    "scene",
    "thinkingEnabled",
    "translation",
  ]);
  if (!Array.isArray(value.messages) || value.messages.length < 1 || value.messages.length > 100)
    throw invalid();
  if (!["complete", "stream"].includes(String(value.mode))) throw invalid();
  text(value.model, 200);
  text(value.requiredCapabilities, 500);
  text(value.scene, 200);
  if (
    value.maxOutputTokens !== undefined &&
    (!Number.isSafeInteger(value.maxOutputTokens) ||
      Number(value.maxOutputTokens) <= 0 ||
      Number(value.maxOutputTokens) > 1_000_000)
  )
    throw invalid("最大输出 Tokens 必须是 1 到 1000000 的整数");
  if (
    value.thinkingEnabled !== undefined &&
    value.thinkingEnabled !== null &&
    typeof value.thinkingEnabled !== "boolean"
  )
    throw invalid("思考开关必须是布尔值或 null");
  if (value.translation !== undefined && value.translation !== null) {
    const translation = object(value.translation);
    keys(translation, ["sourceLanguage", "targetLanguage"]);
    const languages = new Set([
      "ar",
      "cs",
      "da",
      "de",
      "en",
      "es",
      "fi",
      "fr",
      "hr",
      "hu",
      "id",
      "it",
      "ja",
      "ko",
      "ms",
      "nb",
      "nl",
      "pl",
      "pt",
      "ro",
      "ru",
      "sv",
      "th",
      "tr",
      "uk",
      "vi",
      "zh",
      "zh-Hant",
    ]);
    if (!languages.has(text(translation.targetLanguage, 7))) throw invalid("翻译目标语言无效");
    if (
      translation.sourceLanguage !== undefined &&
      translation.sourceLanguage !== null &&
      !languages.has(text(translation.sourceLanguage, 7))
    )
      throw invalid("翻译源语言无效");
    if (
      value.mode !== "complete" ||
      value.thinkingEnabled === true ||
      (value.maxOutputTokens !== undefined && Number(value.maxOutputTokens) > 3000) ||
      value.messages.length !== 1
    )
      throw invalid("翻译请求参数无效");
    const required = String(value.requiredCapabilities)
      .split(",")
      .map((item) => item.trim().toLowerCase())
      .filter(Boolean);
    if (required.length !== 2 || !required.includes("text") || !required.includes("translation"))
      throw invalid("翻译请求必须仅要求 Text 与 Translation 能力");
    const message = object(value.messages[0]);
    if (message.role !== "User" || !Array.isArray(message.parts) || message.parts.length !== 1)
      throw invalid("翻译请求必须仅包含一段用户文本");
    const part = object(message.parts[0]);
    if (part.type !== "text" || typeof part.text !== "string" || part.text.length > 4000)
      throw invalid("翻译文本长度不能超过 4000 个字符");
  }
  for (const rawMessage of value.messages) {
    const message = object(rawMessage);
    keys(message, ["role", "parts"]);
    if (
      !["Assistant", "System", "Tool", "User"].includes(String(message.role)) ||
      !Array.isArray(message.parts) ||
      !message.parts.length
    )
      throw invalid();
    for (const rawPart of message.parts) {
      const part = object(rawPart);
      keys(part, ["type", "text", "url", "detail"]);
      if (part.type === "text") text(part.text, 100_000);
      else if (part.type === "image") {
        if (typeof part.url !== "string" || !part.url) throw invalid();
        const url = part.url;
        if (/^data:/i.test(url)) {
          if (url.length > 14_000_000 || !/^data:image\/(?:jpeg|png|webp);base64,/i.test(url))
            throw invalid("内联图片仅支持 JPEG、PNG 或 WebP，且长度不能超过 14000000");
        } else {
          if (url.length > 10_000) throw invalid();
          let parsed: URL;
          try {
            parsed = new URL(url);
          } catch {
            throw invalid("图片必须使用公网 HTTPS 地址");
          }
          if (
            parsed.protocol !== "https:" ||
            parsed.username ||
            parsed.password ||
            parsed.hash ||
            !publicImageHost(parsed.hostname)
          )
            throw invalid("图片必须使用不含凭据的公网 HTTPS 地址");
        }
        if (part.detail !== undefined && !["auto", "high", "low"].includes(String(part.detail)))
          throw invalid();
      } else throw invalid();
    }
  }
  return value as never;
}
function optionalNullable<T>(
  source: Record<string, unknown>,
  key: string,
  parse: (value: unknown) => T,
): T | null | undefined {
  return source[key] === undefined || source[key] === null ? source[key] : parse(source[key]);
}
function mediaCode(value: unknown): string {
  const result = text(value, 100);
  if (!/^[a-z0-9][a-z0-9._-]{0,99}$/u.test(result)) throw invalid();
  return result;
}
function embeddingRequest(value: Record<string, unknown>): DesktopAiEmbeddingRequest {
  exact(value, [
    "dimensions",
    "instructions",
    "model",
    "multiVector",
    "parts",
    "requestId",
    "scene",
    "sparse",
  ]);
  if (!Array.isArray(value.parts) || value.parts.length < 1 || value.parts.length > 16)
    throw invalid();
  const parts = value.parts.map((raw) => {
    const part = object(raw);
    if (part.type === "text") {
      exact(part, ["text", "type"]);
      return { type: "text" as const, text: text(part.text, 100_000) };
    }
    if (part.type !== "image") throw invalid();
    exact(part, ["dataUrl", "type"]);
    const dataUrl = text(part.dataUrl, 2 * 1024 * 1024);
    const match = /^data:image\/(?:jpeg|png|webp);base64,([A-Za-z0-9+/]+={0,2})$/u.exec(dataUrl);
    if (!match) throw invalid();
    const payload = match[1]!;
    const decodedBytes =
      Math.floor((payload.length * 3) / 4) -
      (payload.endsWith("==") ? 2 : payload.endsWith("=") ? 1 : 0);
    if (decodedBytes < 1 || decodedBytes > 1_500_000) throw invalid();
    return { type: "image" as const, dataUrl };
  });
  if (JSON.stringify(value).length > 2 * 1024 * 1024) throw invalid();
  const dimensions = value.dimensions === undefined ? undefined : Number(value.dimensions);
  if (dimensions !== undefined && dimensions !== 1024 && dimensions !== 2048) throw invalid();
  if (value.sparse !== undefined && typeof value.sparse !== "boolean") throw invalid();
  if (value.multiVector !== undefined && typeof value.multiVector !== "boolean") throw invalid();
  if (value.sparse === true && parts.some((part) => part.type !== "text")) throw invalid();
  const instructions = optionalNullable(value, "instructions", (entry) => text(entry, 8000));
  return {
    requestId: id(value.requestId),
    scene: mediaCode(value.scene),
    model: value.model === "auto" ? "auto" : mediaCode(value.model),
    parts,
    ...(dimensions === undefined ? {} : { dimensions }),
    ...(instructions === undefined ? {} : { instructions }),
    ...(value.sparse === undefined ? {} : { sparse: value.sparse }),
    ...(value.multiVector === undefined ? {} : { multiVector: value.multiVector }),
  } as DesktopAiEmbeddingRequest;
}
function mediaRequest(value: Record<string, unknown>): DesktopAiMediaTestRequest {
  exact(value, [
    "duration",
    "inputImageUrl",
    "kind",
    "model",
    "prompt",
    "ratio",
    "requestId",
    "resolution",
    "scene",
    "seed",
    "size",
    "watermark",
  ]);
  if (value.kind !== "3d" && value.kind !== "image" && value.kind !== "video") throw invalid();
  if (value.prompt !== undefined && value.prompt !== null && typeof value.prompt !== "string")
    throw invalid();
  const prompt = typeof value.prompt === "string" ? value.prompt.trim() : null;
  if (
    (value.kind !== "3d" && !prompt) ||
    (prompt?.length ?? 0) > 8000 ||
    Array.from(prompt ?? "").some((character) => {
      const code = character.charCodeAt(0);
      return (code < 32 && code !== 9 && code !== 10 && code !== 13) || code === 127;
    })
  )
    throw invalid();
  const model = value.model === "auto" ? "auto" : mediaCode(value.model);
  const inputImageUrl = optionalNullable(value, "inputImageUrl", (entry) => {
    const result = text(entry, 2048);
    let url: URL;
    try {
      url = new URL(result);
    } catch {
      throw invalid();
    }
    if (url.protocol !== "https:" || url.username || url.password) throw invalid();
    return result;
  });
  const size = optionalNullable(value, "size", (entry) => {
    const result = text(entry, 20);
    if (!["1K", "1.5K", "2K", "3K", "4K"].includes(result)) {
      const match = /^(\d{3,4})x(\d{3,4})$/u.exec(result);
      if (!match || [Number(match[1]), Number(match[2])].some((side) => side < 512 || side > 4096))
        throw invalid();
    }
    return result;
  });
  const resolution = optionalNullable(value, "resolution", (entry) => {
    if (!["480p", "720p", "1080p"].includes(String(entry))) throw invalid();
    return entry as "480p" | "720p" | "1080p";
  });
  const ratio = optionalNullable(value, "ratio", (entry) => {
    if (!["adaptive", "1:1", "4:3", "3:4", "16:9", "9:16", "21:9"].includes(String(entry)))
      throw invalid();
    return entry as NonNullable<DesktopAiMediaTestRequest["ratio"]>;
  });
  const integer = (entry: unknown, minimum: number, maximum: number) => {
    if (!Number.isSafeInteger(entry) || Number(entry) < minimum || Number(entry) > maximum)
      throw invalid();
    return Number(entry);
  };
  const duration = optionalNullable(value, "duration", (entry) => integer(entry, 4, 30));
  const seed = optionalNullable(value, "seed", (entry) => integer(entry, -1, 2_147_483_647));
  const watermark = optionalNullable(value, "watermark", (entry) => {
    if (typeof entry !== "boolean") throw invalid();
    return entry;
  });
  if (
    (value.kind === "image" && [resolution, ratio, duration].some((entry) => entry != null)) ||
    (value.kind === "video" && (size != null || inputImageUrl != null)) ||
    (value.kind === "image" && inputImageUrl != null) ||
    (value.kind === "3d" &&
      (inputImageUrl == null ||
        [size, resolution, ratio, duration, seed, watermark].some((entry) => entry != null)))
  )
    throw invalid();
  return {
    kind: value.kind,
    requestId: id(value.requestId),
    scene: mediaCode(value.scene),
    model,
    ...(prompt === null ? {} : { prompt }),
    ...(inputImageUrl === undefined ? {} : { inputImageUrl }),
    ...(size === undefined ? {} : { size }),
    ...(resolution === undefined ? {} : { resolution }),
    ...(ratio === undefined ? {} : { ratio }),
    ...(duration === undefined ? {} : { duration }),
    ...(seed === undefined ? {} : { seed }),
    ...(watermark === undefined ? {} : { watermark }),
  };
}
function publicImageHost(hostname: string): boolean {
  const host = hostname.replace(/^\[|\]$/g, "").toLowerCase();
  if (host === "localhost" || host === "::1") return false;
  const ipv4 = /^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})$/.exec(host);
  if (ipv4) {
    const bytes = ipv4.slice(1).map(Number);
    if (bytes.some((value) => value > 255)) return false;
    return !(
      bytes[0] === 10 ||
      bytes[0] === 127 ||
      (bytes[0] === 169 && bytes[1] === 254) ||
      (bytes[0] === 172 && bytes[1]! >= 16 && bytes[1]! <= 31) ||
      (bytes[0] === 192 && bytes[1] === 168)
    );
  }
  return !/^(?:fe[89ab]|fc|fd|ff)/i.test(host);
}
function cliEngineCode(value: unknown): DesktopAiCliEngineCode {
  if (!isDesktopCliEngine(value)) throw invalid();
  return value;
}
function cliExtensionKind(value: unknown): DesktopAiCliExtensionKind {
  if (value !== "mcp" && value !== "plugin" && value !== "hook") throw invalid();
  return value;
}
function cliLifecycleKind(value: unknown): "mcp" | "plugin" {
  if (value !== "mcp" && value !== "plugin") throw invalid();
  return value;
}
function optionalReviewId(value: unknown): string | null {
  if (value === null || value === undefined) return null;
  if (typeof value !== "string" || !/^[a-f0-9]{32}$/u.test(value)) throw invalid();
  return value;
}
function cliExtensionChangeInput(
  engine: DesktopAiCliEngineCode,
  kind: DesktopAiCliExtensionKind,
  raw: Record<string, unknown>,
): DesktopAiCliExtensionChangeInput {
  keys(raw, ["name", "enabled", "reviewId"]);
  if (typeof raw.enabled !== "boolean") throw invalid();
  if (kind === "hook") {
    const hookName = text(raw.name, 160);
    if (!/^[A-Za-z0-9_][A-Za-z0-9_.:-]*$/u.test(hookName)) throw invalid();
    return {
      name: hookName,
      enabled: raw.enabled,
      reviewId: optionalReviewId(raw.reviewId),
    };
  }
  if (engine !== "agy" && engine !== "codex") throw invalid();
  if (!isDevExtensionBindingName(engine, kind, raw.name)) throw invalid();
  return {
    name: raw.name,
    enabled: raw.enabled,
    reviewId: optionalReviewId(raw.reviewId),
  };
}
function cliExtensionLifecycleInput(
  engine: DesktopAiCliEngineCode,
  kind: "mcp" | "plugin",
  raw: Record<string, unknown>,
): DesktopAiCliExtensionLifecycleInput {
  keys(raw, ["name", "operation", "reviewId"]);
  if (engine !== "agy" && engine !== "codex") throw invalid();
  if (!isDevExtensionBindingName(engine, kind, raw.name)) throw invalid();
  if (raw.operation !== "install" && raw.operation !== "remove") throw invalid();
  return {
    name: raw.name,
    operation: raw.operation,
    reviewId: optionalReviewId(raw.reviewId),
  };
}
function settingsUpdate(value: Record<string, unknown>): never {
  keys(value, ["version", "providers", "models", "cliEngines"]);
  text(value.version, 19);
  if (![value.providers, value.models, value.cliEngines].some(Array.isArray)) throw invalid();
  if (value.providers !== undefined) {
    if (!Array.isArray(value.providers)) throw invalid();
    for (const rawProvider of value.providers) {
      const provider = object(rawProvider);
      if (provider.secretReference !== undefined && provider.secretReference !== null) {
        const reference = text(provider.secretReference, 512);
        if (
          !/^[A-Za-z0-9\u4e00-\u9fff][A-Za-z0-9\u4e00-\u9fff._-]*(?:\/[A-Za-z0-9\u4e00-\u9fff._-]+)*$/u.test(
            reference,
          ) ||
          reference.split("/").some((segment) => !segment || segment === "." || segment === "..")
        )
          throw invalid();
      }
    }
  }
  if (value.models !== undefined) {
    if (!Array.isArray(value.models)) throw invalid();
    for (const rawModel of value.models) {
      const model = object(rawModel);
      if (model.speech !== undefined && model.speech !== null) parseAiSpeechSettings(model.speech);
      if (
        model.embeddingProtocol !== undefined &&
        model.embeddingProtocol !== null &&
        model.embeddingProtocol !== "ark-text" &&
        model.embeddingProtocol !== "ark-multimodal"
      )
        throw invalid();
      if (model.embeddingPricing !== undefined && model.embeddingPricing !== null) {
        const pricing = object(model.embeddingPricing);
        keys(pricing, ["currency", "imagePerMillion", "textPerMillion"]);
        if (!/^[A-Z]{3}$/.test(text(pricing.currency, 3))) throw invalid();
        decimal(pricing.imagePerMillion);
        decimal(pricing.textPerMillion);
      }
      if (
        model.maxOutputTokenParameter !== undefined &&
        model.maxOutputTokenParameter !== null &&
        model.maxOutputTokenParameter !== "max_tokens" &&
        model.maxOutputTokenParameter !== "max_completion_tokens"
      )
        throw invalid();
      tokenPricing(model.tokenPricing);
    }
  }
  if (value.cliEngines !== undefined) {
    if (!Array.isArray(value.cliEngines) || value.cliEngines.length > 8) throw invalid();
    const seen = new Set<string>();
    for (const rawEngine of value.cliEngines) {
      const entry = object(rawEngine);
      keys(entry, ["code", "displayName", "enabled", "executablePath"]);
      const code = cliEngineCode(entry.code);
      if (seen.has(code) || typeof entry.enabled !== "boolean") throw invalid();
      seen.add(code);
      if (entry.displayName !== undefined && entry.displayName !== null) {
        if (typeof entry.displayName !== "string" || entry.displayName.length > 80) throw invalid();
      }
      if (entry.executablePath !== undefined && entry.executablePath !== null) {
        if (
          typeof entry.executablePath !== "string" ||
          entry.executablePath.length > 1024 ||
          /[\0\r\n]/u.test(entry.executablePath)
        )
          throw invalid();
        const trimmed = entry.executablePath.trim();
        if (trimmed && !trimmed.startsWith("/")) throw invalid("CLI 可执行文件路径必须为绝对路径");
      }
    }
  }
  return value as never;
}
function decimal(value: unknown): string {
  const result = text(value, 100);
  if (!/^(?:0|[1-9][0-9]*)(?:\.[0-9]+)?$/.test(result)) throw invalid();
  return result;
}

function tokenPricing(value: unknown): void {
  if (value === null || value === undefined) return;
  const source = object(value);
  keys(source, [
    "currency",
    "inputCacheHitPerMillion",
    "inputCacheMissPerMillion",
    "outputPerMillion",
    "inputTiers",
    "timeOfUse",
  ]);
  if (!/^[A-Z]{3}$/.test(text(source.currency, 3))) throw invalid();
  decimal(source.inputCacheHitPerMillion);
  decimal(source.inputCacheMissPerMillion);
  decimal(source.outputPerMillion);
  if (source.inputTiers !== undefined && source.inputTiers !== null) {
    if (
      !Array.isArray(source.inputTiers) ||
      source.inputTiers.length === 0 ||
      source.inputTiers.length > 32 ||
      (source.timeOfUse !== undefined && source.timeOfUse !== null)
    )
      throw invalid();
    let previous = 0n;
    for (const rawTier of source.inputTiers) {
      const tier = object(rawTier);
      keys(tier, ["maxInputTokens", "prices"]);
      const maximum = text(tier.maxInputTokens, 19);
      if (!/^[1-9][0-9]{0,18}$/.test(maximum)) throw invalid();
      const parsed = BigInt(maximum);
      if (parsed <= previous || parsed > 9_223_372_036_854_775_807n) throw invalid();
      previous = parsed;
      const prices = object(tier.prices);
      keys(prices, ["inputCacheHitPerMillion", "inputCacheMissPerMillion", "outputPerMillion"]);
      decimal(prices.inputCacheHitPerMillion);
      decimal(prices.inputCacheMissPerMillion);
      decimal(prices.outputPerMillion);
    }
  }
  if (source.timeOfUse !== undefined && source.timeOfUse !== null) {
    const timeOfUse = object(source.timeOfUse);
    keys(timeOfUse, ["excludedDates", "periods", "timeZone"]);
    const timeZone = text(timeOfUse.timeZone, 100);
    try {
      new Intl.DateTimeFormat("en", { timeZone }).format();
    } catch {
      throw invalid();
    }
    if (!Array.isArray(timeOfUse.excludedDates) || timeOfUse.excludedDates.length > 3660)
      throw invalid();
    for (const rawDate of timeOfUse.excludedDates) {
      const date = text(rawDate, 10);
      const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(date);
      if (!match) throw invalid();
      try {
        const normalized = new Date(`${date}T00:00:00Z`).toISOString().slice(0, 10);
        if (normalized !== date) throw invalid();
      } catch {
        throw invalid();
      }
    }
    if (
      !Array.isArray(timeOfUse.periods) ||
      timeOfUse.periods.length === 0 ||
      timeOfUse.periods.length > 32
    )
      throw invalid();
    const ids = new Set<string>();
    const intervals: Array<[number, number, number]> = [];
    for (const rawPeriod of timeOfUse.periods) {
      const period = object(rawPeriod);
      keys(period, ["daysOfWeek", "endTime", "id", "name", "prices", "startTime"]);
      const id = text(period.id, 40);
      if (!/^[a-z0-9][a-z0-9-]{0,39}$/.test(id) || ids.has(id)) throw invalid();
      ids.add(id);
      text(period.name, 80);
      if (!Array.isArray(period.daysOfWeek) || period.daysOfWeek.length === 0) throw invalid();
      const days = new Set<number>();
      for (const day of period.daysOfWeek) {
        if (!Number.isInteger(day) || Number(day) < 1 || Number(day) > 7 || days.has(Number(day)))
          throw invalid();
        days.add(Number(day));
      }
      const toMinute = (raw: unknown): number => {
        const match = /^(\d{2}):(\d{2})$/.exec(text(raw, 5));
        if (!match || Number(match[1]) > 23 || Number(match[2]) > 59) throw invalid();
        return Number(match[1]) * 60 + Number(match[2]);
      };
      const start = toMinute(period.startTime),
        end = toMinute(period.endTime);
      if (start === end) throw invalid();
      for (const day of days)
        if (end > start) intervals.push([day, start, end]);
        else {
          intervals.push([day, start, 1440]);
          if (end > 0) intervals.push([day === 7 ? 1 : day + 1, 0, end]);
        }
      const prices = object(period.prices);
      keys(prices, ["inputCacheHitPerMillion", "inputCacheMissPerMillion", "outputPerMillion"]);
      decimal(prices.inputCacheHitPerMillion);
      decimal(prices.inputCacheMissPerMillion);
      decimal(prices.outputPerMillion);
    }
    intervals.sort((a, b) => a[0] - b[0] || a[1] - b[1]);
    for (let index = 1; index < intervals.length; index++) {
      const current = intervals[index]!,
        previous = intervals[index - 1]!;
      if (current[0] === previous[0] && current[1] < previous[2]) throw invalid();
    }
  }
}

export async function dispatchAiAdmin(
  method: DesktopAiAdminMethod,
  raw: unknown,
  handler?: DesktopAiAdmin,
): Promise<unknown> {
  if (!handler)
    throw Object.assign(new Error("AI 管理能力不可用"), { code: "UNAVAILABLE", status: 503 });
  const source = object(raw ?? {});
  switch (method) {
    case "aiAdmin.settings.providerSecretRecords":
      exact(source, []);
      return handler.providerSecretRecords();
    case "aiAdmin.settings.get":
      exact(source, []);
      return handler.settings();
    case "aiAdmin.settings.editAccess":
      exact(source, []);
      return handler.settingsEditAccess();
    case "aiAdmin.settings.update":
      return handler.updateSettings(settingsUpdate(input(source)));
    case "aiAdmin.models.list":
      exact(source, []);
      return handler.models();
    case "aiAdmin.playground.complete":
      return handler.complete(aiRequest(input(source)));
    case "aiAdmin.playground.stream":
      exact(source, ["input", "requestId"]);
      return handler.stream(aiRequest(object(source.input)), id(source.requestId));
    case "aiAdmin.playground.cancelStream":
      exact(source, []);
      return handler.cancelStream();
    case "aiAdmin.playground.embeddings.create":
      return handler.embedding(embeddingRequest(input(source)));
    case "aiAdmin.playground.mediaTests.create":
      return handler.createMediaTest(mediaRequest(input(source)));
    case "aiAdmin.playground.mediaTests.get":
      exact(source, ["id"]);
      return handler.mediaTest(id(source.id));
    case "aiAdmin.playground.mediaTests.content":
      exact(source, ["id", "index"]);
      if (
        !Number.isSafeInteger(source.index) ||
        Number(source.index) < 0 ||
        Number(source.index) > 15
      )
        throw invalid();
      return handler.mediaTestContent(id(source.id), Number(source.index));
    case "aiAdmin.jobs.create":
      return handler.createJob(aiRequest(input(source)));
    case "aiAdmin.jobs.list":
      return handler.jobs(page(source));
    case "aiAdmin.jobs.get":
      exact(source, ["id"]);
      return handler.job(id(source.id));
    case "aiAdmin.jobs.cancel":
      exact(source, ["id"]);
      return handler.cancelJob(id(source.id));
    case "aiAdmin.invocations.list":
      return handler.invocations(invocationPage(source));
    case "aiAdmin.usage.get":
      exact(source, ["from", "model", "scene", "to"]);
      {
        const result = {
          from: source.from === undefined ? undefined : text(source.from),
          model: source.model === undefined ? undefined : text(source.model),
          scene: source.scene === undefined ? undefined : text(source.scene),
          to: source.to === undefined ? undefined : text(source.to),
        };
        validateUtcRange(result);
        return handler.usage(result);
      }
    case "aiAdmin.usage.overview":
      exact(source, []);
      return handler.usageOverview();
    case "aiAdmin.usage.cliQuotasGet":
      exact(source, ["engine", "refresh"]);
      if (source.refresh !== undefined && typeof source.refresh !== "boolean") throw invalid();
      return handler.cliQuotas({
        ...(source.engine === undefined ? {} : { engine: cliEngineCode(source.engine) }),
        ...(source.refresh === undefined ? {} : { refresh: source.refresh }),
      });
    case "aiAdmin.cli.engines":
      exact(source, ["refresh"]);
      if (source.refresh !== undefined && typeof source.refresh !== "boolean") throw invalid();
      return handler.cliEngines(
        source.refresh === undefined ? undefined : { refresh: source.refresh },
      );
    case "aiAdmin.cli.catalog":
      exact(source, ["engine", "refresh"]);
      if (source.refresh !== undefined && typeof source.refresh !== "boolean") throw invalid();
      return handler.discoverCliEngine(
        cliEngineCode(source.engine),
        source.refresh === undefined ? undefined : { refresh: source.refresh },
      );
    case "aiAdmin.cli.extensionsList":
      exact(source, ["engine", "kind"]);
      return handler.cliExtensions(cliEngineCode(source.engine), cliExtensionKind(source.kind));
    case "aiAdmin.cli.changeExtension": {
      exact(source, ["engine", "kind", "input"]);
      const engine = cliEngineCode(source.engine);
      const kind = cliExtensionKind(source.kind);
      return handler.changeCliExtension(
        engine,
        kind,
        cliExtensionChangeInput(engine, kind, object(source.input)),
      );
    }
    case "aiAdmin.cli.extensionLifecycle": {
      exact(source, ["engine", "kind", "input"]);
      const engine = cliEngineCode(source.engine);
      const kind = cliLifecycleKind(source.kind);
      return handler.cliExtensionLifecycle(
        engine,
        kind,
        cliExtensionLifecycleInput(engine, kind, object(source.input)),
      );
    }
  }
}
