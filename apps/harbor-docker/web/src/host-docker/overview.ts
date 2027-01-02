import { t } from "./i18n";
import type {
  DesktopHostDockerContainerItem,
  DesktopHostDockerOverview,
} from "@mistyberry/desktop-sdk";

type StorageUsage = Pick<
  DesktopHostDockerOverview,
  "imagesSizeBytes" | "volumesSizeBytes" | "containersSizeBytes" | "buildCacheSizeBytes"
>;

export function summarizeStorage(host: StorageUsage | undefined) {
  const items = [
    { label: t("映像"), value: host?.imagesSizeBytes, color: "--accent" },
    { label: t("数据卷"), value: host?.volumesSizeBytes, color: "--hd-volume" },
    { label: t("容器"), value: host?.containersSizeBytes, color: "--hd-container" },
    { label: t("构建缓存"), value: host?.buildCacheSizeBytes, color: "--hd-neutral" },
  ];
  let bytes = 0;
  let reported = 0;
  for (const { value } of items) {
    if (value == null || !Number.isFinite(value) || value < 0) continue;
    bytes += value;
    reported++;
  }
  return {
    items,
    bytes: reported ? bytes : null,
    partial: reported > 0 && reported < items.length,
  };
}

export function containerUsage(items?: DesktopHostDockerContainerItem[]) {
  const running = items?.filter((item) => item.state === "running");
  function sum(field: "cpuPercent" | "memoryUsageBytes") {
    if (!running) return null;
    let total = 0;
    for (const item of running) {
      const value = item[field];
      if (value == null || value < 0 || !Number.isFinite(value)) return null;
      total += value;
    }
    return total;
  }
  return { cpu: sum("cpuPercent"), memory: sum("memoryUsageBytes") };
}
