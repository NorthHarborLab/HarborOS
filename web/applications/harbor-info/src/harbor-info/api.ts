export function errorStatus(error: unknown): number | undefined {
  const status = error instanceof Error ? Reflect.get(error, "status") : undefined;
  return typeof status === "number" ? status : undefined;
}

export function errorMessage(error: unknown, fallback = "操作未完成，请稍后重试"): string {
  return error instanceof Error && error.message ? error.message : fallback;
}
