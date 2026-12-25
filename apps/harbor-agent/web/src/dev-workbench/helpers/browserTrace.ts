import type { DesktopDevBrowserReport } from "@harbor/desktop-sdk";
import { stepLabels } from "./browserPreview";

type BrowserTrace = NonNullable<DesktopDevBrowserReport["trace"]>;

export const timingLabels = {
  authorize: "验证票据",
  driver: "启动驱动",
  launch: "启动浏览器",
  context: "准备页面",
  navigate: "打开页面",
  interactive: "实时交互与等待",
  capture: "完成页面检查与截图",
  cleanup: "关闭上下文",
  ...stepLabels,
} satisfies Record<BrowserTrace[number]["name"], string>;

export function previewDuration(micros: number) {
  return micros >= 1_000_000
    ? (micros / 1_000_000).toFixed(2) + " 秒"
    : (micros / 1000).toFixed(2) + " 毫秒";
}

export function encodePreviewTrace(trace: BrowserTrace) {
  let ts = 0;
  const traceEvents = trace.map(({ name, micros }) => {
    if (
      !Object.hasOwn(timingLabels, name) ||
      !Number.isSafeInteger(micros) ||
      micros < 0 ||
      ts + micros > 210_000_000
    )
      throw new Error("浏览器计时无效");
    const entry = { name, cat: "harbor.preview", ph: "X", pid: 1, tid: 1, ts, dur: micros };
    ts += micros;
    return entry;
  });
  return new TextEncoder().encode(JSON.stringify({ traceEvents }));
}
