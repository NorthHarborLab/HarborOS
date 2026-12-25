/** Codex 的 windowDurationMins 通过 .NET TimeSpan 传输，其他引擎保留自己的窗口名称。 */
export function quotaWindowName(name: string, codex: boolean): string {
  if (!codex) return name;
  if (name === "primary") return "主要额度";
  if (name === "secondary") return "次要额度";
  const parts = /^(?:(\d+)\.)?([01]\d|2[0-3]):([0-5]\d):00$/u.exec(name);
  if (!parts) return name;
  return (
    [Number(parts[1] ?? 0), Number(parts[2]), Number(parts[3])]
      .map((value, index) => (value ? value + " " + ["天", "小时", "分钟"][index] : ""))
      .filter(Boolean)
      .join(" ") || name
  );
}
