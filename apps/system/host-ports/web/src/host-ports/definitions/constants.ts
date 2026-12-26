import type {
  AutoRefreshIntervalSec,
  DesktopHostPortExposureFilter,
  DesktopHostPortProtocolFilter,
  ViewportPresetOption,
} from "./types";

export const PROTOCOL_FILTER_OPTIONS: ReadonlyArray<{
  key: DesktopHostPortProtocolFilter;
  label: string;
}> = [
  { key: "all", label: "全部" },
  { key: "tcp", label: "TCP" },
  { key: "udp", label: "UDP" },
];

export const EXPOSURE_FILTER_OPTIONS: ReadonlyArray<{
  key: DesktopHostPortExposureFilter;
  label: string;
}> = [
  { key: "all", label: "全部" },
  { key: "loopback", label: "仅本机回环" },
  { key: "private", label: "局域网·专网" },
  { key: "public", label: "全网卡公网" },
];

export const VIEWPORT_PRESET_OPTIONS: ReadonlyArray<ViewportPresetOption> = [
  { key: "responsive", label: "自适应 100%", shortLabel: "100%", widthPx: null },
  { key: "desktop", label: "桌面 1280px", shortLabel: "1280px", widthPx: 1280 },
  { key: "tablet", label: "平板 768px", shortLabel: "768px", widthPx: 768 },
  { key: "mobile", label: "手机 390px", shortLabel: "390px", widthPx: 390 },
];

export const AUTO_REFRESH_OPTIONS: ReadonlyArray<{
  value: AutoRefreshIntervalSec;
  label: string;
}> = [
  { value: 0, label: "手动" },
  { value: 5, label: "5s" },
  { value: 15, label: "15s" },
];
