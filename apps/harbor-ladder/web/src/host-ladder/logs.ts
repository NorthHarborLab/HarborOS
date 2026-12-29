import type { NodeLocation } from "./locations";

export const logLevels = ["debug", "info", "warning", "error"] as const;
export type LogLevel = (typeof logLevels)[number];
export interface LogEntry {
  id: number;
  timeMs: number;
  level: LogLevel;
  message: string;
}
export interface LogBatch {
  stream: string;
  cursor: number;
  missed: number;
  more: boolean;
  connected: boolean;
  entries: LogEntry[];
}

export function describeLog(
  message: string,
  label: (id: string) => string,
  location?: (id: string) => NodeLocation,
) {
  const display = message.replace(/\b[0-9a-f]{32}\b/gi, (id) => {
    const name = label(id);
    const region = location?.(id);
    return region?.code && name !== id ? [name, region.flag, region.country].join(" ") : name;
  });
  const match = /^\[(TCP|UDP)\]\s+(.+?)\s+--?>\s+(\S+)(.*)$/.exec(display);
  if (!match) return { display };
  const [, protocol, source, target, detail] = match;
  return { display, protocol, source, target, detail: detail?.trim() };
}
