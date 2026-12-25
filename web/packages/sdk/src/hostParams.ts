export function invalid(): never {
  throw Object.assign(new Error("宿主机请求参数无效"), { code: "INVALID_ARGUMENT", status: 400 });
}
export function requireHost<T>(service: T | undefined): asserts service is T {
  if (!service)
    throw Object.assign(new Error("模块未声明宿主机能力"), { code: "FORBIDDEN", status: 403 });
}
export function fields(value: unknown, ...allowed: string[]) {
  if (
    !value ||
    typeof value !== "object" ||
    Array.isArray(value) ||
    Object.keys(value).some((key) => !allowed.includes(key))
  )
    invalid();
  return value as Record<string, unknown>;
}
export function positive(value: unknown, max = 2147483647) {
  if (typeof value !== "number" || !Number.isSafeInteger(value) || value < 1 || value > max)
    invalid();
  return value;
}
export function text(value: unknown, pattern = /^[^\0\r\n]+$/) {
  if (typeof value !== "string" || !value.trim() || !pattern.test(value)) invalid();
  return value;
}
export function optionalFlag(value: unknown) {
  if (value !== undefined && typeof value !== "boolean") invalid();
  return value;
}
export function strings(value: unknown) {
  if (!Array.isArray(value)) invalid();
  return value.map((entry) => text(entry));
}
