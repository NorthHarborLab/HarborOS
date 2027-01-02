import type { DesktopLocalFileMediaTicket } from "@mistyberry/desktop-sdk";
import type { FilePreviewKind, FileVisualInfo } from "./fileIcons";

export type MediaPreviewKind = DesktopLocalFileMediaTicket["mediaKind"];
export type LocalFileMediaTicketLike = DesktopLocalFileMediaTicket;

export const IMAGE_ZOOM_MIN = 25;
export const IMAGE_ZOOM_MAX = 400;
export const IMAGE_ZOOM_STEP = 25;

export function isMediaPreviewKind(kind: FilePreviewKind): kind is MediaPreviewKind {
  return kind === "image" || kind === "audio" || kind === "video";
}

export function isPureMediaVisual(visual: FileVisualInfo, isSvg: boolean): boolean {
  return isMediaPreviewKind(visual.previewKind) && !isSvg;
}

export function clampImageZoom(percent: number): number {
  if (!Number.isFinite(percent)) return 100;
  return Math.min(IMAGE_ZOOM_MAX, Math.max(IMAGE_ZOOM_MIN, Math.round(percent)));
}

export function stepImageZoom(currentPercent: number, direction: "in" | "out"): number {
  const delta = direction === "in" ? IMAGE_ZOOM_STEP : -IMAGE_ZOOM_STEP;
  return clampImageZoom(currentPercent + delta);
}

export function formatMediaDuration(seconds: number | null | undefined): string {
  if (seconds === null || seconds === undefined || !Number.isFinite(seconds) || seconds < 0) {
    return "—";
  }
  const totalSeconds = Math.floor(seconds);
  const hours = Math.floor(totalSeconds / 3600);
  const minutes = Math.floor((totalSeconds % 3600) / 60);
  const secs = totalSeconds % 60;
  const mm = String(minutes).padStart(2, "0");
  const ss = String(secs).padStart(2, "0");
  return hours > 0 ? `${hours}:${mm}:${ss}` : `${mm}:${ss}`;
}

export function formatImageResolution(
  width: number | null | undefined,
  height: number | null | undefined,
): string {
  if (!width || !height || width <= 0 || height <= 0) return "";
  return `${Math.round(width)} × ${Math.round(height)} px`;
}

export function formatPreviewModalTitle(options: {
  entryName?: string;
  editing: boolean;
  mediaKind?: MediaPreviewKind | null;
}): string {
  if (!options.entryName) return "文件预览";
  if (options.editing) return `在线编辑 — ${options.entryName}`;
  if (options.mediaKind === "image") return `图片预览 — ${options.entryName}`;
  if (options.mediaKind === "audio") return `音频预览 — ${options.entryName}`;
  if (options.mediaKind === "video") return `视频预览 — ${options.entryName}`;
  return `文件预览 — ${options.entryName}`;
}

export function describeMediaPlaybackError(mediaKind: MediaPreviewKind, code?: number): string {
  // HTMLMediaElement error codes: 1=ABORTED, 2=NETWORK, 3=DECODE, 4=SRC_NOT_SUPPORTED
  if (mediaKind === "image") {
    return "图片加载失败，文件可能已损坏、票据已过期或当前浏览器不支持该图片编码。";
  }
  const noun = mediaKind === "audio" ? "音频" : "视频";
  if (code === 2) {
    return `${noun}流网络连接中断或短期访问票据已过期，请点击重试重新获取流式连接。`;
  }
  if (code === 3) {
    return `${noun}解码失败，文件数据可能不完整或编码参数受浏览器硬件解码器限制。`;
  }
  if (code === 4) {
    return `当前浏览器暂不支持在线解码该${noun}容器或编码格式。`;
  }
  return `无法播放该${noun}文件，请重试或检查浏览器编码支持。`;
}
