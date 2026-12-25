/** 将字节数格式化为二进制单位字符串（B / KiB / MiB / GiB / TiB / PiB）。 */
export function formatBytes(
  bytes: number | null | undefined,
  options?: { decimals?: number; fallback?: string },
): string {
  const fallback = options?.fallback ?? "—";
  if (bytes === null || bytes === undefined || !Number.isFinite(bytes) || bytes < 0) {
    return fallback;
  }
  if (bytes < 1024) {
    return `${Math.trunc(bytes)} B`;
  }
  const units = ["KiB", "MiB", "GiB", "TiB", "PiB"] as const;
  let value = bytes / 1024;
  let unitIndex = 0;
  while (value >= 1024 && unitIndex < units.length - 1) {
    value /= 1024;
    unitIndex += 1;
  }
  const digits =
    options?.decimals !== undefined ? options.decimals : value >= 100 ? 0 : value >= 10 ? 1 : 2;
  return `${Number(value.toFixed(digits))} ${units[unitIndex] ?? "PiB"}`;
}

/** 将剩余秒数格式化为 `MM:SS` 倒计时（适合 Sudo 提权、回滚确认与挑战超时）。 */
export function formatCountdownMmSs(totalSeconds: number | null | undefined): string {
  if (totalSeconds === null || totalSeconds === undefined || !Number.isFinite(totalSeconds)) {
    return "00:00";
  }
  const safe = Math.max(0, Math.trunc(totalSeconds));
  const minutes = Math.floor(safe / 60);
  const seconds = safe % 60;
  return `${String(minutes).padStart(2, "0")}:${String(seconds).padStart(2, "0")}`;
}

/** 将秒数格式化为可读的中文时长文本（如 `45 秒`、`15 分钟`、`6 小时`、`1 天`）。 */
export function formatDurationSeconds(seconds: number | null | undefined, fallback = "—"): string {
  if (seconds === null || seconds === undefined || !Number.isFinite(seconds) || seconds < 0) {
    return fallback;
  }
  const safe = Math.trunc(seconds);
  if (safe === 0) return "0 秒";
  if (safe % 86400 === 0) return `${safe / 86400} 天`;
  if (safe % 3600 === 0) return `${safe / 3600} 小时`;
  if (safe % 60 === 0) return `${safe / 60} 分钟`;
  return `${safe} 秒`;
}
