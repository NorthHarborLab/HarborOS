import type { DesktopOpenParams, StorageBatchOperation } from "@mistyberry/desktop-sdk";
import type { JsonValue } from "./types";

export function parseJson(text: string): JsonValue {
  const value: JsonValue = JSON.parse(text);
  return value;
}
export function parseOpenParams(text: string): DesktopOpenParams {
  const value = parseJson(text);
  if (!value || typeof value !== "object" || Array.isArray(value))
    throw new Error("窗口参数必须是 JSON 对象");
  const result: DesktopOpenParams = {};
  for (const [key, item] of Object.entries(value)) {
    if (item !== null && typeof item === "object")
      throw new Error("窗口参数仅支持字符串、数字、布尔值或 null");
    result[key] = item;
  }
  return result;
}
export function optionalInteger(text: string, name: string): number | undefined {
  if (!text.trim()) return undefined;
  const value = Number(text);
  if (!Number.isSafeInteger(value) || value < 0) throw new Error(`${name}必须为非负整数`);
  return value;
}
export function revision(text: string): number | null | undefined {
  return text.trim() === "null" ? null : optionalInteger(text, "版本");
}
export function parseBatch(text: string): StorageBatchOperation[] {
  const value = parseJson(text);
  if (!Array.isArray(value) || !value.length) throw new Error("批量操作必须是非空 JSON 数组");
  return value.map((item) => {
    if (!item || typeof item !== "object" || Array.isArray(item) || typeof item.key !== "string")
      throw new Error("每项必须包含字符串 key");
    const expectedRevision = item.expectedRevision;
    if (
      expectedRevision !== undefined &&
      expectedRevision !== null &&
      (typeof expectedRevision !== "number" ||
        !Number.isSafeInteger(expectedRevision) ||
        expectedRevision < 0)
    )
      throw new Error("expectedRevision 必须为非负整数或 null");
    if (item.type === "remove") return { type: "remove", key: item.key, expectedRevision };
    if (item.type !== "set" || !("value" in item))
      throw new Error("操作类型必须是 set 或 remove，set 必须提供 value");
    const ttlMs = item.ttlMs;
    if (
      ttlMs !== undefined &&
      ttlMs !== null &&
      (typeof ttlMs !== "number" || !Number.isSafeInteger(ttlMs) || ttlMs < 0)
    )
      throw new Error("ttlMs 必须为非负整数或 null");
    return { type: "set", key: item.key, value: item.value, expectedRevision, ttlMs };
  });
}
export function describe(value: unknown): string {
  if (value instanceof Error) {
    const code = "code" in value ? String(value.code) : "ERROR";
    return `${code}: ${value.message}`;
  }
  if (value === undefined) return "操作完成";
  return JSON.stringify(value, null, 2) ?? String(value);
}
