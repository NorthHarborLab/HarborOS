import type {
  MonitorViewKey,
  NicePriorityPreset,
  ProcessStateFilter,
  RefreshRateTier,
  StartupStateFilter,
} from "./types";

export const TELEMETRY_HISTORY_CAPACITY = 60;

export const DEFAULT_PROCESS_LIMIT = 300;

export const MONITOR_NAV_ITEMS: ReadonlyArray<{
  key: MonitorViewKey;
  label: string;
  shortLabel: string;
  description: string;
}> = [
  {
    key: "processes",
    label: "进程",
    shortLabel: "进程",
    description: "宿主机实时进程列表、资源热力、详情抽屉与信号/优先级控制",
  },
  {
    key: "performance",
    label: "性能",
    shortLabel: "性能",
    description: "CPU、内存、GPU、温度、磁盘和网卡实时指标",
  },
  {
    key: "users",
    label: "用户",
    shortLabel: "用户",
    description: "按 Linux 系统用户聚合活跃进程数、总线程数、CPU 与内存占比",
  },
  {
    key: "startup",
    label: "启动应用",
    shortLabel: "启动",
    description: "宿主机 systemd 服务开机自启状态查看与启用/禁用切换",
  },
];

export const REFRESH_RATE_OPTIONS: readonly RefreshRateTier[] = [1000, 2000, 5000];

export const PROCESS_STATE_FILTERS: ReadonlyArray<{
  key: ProcessStateFilter;
  label: string;
  backendQueryValue: string | undefined;
}> = [
  { key: "all", label: "全部进程", backendQueryValue: undefined },
  { key: "running", label: "运行中", backendQueryValue: "running" },
  { key: "sleeping", label: "睡眠", backendQueryValue: "sleeping" },
  { key: "zombie", label: "僵尸", backendQueryValue: "zombie" },
];

export const STARTUP_STATE_FILTERS: ReadonlyArray<{
  key: StartupStateFilter;
  label: string;
}> = [
  { key: "all", label: "全部自启项" },
  { key: "enabled", label: "已启用" },
  { key: "disabled", label: "已禁用" },
  { key: "running", label: "当前运行中" },
];

export const NICE_PRIORITY_PRESETS: ReadonlyArray<NicePriorityPreset> = [
  {
    key: "high",
    label: "高 (-10)",
    nice: -10,
    description: "高调度权重，适合关键实时服务（调高需 Sudo）",
  },
  {
    key: "above-normal",
    label: "高于标准 (-5)",
    nice: -5,
    description: "略高于普通进程的时间片优先级（调高需 Sudo）",
  },
  {
    key: "normal",
    label: "标准 (0)",
    nice: 0,
    description: "Linux 默认 CFS 公平调度优先级",
  },
  {
    key: "below-normal",
    label: "低于标准 (5)",
    nice: 5,
    description: "适度让出 CPU 周期，适合常规后台作业",
  },
  {
    key: "low",
    label: "低 (15)",
    nice: 15,
    description: "低优先级批处理任务，避免抢占前台服务",
  },
];
