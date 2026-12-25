function invalid(): never {
  throw new Error("宿主机响应格式无效");
}
export function record(value: unknown) {
  if (!value || typeof value !== "object" || Array.isArray(value)) invalid();
  return value as Record<string, unknown>;
}
export function text(value: unknown) {
  return typeof value === "string" ? value : invalid();
}
export function flag(value: unknown) {
  return typeof value === "boolean" ? value : invalid();
}
export function integer(value: unknown) {
  return typeof value === "number" && Number.isSafeInteger(value) ? value : invalid();
}
export function list<T>(value: unknown, parse: (value: unknown) => T): T[] {
  return Array.isArray(value) ? value.map(parse) : invalid();
}
export function choice<T extends string | boolean>(value: unknown, ...options: T[]): T {
  return options.find((item) => value === item) ?? invalid();
}
