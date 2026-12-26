import type { SecretData } from "./types";
import JSONbig from "json-bigint";

const losslessJson = JSONbig({ strict: true, storeAsString: true });

function hasUnsafeNumber(value: unknown, lossless: unknown): boolean {
  if (typeof value === "number") return typeof lossless === "string" && String(value) !== lossless;
  if (Array.isArray(value))
    return value.some((entry, index) => hasUnsafeNumber(entry, (lossless as unknown[])[index]));
  if (value && typeof value === "object")
    return Object.entries(value).some(([key, entry]) =>
      hasUnsafeNumber(entry, (lossless as Record<string, unknown>)[key]),
    );
  return false;
}

export function parseSecretData(value: string): SecretData {
  const result: unknown = JSON.parse(value);
  const lossless: unknown = losslessJson.parse(value);
  if (hasUnsafeNumber(result, lossless))
    throw new Error("JSON 包含无法精确保留的数字，请改用字符串表示");
  if (!result || typeof result !== "object" || Array.isArray(result))
    throw new Error("密钥数据必须是 JSON 对象");
  return result as SecretData;
}
