import type { DesktopAiSpeechSettings } from "@desktop/contracts";

/** Validate both settings submissions and server responses without coercing exact prices. */
export function parseAiSpeechSettings(input: unknown): DesktopAiSpeechSettings {
  function invalid(): never {
    throw Object.assign(new Error("语音音色或字符报价格式无效"), {
      code: "INVALID_REQUEST",
      status: 400,
    });
  }
  function object(value: unknown, keys: readonly string[]): Record<string, unknown> {
    if (!value || typeof value !== "object" || Array.isArray(value)) return invalid();
    const result = value as Record<string, unknown>;
    if (Object.keys(result).some((key) => !keys.includes(key))) return invalid();
    return result;
  }
  const source = object(input, ["voices", "pricing", "clearPricing"]);
  if (source.clearPricing !== undefined && typeof source.clearPricing !== "boolean")
    return invalid();
  const clear = source.clearPricing === true ? { clearPricing: true } : {};
  if (!Array.isArray(source.voices) || source.voices.length < 1 || source.voices.length > 64)
    return invalid();
  const voices = source.voices.map((entry) => {
    const voice = object(entry, ["id", "name"]);
    if (
      typeof voice.id !== "string" ||
      !/^[A-Za-z0-9_-]{1,120}$/.test(voice.id) ||
      typeof voice.name !== "string" ||
      !voice.name.trim() ||
      voice.name.length > 100
    )
      return invalid();
    return { id: voice.id, name: voice.name };
  });
  if (new Set(voices.map((voice) => voice.id)).size !== voices.length) return invalid();
  if (source.pricing === undefined) return { voices, ...clear };
  if (source.pricing === null) return { voices, pricing: null, ...clear };
  if (source.clearPricing === true) return invalid();
  const pricing = object(source.pricing, ["currency", "perThousandCharacters"]);
  if (
    (pricing.currency !== "CNY" && pricing.currency !== "USD") ||
    typeof pricing.perThousandCharacters !== "string" ||
    !/^[0-9]{1,10}(\.[0-9]{1,12})?$/.test(pricing.perThousandCharacters)
  )
    return invalid();
  return {
    voices,
    pricing: { currency: pricing.currency, perThousandCharacters: pricing.perThousandCharacters },
  };
}
