import { normalizeSession } from "./api";
import type {
  BrowserImeStreamMessage,
  BrowserKeyEventKind,
  BrowserKeyStreamMessage,
  BrowserMouseButton,
  BrowserMouseEventKind,
  BrowserMouseStreamMessage,
  BrowserStreamServerMessage,
  BrowserViewportStreamMessage,
} from "./types";

export interface ViewportContainRect {
  offsetX: number;
  offsetY: number;
  drawWidth: number;
  drawHeight: number;
  scaleX: number;
  scaleY: number;
}

export interface BoundingBoxLike {
  left: number;
  top: number;
  width: number;
  height: number;
}

export interface MappedRemotePoint {
  x: number;
  y: number;
  inside: boolean;
}

export function computeViewportContainRect(
  containerWidth: number,
  containerHeight: number,
  remoteWidth: number,
  remoteHeight: number,
): ViewportContainRect {
  const safeRemoteW = remoteWidth > 0 && Number.isFinite(remoteWidth) ? remoteWidth : 1280;
  const safeRemoteH = remoteHeight > 0 && Number.isFinite(remoteHeight) ? remoteHeight : 720;
  const safeContainerW =
    containerWidth > 0 && Number.isFinite(containerWidth) ? containerWidth : safeRemoteW;
  const safeContainerH =
    containerHeight > 0 && Number.isFinite(containerHeight) ? containerHeight : safeRemoteH;

  const containerRatio = safeContainerW / safeContainerH;
  const remoteRatio = safeRemoteW / safeRemoteH;

  let drawWidth = safeContainerW;
  let drawHeight = safeContainerH;
  if (containerRatio > remoteRatio) {
    drawHeight = safeContainerH;
    drawWidth = drawHeight * remoteRatio;
  } else {
    drawWidth = safeContainerW;
    drawHeight = drawWidth / remoteRatio;
  }

  const offsetX = (safeContainerW - drawWidth) / 2;
  const offsetY = (safeContainerH - drawHeight) / 2;

  return {
    offsetX,
    offsetY,
    drawWidth,
    drawHeight,
    scaleX: safeRemoteW / Math.max(1, drawWidth),
    scaleY: safeRemoteH / Math.max(1, drawHeight),
  };
}

export function mapClientPointToRemoteViewport(
  clientX: number,
  clientY: number,
  canvasRect: BoundingBoxLike,
  remoteWidth: number,
  remoteHeight: number,
): MappedRemotePoint {
  const safeRemoteW = Math.max(1, Math.round(remoteWidth || 1280));
  const safeRemoteH = Math.max(1, Math.round(remoteHeight || 720));
  const contain = computeViewportContainRect(
    canvasRect.width,
    canvasRect.height,
    safeRemoteW,
    safeRemoteH,
  );

  const localX = clientX - canvasRect.left - contain.offsetX;
  const localY = clientY - canvasRect.top - contain.offsetY;
  const inside =
    localX >= 0 && localX <= contain.drawWidth && localY >= 0 && localY <= contain.drawHeight;

  const rawRemoteX = (localX / Math.max(1, contain.drawWidth)) * safeRemoteW;
  const rawRemoteY = (localY / Math.max(1, contain.drawHeight)) * safeRemoteH;

  const clampedX = Math.min(safeRemoteW - 1, Math.max(0, Math.round(rawRemoteX)));
  const clampedY = Math.min(safeRemoteH - 1, Math.max(0, Math.round(rawRemoteY)));

  return {
    x: clampedX,
    y: clampedY,
    inside,
  };
}

export function mapRemotePointToCanvasOverlay(
  remoteX: number,
  remoteY: number,
  canvasWidth: number,
  canvasHeight: number,
  remoteWidth: number,
  remoteHeight: number,
): { leftPx: number; topPx: number } {
  const safeRemoteW = Math.max(1, remoteWidth || 1280);
  const safeRemoteH = Math.max(1, remoteHeight || 720);
  const contain = computeViewportContainRect(canvasWidth, canvasHeight, safeRemoteW, safeRemoteH);
  const ratioX = Math.min(1, Math.max(0, remoteX / safeRemoteW));
  const ratioY = Math.min(1, Math.max(0, remoteY / safeRemoteH));
  return {
    leftPx: Math.round(contain.offsetX + ratioX * contain.drawWidth),
    topPx: Math.round(contain.offsetY + ratioY * contain.drawHeight),
  };
}

export interface ModifierKeysLike {
  altKey?: boolean;
  ctrlKey?: boolean;
  metaKey?: boolean;
  shiftKey?: boolean;
}

/** Encodes modifier flags using standard CDP Input bitmask (Alt=1, Ctrl=2, Meta=4, Shift=8). */
export function encodeCdpModifiers(event: ModifierKeysLike): number {
  return (
    (event.altKey ? 1 : 0) |
    (event.ctrlKey ? 2 : 0) |
    (event.metaKey ? 4 : 0) |
    (event.shiftKey ? 8 : 0)
  );
}

export function mapMouseButton(domButton: number): BrowserMouseButton {
  switch (domButton) {
    case 0:
      return "left";
    case 1:
      return "middle";
    case 2:
      return "right";
    default:
      return "none";
  }
}

export function buildMouseStreamMessage(
  eventType: BrowserMouseEventKind,
  point: { x: number; y: number },
  options: {
    button?: BrowserMouseButton;
    clickCount?: number;
    deltaX?: number;
    deltaY?: number;
    modifiers?: number;
  } = {},
): BrowserMouseStreamMessage {
  return {
    type: "mouse",
    eventType,
    x: Math.max(0, Math.round(point.x)),
    y: Math.max(0, Math.round(point.y)),
    button: options.button ?? "none",
    clickCount:
      options.clickCount ?? (eventType === "mousePressed" || eventType === "mouseReleased" ? 1 : 0),
    deltaX: options.deltaX ?? 0,
    deltaY: options.deltaY ?? 0,
    modifiers: options.modifiers ?? 0,
  };
}

export interface KeyEventLike extends ModifierKeysLike {
  key: string;
  code: string;
  keyCode?: number;
  isComposing?: boolean;
}

const KEY_TO_VK: Record<string, number> = {
  Backspace: 8,
  Tab: 9,
  Enter: 13,
  Shift: 16,
  Control: 17,
  Alt: 18,
  Escape: 27,
  " ": 32,
  PageUp: 33,
  PageDown: 34,
  End: 35,
  Home: 36,
  ArrowLeft: 37,
  ArrowUp: 38,
  ArrowRight: 39,
  ArrowDown: 40,
  Delete: 46,
};

function resolveVirtualKeyCode(event: KeyEventLike): number {
  if (typeof event.keyCode === "number" && event.keyCode > 0 && event.keyCode !== 229) {
    return event.keyCode;
  }
  const mapped = KEY_TO_VK[event.key];
  if (mapped !== undefined) {
    return mapped;
  }
  if (event.key.length === 1) {
    return event.key.toUpperCase().charCodeAt(0);
  }
  return 0;
}

export function buildKeyStreamMessage(
  eventType: BrowserKeyEventKind,
  event: KeyEventLike,
  imeComposing: boolean,
): BrowserKeyStreamMessage | null {
  if (imeComposing || event.isComposing || event.key === "Process" || event.keyCode === 229) {
    return null;
  }
  const modifiers = encodeCdpModifiers(event);
  const vk = resolveVirtualKeyCode(event);
  const hasCommandMod = Boolean(event.ctrlKey || event.metaKey || event.altKey);
  const printableText =
    eventType === "keyDown" && !hasCommandMod
      ? event.key === "Enter"
        ? "\r"
        : event.key.length === 1
          ? event.key
          : undefined
      : undefined;

  return {
    type: "key",
    eventType,
    key: event.key,
    code: event.code,
    ...(printableText !== undefined ? { text: printableText } : {}),
    keyCode: vk,
    modifiers,
  };
}

export function buildImeStreamMessage(text: string): BrowserImeStreamMessage | null {
  if (!text) {
    return null;
  }
  return {
    type: "ime",
    text,
  };
}

export function buildViewportStreamMessage(
  width: number,
  height: number,
  desktop = false,
): BrowserViewportStreamMessage {
  width = Number.isFinite(width) && width > 0 ? width : 320;
  height = Number.isFinite(height) && height > 0 ? height : 240;
  // Keep the visible area's aspect ratio when a limit requires scaling both axes.
  const [minW, minH, maxW, maxH] = desktop
    ? ([640, 480, 2560, 1440] as const)
    : ([320, 240, 3840, 2160] as const);
  const scale = Math.min(maxW / width, maxH / height, Math.max(1, minW / width, minH / height));
  const step = desktop ? 2 : 1;
  return {
    type: "viewport",
    width: Math.max(minW, Math.round((width * scale) / step) * step),
    height: Math.max(minH, Math.round((height * scale) / step) * step),
  };
}

export function parseStreamTextFrame(raw: string): BrowserStreamServerMessage | null {
  if (!raw || !raw.trim()) {
    return null;
  }
  try {
    const parsed: unknown = JSON.parse(raw);
    if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
      return null;
    }
    const record = parsed as Record<string, unknown>;
    if (
      record.type === "rtc-offer" &&
      typeof record.sdp === "string" &&
      record.sdp.length <= 16384
    ) {
      return { type: "rtc-offer", sdp: record.sdp };
    }
    if (
      record.type === "desktop-window" &&
      (record.action === "minimize" || record.action === "maximize" || record.action === "restore")
    )
      return { type: "desktop-window", action: record.action };
    const gesture = record.gesture;
    if (typeof gesture === "number" && Number.isSafeInteger(gesture) && gesture > 0) {
      if (record.type === "desktop-drag") return { type: "desktop-drag", gesture };
      if (record.type === "desktop-copy") {
        const text = record.text;
        if (text == null) return { type: "desktop-copy", gesture };
        if (typeof text === "string" && text.length <= 8192 && !text.includes("\0"))
          return { type: "desktop-copy", gesture, text };
      }
    }
    if (record.type === "rtc-end") return { type: "rtc-end" };
    if (record.type === "session" && record.session && typeof record.session === "object") {
      const normalized = normalizeSession(record.session);
      return normalized ? { type: "session", session: normalized } : null;
    }
    if (record.type === "mind_cursor") {
      const x = typeof record.x === "number" && Number.isFinite(record.x) ? record.x : 0;
      const y = typeof record.y === "number" && Number.isFinite(record.y) ? record.y : 0;
      const label = typeof record.label === "string" ? record.label : "";
      const active = record.active === undefined ? true : Boolean(record.active);
      return {
        type: "mind_cursor",
        x,
        y,
        label,
        active,
      };
    }
    if (record.type === "error") {
      const code = typeof record.code === "string" && record.code ? record.code : "stream_error";
      const message = typeof record.message === "string" ? record.message : "";
      return {
        type: "error",
        code,
        message,
      };
    }
  } catch {
    return null;
  }
  return null;
}

export function detectImageMimeType(bytes: Uint8Array): "image/png" | "image/jpeg" | "image/webp" {
  if (
    bytes.length >= 4 &&
    bytes[0] === 0x89 &&
    bytes[1] === 0x50 &&
    bytes[2] === 0x4e &&
    bytes[3] === 0x47
  ) {
    return "image/png";
  }
  if (
    bytes.length >= 12 &&
    bytes[0] === 0x52 &&
    bytes[1] === 0x49 &&
    bytes[2] === 0x46 &&
    bytes[3] === 0x46 &&
    bytes[8] === 0x57 &&
    bytes[9] === 0x45 &&
    bytes[10] === 0x42 &&
    bytes[11] === 0x50
  ) {
    return "image/webp";
  }
  return "image/jpeg";
}
