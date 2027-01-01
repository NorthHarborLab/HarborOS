export type BrowserSectionId =
  | "live"
  | "scout"
  | "profiles"
  | "downloads"
  | "intranet"
  | "bookmarks";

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
  createdAt: string;
}

export interface BrowserTab {
  id: string;
  title: string;
  url: string;
  active: boolean;
}

export type BrowserEngine = "native" | "selkies";

export interface BrowserSession {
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

export interface BrowserIntranetGrant {
  id: string;
  profileId: string;
  hostOrCidr: string;
  allowedPorts: number[];
  ttlMinutes: number;
  reason: string;
  createdAt: string;
  expiresAt: string;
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

export interface BrowserStateSnapshot {
  engine?: BrowserEngine;
  profiles: BrowserProfile[];
  sessions: BrowserSession[];
  bookmarks: BrowserBookmark[];
  intranetGrants: BrowserIntranetGrant[];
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

export interface CreateIntranetGrantInput {
  profileId: string;
  hostOrCidr: string;
  allowedPorts: number[];
  ttlMinutes: number;
  reason: string;
}

export interface IntranetGrantDraft {
  profileId: string;
  hostOrCidr: string;
  allowedPortsText: string;
  ttlMinutes: number;
  reason: string;
}

export interface MindCursorOverlayState {
  x: number;
  y: number;
  label: string;
  active: boolean;
  updatedAtMs: number;
}

export type BrowserStreamServerMessage =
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
  | { type: "desktop-video"; text: "jpeg" | "h264" }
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
