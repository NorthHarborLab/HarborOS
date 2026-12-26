const labels: Record<string, string> = {
  cancelled: "已取消",
  failed: "失败",
  pending: "排队中",
  processing: "执行中",
  succeeded: "已完成",
};

export function executionStatus(value: unknown): string {
  if (typeof value !== "string" || !value) return "—";
  return labels[value] ?? value;
}
