export function errorStatus(error: unknown): number | undefined {
  const status = error instanceof Error ? Reflect.get(error, "status") : undefined;
  return typeof status === "number" ? status : undefined;
}

export function errorCode(error: unknown): string | undefined {
  const code = error instanceof Error ? Reflect.get(error, "code") : undefined;
  return typeof code === "string" ? code : undefined;
}

export function errorMessage(error: unknown, fallback = "操作未完成，请稍后重试"): string {
  const message = error instanceof Error && error.message ? error.message : fallback;
  if (errorStatus(error) === 409) return `${message}。授权或范围已变化，请按当前权限重新生成导出`;
  if (errorStatus(error) === 410) return `${message}。导出已过期，请重新生成`;
  return message;
}
