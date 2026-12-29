import { t } from "../i18n";
import type {
  MonitorViewKey,
  NicePriorityPreset,
  ProcessStateFilter,
  RefreshRateTier,
  StartupStateFilter,
} from "./types";

export const TELEMETRY_HISTORY_CAPACITY = 60;

export const DEFAULT_PROCESS_LIMIT = 300;

export interface MonitorNavItemDef {
  readonly key: MonitorViewKey;
  readonly icon: string;
  readonly label: string;
  readonly shortLabel: string;
  readonly description: string;
}

export function getMonitorNavItems(): readonly MonitorNavItemDef[] {
  return [
    {
      key: "processes",
      icon: "lucide:list",
      label: t("navProcesses"),
      shortLabel: t("navProcesses"),
      description: t("navProcessesDesc"),
    },
    {
      key: "performance",
      icon: "lucide:activity",
      label: t("navPerformance"),
      shortLabel: t("navPerformance"),
      description: t("navPerformanceDesc"),
    },
    {
      key: "users",
      icon: "lucide:users",
      label: t("navUsers"),
      shortLabel: t("navUsers"),
      description: t("navUsersDesc"),
    },
    {
      key: "startup",
      icon: "lucide:rocket",
      label: t("navStartup"),
      shortLabel: t("navStartupShort"),
      description: t("navStartupDesc"),
    },
  ];
}

export const MONITOR_NAV_ITEMS: readonly MonitorNavItemDef[] = getMonitorNavItems();

export const REFRESH_RATE_OPTIONS: readonly RefreshRateTier[] = [1000, 2000, 5000];

export function getProcessStateFilters(): ReadonlyArray<{
  key: ProcessStateFilter;
  label: string;
  backendQueryValue: string | undefined;
}> {
  return [
    { key: "all", label: t("filterAllProcesses"), backendQueryValue: undefined },
    { key: "running", label: t("filterRunning"), backendQueryValue: "running" },
    { key: "sleeping", label: t("filterSleeping"), backendQueryValue: "sleeping" },
    { key: "zombie", label: t("filterZombie"), backendQueryValue: "zombie" },
  ];
}

export const PROCESS_STATE_FILTERS = getProcessStateFilters();

export function getStartupStateFilters(): ReadonlyArray<{
  key: StartupStateFilter;
  label: string;
}> {
  return [
    { key: "all", label: t("startupFilterAll") },
    { key: "enabled", label: t("startupFilterEnabled") },
    { key: "disabled", label: t("startupFilterDisabled") },
    { key: "running", label: t("startupFilterRunning") },
  ];
}

export const STARTUP_STATE_FILTERS = getStartupStateFilters();

export function getNicePriorityPresets(): ReadonlyArray<NicePriorityPreset> {
  return [
    {
      key: "high",
      label: t("niceHigh", { nice: -10 }),
      nice: -10,
      description: t("presetHighDesc"),
    },
    {
      key: "above-normal",
      label: t("presetAboveNormal"),
      nice: -5,
      description: t("presetAboveDesc"),
    },
    {
      key: "normal",
      label: t("niceNormal"),
      nice: 0,
      description: t("presetNormalDesc"),
    },
    {
      key: "below-normal",
      label: t("presetBelowNormal"),
      nice: 5,
      description: t("presetBelowDesc"),
    },
    {
      key: "low",
      label: t("presetLow"),
      nice: 15,
      description: t("presetLowDesc"),
    },
  ];
}

export const NICE_PRIORITY_PRESETS: ReadonlyArray<NicePriorityPreset> = getNicePriorityPresets();
