export function validateDisplayName(value: string): string {
  const normalized = value.trim();
  if (!normalized) return "请输入显示名称";
  if (normalized.length > 100) return "显示名称不能超过 100 个字符";
  return "";
}

export function profileError(reason: unknown): string {
  return reason instanceof Error ? reason.message : "操作失败，请重试";
}
