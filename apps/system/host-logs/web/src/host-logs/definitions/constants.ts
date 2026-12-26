import type { LogFilters } from "./types";

export const priorities = {
  all: "全部级别",
  err: "错误",
  warning: "警告",
  info: "信息",
  debug: "调试",
} satisfies Record<LogFilters["priority"], string>;

export const ranges = [
  [15, "近 15 分钟"],
  [60, "近 1 小时"],
  [360, "近 6 小时"],
  [1440, "近 24 小时"],
  [10080, "近 7 天"],
] as const;

export const defaultFilters: LogFilters = {
  unit: "",
  priority: "all",
  sinceMinutes: 60,
  search: "",
};
export const pollInterval = 3000;
