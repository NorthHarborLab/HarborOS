const invalidResponse = () => new Error("密钥目录响应格式错误");
const secretRecordPathPattern =
  /^[A-Za-z0-9\u4e00-\u9fff][A-Za-z0-9\u4e00-\u9fff._-]*(?:\/[A-Za-z0-9\u4e00-\u9fff._-]+)*$/u;

export function parseSecretRecordPath(value: unknown): string {
  if (
    typeof value !== "string" ||
    value.length > 512 ||
    !secretRecordPathPattern.test(value) ||
    value.split("/").some((segment) => !segment || segment === "." || segment === "..")
  )
    throw invalidResponse();
  return value;
}

export function parseSecretRecordPaths(value: unknown): string[] {
  if (!Array.isArray(value) || value.length > 100000) throw invalidResponse();
  return [...new Set(value.map(parseSecretRecordPath))];
}
