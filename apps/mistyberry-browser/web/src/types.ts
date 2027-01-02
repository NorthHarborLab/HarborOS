export type BrowserSectionId = "sessions" | "live" | "scout" | "downloads" | "bookmarks";

export type BrowserProfileKind = "anonymous" | "authenticated";

export type BrowserSecurityBadgeKind =
  | "https"
  | "http"
  | "lan-authorized"
  | "anonymous-vault"
  | "authenticated-vault";

export type CoBrowseMode = "idle" | "mind-active" | "takeover";

export type BrowserDownloadStatus = "downloading" | "quarantined" | "exported" | "failed";

export type BrowserSessionActionKind =
  | "current-page"
  | "back"
  | "forward"
  | "reload"
  | "new-tab"
  | "switch-tab"
  | "close-tab"
  | "paste";

export interface BrowserProfile {
  id: string;
  name: string;
  kind: BrowserProfileKind;
  upstreamProxyUrl: string | null;
  sealed: boolean;
  personalDefault?: boolean;
  createdAt: string;
}

export interface BrowserTab {
  id: string;
  title: string;
  url: string;
  active: boolean;
}

export type BrowserEngine = "native" | "selkies";

export type BrowserMode = "personal" | "collaboration";

export interface BrowserSession {
  intranetAllowed?: boolean;
  pickerId?: string;
  pickerMultiple?: boolean;
  bookmarkRevision?: number;
  mode?: BrowserMode;
  engine?: BrowserEngine;
  id: string;
  profileId: string;
  profileName: string;
  profileKind: BrowserProfileKind;
  status: string;
  activeTabId: string;
  currentUrl: string;
  title: string;
  canGoBack: boolean;
  canGoForward: boolean;
  tabs: BrowserTab[];
  takeoverActive: boolean;
  takeoverReason: string | null;
  mindActive: boolean;
  mindSummary: string | null;
  viewportWidth: number;
  viewportHeight: number;
  createdAt: string;
  lastActiveAt: string | null;
}

export interface BrowserBookmark {
  id: string;
  title: string;
  url: string;
  createdAt: string;
}

export interface BrowserDownload {
  id: string;
  sessionId: string;
  fileName: string;
  sizeBytes: number;
  mimeType: string;
  sourceUrl: string;
  sha256: string | null;
  status: BrowserDownloadStatus;
  createdAt: string;
}

export interface BrowserDownloadsSnapshot {
  items: BrowserDownload[];
  usedBytes: number;
  limitBytes: number;
}

export const desktopZones = [
  "Asia/Shanghai",
  "Asia/Hong_Kong",
  "Asia/Taipei",
  "Asia/Singapore",
  "Asia/Tokyo",
  "Europe/London",
  "Europe/Berlin",
  "America/New_York",
  "America/Chicago",
  "America/Denver",
  "America/Los_Angeles",
  "Australia/Sydney",
  "UTC",
];

export interface DesktopOptions {
  locale: string;
  timeZone: string;
  cpuMilli: number;
  memoryMiB: number;
  shmMiB: number;
  webStore?: boolean;
}

export interface DesktopProbe {
  chrome: string;
  webGl: boolean;
  h264: boolean;
  efficient: boolean | null;
}

export interface SessionDiagnostics {
  network: {
    route: "host" | "http" | "socks5" | null;
    rule: "public" | "intranet" | null;
    connected: number;
    connectMs: number | null;
    systemDns: number;
    fallbackDns: number;
    literals: number;
    dnsErrors: number;
    blocked: number;
    timeouts: number;
    connectErrors: number;
  };
  desktop?: DesktopOptions | null;
  resources?: { usageBytes: number; limitBytes: number; throttled: number | null } | null;
}

export interface BrowserStateSnapshot {
  desktop?: DesktopOptions;
  engine?: BrowserEngine;
  profiles: BrowserProfile[];
  sessions: BrowserSession[];
  bookmarks: BrowserBookmark[];
  runtimeAvailable: boolean;
  browserBinary: string | null;
  xvfbAvailable: boolean;
}

export interface CreateProfileInput {
  name: string;
  kind: BrowserProfileKind;
  upstreamProxyUrl: string | null;
}

export interface LaunchSessionInput {
  mode?: BrowserMode;
  profileId: string;
  initialUrl?: string;
  viewportWidth?: number;
  viewportHeight?: number;
}

export interface SessionActionInput {
  action: BrowserSessionActionKind;
  tabId?: string;
  url?: string;
  text?: string;
}

export interface TakeoverSessionInput {
  active: boolean;
  reason?: string;
}

export interface UploadGrantedFileResult {
  fileName: string;
  sizeBytes: number;
  sandboxPath?: string;
}

export interface ExportDownloadResult {
  exported: boolean;
  downloadId?: string;
  fileName?: string;
  sizeBytes?: number;
  exportedAt?: string;
}

export interface CreateBookmarkInput {
  title: string;
  url: string;
}

export interface MindCursorOverlayState {
  x: number;
  y: number;
  label: string;
  active: boolean;
  updatedAtMs: number;
}

export type DesktopWindowAction = "minimize" | "maximize" | "restore";

export type DesktopGesture =
  | { type: "desktop-drag"; gesture: number }
  | { type: "desktop-copy"; gesture: number; text?: string };

export type BrowserStreamServerMessage =
  | DesktopGesture
  | { type: "desktop-window"; action: DesktopWindowAction }
  | { type: "rtc-offer"; sdp: string }
  | { type: "rtc-end" }
  | {
      type: "session";
      session: BrowserSession;
    }
  | {
      type: "mind_cursor";
      x: number;
      y: number;
      label: string;
      active: boolean;
    }
  | {
      type: "error";
      code: string;
      message: string;
    };

export type BrowserMouseEventKind = "mouseMoved" | "mousePressed" | "mouseReleased" | "mouseWheel";

export type BrowserMouseButton = "none" | "left" | "middle" | "right";

export interface BrowserMouseStreamMessage {
  type: "mouse";
  gesture?: number;
  eventType: BrowserMouseEventKind;
  x: number;
  y: number;
  button: BrowserMouseButton;
  clickCount: number;
  deltaX: number;
  deltaY: number;
  modifiers: number;
}

export type BrowserKeyEventKind = "keyDown" | "keyUp";

export interface BrowserKeyStreamMessage {
  type: "key";
  gesture?: number;
  eventType: BrowserKeyEventKind;
  key: string;
  code: string;
  text?: string;
  keyCode: number;
  modifiers: number;
}

export interface BrowserImeStreamMessage {
  type: "ime";
  text: string;
}

export interface BrowserViewportStreamMessage {
  type: "viewport";
  width: number;
  height: number;
}

export type BrowserStreamClientMessage =
  | { type: "desktop-history"; text: "back" | "forward" }
  | { type: "desktop-paste"; text: string }
  | { type: "desktop-address"; text: "copy"; gesture: number }
  | { type: "desktop-open"; text: string }
  | { type: "desktop-window"; text: "normal" | "maximized" }
  | { type: "desktop-video"; text: "jpeg" | "h264" }
  | { type: "desktop-audio"; text: "on" | "off" }
  | { type: "desktop-rate"; text: "low" | "normal" }
  | BrowserMouseStreamMessage
  | BrowserKeyStreamMessage
  | BrowserImeStreamMessage
  | BrowserViewportStreamMessage;

export type BrowserLaunchIntent =
  | {
      kind: "open-url";
      url: string;
    }
  | {
      kind: "open-web-document";
      filePath: string;
      extractedUrl: string | null;
    };
