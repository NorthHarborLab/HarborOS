import JSONbig from "json-bigint";
import { t } from "../i18n";
import type { SecretData } from "./types";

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
  if (hasUnsafeNumber(result, lossless)) throw new Error(t("data.unsafeNumber"));
  if (!result || typeof result !== "object" || Array.isArray(result))
    throw new Error(t("data.objectRootRequired"));
  return result as SecretData;
}
