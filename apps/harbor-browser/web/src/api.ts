import type { ScoutCommand, ScoutState } from "./scout";
import type { DesktopAppBackend } from "@mistyberry/desktop-sdk";
import type {
  BrowserBookmark,
  BrowserEngine,
  DesktopOptions,
  DesktopProbe,
  SessionDiagnostics,
  BrowserDownload,
  BrowserDownloadStatus,
  BrowserDownloadsSnapshot,
  BrowserProfile,
  BrowserProfileKind,
  BrowserSession,
  BrowserStateSnapshot,
  BrowserTab,
  CreateBookmarkInput,
  CreateProfileInput,
  ExportDownloadResult,
  LaunchSessionInput,
  SessionActionInput,
  TakeoverSessionInput,
  UploadGrantedFileResult,
} from "./types";

const DEFAULT_QUARANTINE_LIMIT_BYTES = 256 * 1024 * 1024;

function asRecord(value: unknown): Record<string, unknown> | null {
  if (!value || typeof value !== "object" || Array.isArray(value)) {
    return null;
  }
  return value as Record<string, unknown>;
}

function asString(value: unknown, fallback = ""): string {
  return typeof value === "string" ? value : fallback;
}

function asNullableString(value: unknown): string | null {
  return typeof value === "string" && value.trim() ? value : null;
}

function asNumber(value: unknown, fallback: number): number {
  return typeof value === "number" && Number.isFinite(value) ? value : fallback;
}

function asBoolean(value: unknown, fallback = false): boolean {
  return typeof value === "boolean" ? value : fallback;
}

export function normalizeProfile(raw: unknown): BrowserProfile | null {
  const outer = asRecord(raw);
  const record = (outer?.profile ? asRecord(outer.profile) : null) ?? outer;
  if (!record) {
    return null;
  }
  const id = asString(record.id).trim();
  if (!id) {
    return null;
  }
  const rawKind = asString(record.kind).toLowerCase();
  const kind: BrowserProfileKind = rawKind === "authenticated" ? "authenticated" : "anonymous";
  return {
    id,
    name: asString(record.name, id),
    kind,
    upstreamProxyUrl: asNullableString(record.upstreamProxyUrl),
    personalDefault: kind === "authenticated" && record.personalDefault === true,
    sealed: asBoolean(record.sealed ?? record.isSealed, kind === "authenticated"),
    createdAt: asString(record.createdAt, ""),
  };
}

export function normalizeTab(raw: unknown): BrowserTab | null {
  const record = asRecord(raw);
  if (!record) {
    return null;
  }
  const id = asString(record.id ?? record.tabId).trim();
  if (!id) {
    return null;
  }
  const url = asString(record.url, "about:blank");
  return {
    id,
    title: asString(record.title) || url,
    url,
    active: asBoolean(record.active ?? record.isActive, false),
  };
}

export function normalizeSession(raw: unknown): BrowserSession | null {
  const outer = asRecord(raw);
  const record = (outer?.session ? asRecord(outer.session) : null) ?? outer;
  if (!record) {
    return null;
  }
  const id = asString(record.id ?? record.sessionId).trim();
  if (!id) {
    return null;
  }
  const rawTabs = Array.isArray(record.tabs) ? record.tabs : [];
  const tabs = rawTabs
    .map((item) => normalizeTab(item))
    .filter((item): item is BrowserTab => item !== null);
  const activeTabFromList = tabs.find((tab) => tab.active) ?? tabs[0];
  const activeTabId = asString(record.activeTabId) || activeTabFromList?.id || "";
  const currentUrl =
    asString(record.currentUrl ?? record.url) || activeTabFromList?.url || "about:blank";
  const title = asString(record.title) || activeTabFromList?.title || currentUrl;
  const rawKind = asString(record.profileKind).toLowerCase();
  const profileKind: BrowserProfileKind =
    rawKind === "authenticated" ? "authenticated" : "anonymous";

  return {
    id,
    intranetAllowed: record.intranetAllowed === true,
    ...(typeof record.pickerId === "string" && /^[0-9a-f]{32}$/.test(record.pickerId)
      ? { pickerId: record.pickerId }
      : {}),
    pickerMultiple: record.pickerMultiple === true,
    bookmarkRevision: typeof record.bookmarkRevision === "number" ? record.bookmarkRevision : 0,
    // A legacy server cannot promise personal session isolation.
    mode: record.mode === "personal" ? "personal" : "collaboration",
    engine: record.engine === "selkies" ? "selkies" : "native",
    profileId: asString(record.profileId),
    profileName: asString(record.profileName),
    profileKind,
    status: asString(record.status, "running"),
    activeTabId,
    currentUrl,
    title,
    canGoBack: asBoolean(record.canGoBack, false),
    canGoForward: asBoolean(record.canGoForward, false),
    tabs,
    takeoverActive: asBoolean(record.takeoverActive ?? record.isTakeoverActive, false),
    takeoverReason: asNullableString(record.takeoverReason),
    mindActive: asBoolean(record.mindActive ?? record.isMindActive, false),
    mindSummary: asNullableString(record.mindSummary ?? record.mindLastAction),
    viewportWidth: asNumber(record.viewportWidth, 1280),
    viewportHeight: asNumber(record.viewportHeight, 720),
    createdAt: asString(record.createdAt, ""),
    lastActiveAt: asNullableString(record.lastActiveAt),
  };
}

export function normalizeBookmark(raw: unknown): BrowserBookmark | null {
  const outer = asRecord(raw);
  const record = (outer?.bookmark ? asRecord(outer.bookmark) : null) ?? outer;
  if (!record) {
    return null;
  }
  const id = asString(record.id).trim();
  const url = asString(record.url).trim();
  if (!id || !url) {
    return null;
  }
  return {
    id,
    title: asString(record.title).trim() || url,
    url,
    createdAt: asString(record.createdAt, ""),
  };
}

export function normalizeDownload(raw: unknown, fallbackSessionId = ""): BrowserDownload | null {
  const record = asRecord(raw);
  if (!record) {
    return null;
  }
  const id = asString(record.id ?? record.downloadId).trim();
  if (!id) {
    return null;
  }
  const rawStatus = asString(record.status, "quarantined").toLowerCase();
  const status: BrowserDownloadStatus =
    rawStatus === "downloading" ||
    rawStatus === "exported" ||
    rawStatus === "failed" ||
    rawStatus === "quarantined"
      ? rawStatus
      : "quarantined";

  return {
    id,
    sessionId: asString(record.sessionId, fallbackSessionId),
    fileName: asString(record.fileName ?? record.name, id),
    sizeBytes: Math.max(0, asNumber(record.sizeBytes ?? record.bytes, 0)),
    mimeType: asString(record.mimeType ?? record.contentType, "application/octet-stream"),
    sourceUrl: asString(record.sourceUrl ?? record.url, ""),
    sha256: asNullableString(record.sha256),
    status,
    createdAt: asString(record.createdAt, ""),
  };
}

export function normalizeDownloadsSnapshot(raw: unknown, sessionId = ""): BrowserDownloadsSnapshot {
  if (Array.isArray(raw)) {
    const items = raw
      .map((entry) => normalizeDownload(entry, sessionId))
      .filter((entry): entry is BrowserDownload => entry !== null);
    const usedBytes = items.reduce((sum, item) => sum + item.sizeBytes, 0);
    return {
      items,
      usedBytes,
      limitBytes: DEFAULT_QUARANTINE_LIMIT_BYTES,
    };
  }
  const record = asRecord(raw);
  const rawList = Array.isArray(record?.items)
    ? record.items
    : Array.isArray(record?.downloads)
      ? record.downloads
      : [];
  const items = rawList
    .map((entry) => normalizeDownload(entry, sessionId))
    .filter((entry): entry is BrowserDownload => entry !== null);
  const computedBytes = items.reduce((sum, item) => sum + item.sizeBytes, 0);
  return {
    items,
    usedBytes: Math.max(0, asNumber(record?.usedBytes, computedBytes)),
    limitBytes: Math.max(1, asNumber(record?.limitBytes, DEFAULT_QUARANTINE_LIMIT_BYTES)),
  };
}

export function normalizeBrowserState(raw: unknown): BrowserStateSnapshot {
  const record = asRecord(raw);
  const profiles = (Array.isArray(record?.profiles) ? record.profiles : [])
    .map((entry) => normalizeProfile(entry))
    .filter((entry): entry is BrowserProfile => entry !== null);
  const desktop = asRecord(record?.desktop);
  const profileMap = new Map(profiles.map((p) => [p.id, p]));

  const sessions = (Array.isArray(record?.sessions) ? record.sessions : [])
    .map((entry) => normalizeSession(entry))
    .filter((entry): entry is BrowserSession => entry !== null)
    .map((session) => {
      const boundProfile = profileMap.get(session.profileId);
      if (!boundProfile) {
        return session;
      }
      return {
        ...session,
        profileName: session.profileName || boundProfile.name,
        profileKind: boundProfile.kind,
      };
    });

  const bookmarks = (Array.isArray(record?.bookmarks) ? record.bookmarks : [])
    .map((entry) => normalizeBookmark(entry))
    .filter((entry): entry is BrowserBookmark => entry !== null);

  return {
    profiles,
    sessions,
    bookmarks,
    desktop: desktop
      ? {
          locale: asString(desktop.locale, "zh-CN"),
          timeZone: asString(desktop.timeZone, "Asia/Shanghai"),
          cpuMilli: asNumber(desktop.cpuMilli, 4000),
          memoryMiB: asNumber(desktop.memoryMiB, 4096),
          shmMiB: asNumber(desktop.shmMiB, 1024),
          webStore: asBoolean(desktop.webStore),
        }
      : undefined,
    engine: record?.engine === "selkies" ? "selkies" : "native",
    runtimeAvailable: asBoolean(record?.runtimeAvailable, true),
    browserBinary: asNullableString(record?.browserBinary),
    xvfbAvailable: asBoolean(record?.xvfbAvailable, true),
  };
}

export type BrowserBackendTransport = Pick<
  DesktopAppBackend,
  "getJson" | "postJson" | "deleteJson" | "createStreamTicket"
>;

export interface BrowserApiClient {
  imageState(): Promise<{ image: string; ready: boolean }>;
  buildImage(desktop: DesktopOptions): Promise<void>;
  setEngine(engine: BrowserEngine, desktop?: DesktopOptions): Promise<void>;
  probeImage(): Promise<DesktopProbe>;
  personalProfile(): Promise<BrowserProfile>;
  diagnostics(id: string): Promise<SessionDiagnostics>;
  getState(): Promise<BrowserStateSnapshot>;
  scout(command?: ScoutCommand): Promise<ScoutState>;
  shareToScout(command: Extract<ScoutCommand, { action: "share" }>): Promise<void>;
  createProfile(input: CreateProfileInput): Promise<BrowserProfile>;
  deleteProfile(profileId: string): Promise<void>;
  launchSession(input: LaunchSessionInput): Promise<BrowserSession>;
  getSession(sessionId: string): Promise<BrowserSession>;
  closeSession(sessionId: string): Promise<void>;
  navigate(sessionId: string, url: string): Promise<BrowserSession>;
  performAction(sessionId: string, input: SessionActionInput): Promise<BrowserSession>;
  setTakeover(sessionId: string, input: TakeoverSessionInput): Promise<BrowserSession>;
  uploadGrantedFile(sessionId: string, fileGrantToken: string): Promise<UploadGrantedFileResult>;
  listDownloads(sessionId: string): Promise<BrowserDownloadsSnapshot>;
  exportDownload(
    sessionId: string,
    downloadId: string,
    saveGrantToken: string,
  ): Promise<ExportDownloadResult>;
  createBookmark(input: CreateBookmarkInput): Promise<BrowserBookmark>;
  deleteBookmark(bookmarkId: string): Promise<void>;
  setIntranet(id: string, enabled: boolean): Promise<BrowserSession>;
  createSessionStreamTicket(sessionId: string): Promise<{ wsUrl: string; directUrl: string }>;
}

export function createBrowserApi(backend: BrowserBackendTransport): BrowserApiClient {
  return {
    async shareToScout(command) {
      const receipt = await backend.postJson<{ saved: boolean }>("/scout/share", command);
      if (!receipt.saved) throw new Error("share_failed");
    },
    async scout(command) {
      const result = command
        ? await backend.postJson<ScoutState>("/scout", command)
        : await backend.getJson<ScoutState>("/scout");
      return { journal: result.journal, session: normalizeSession(result.session) };
    },
    async imageState() {
      return backend.getJson<{ image: string; ready: boolean }>("/engine/image");
    },
    async probeImage() {
      return backend.postJson<DesktopProbe>("/engine/check", {}, { timeoutMs: 135000 });
    },
    async diagnostics(id) {
      return backend.getJson<SessionDiagnostics>(`/sessions/${encodeURIComponent(id)}/diagnostics`);
    },
    async personalProfile() {
      const profile = normalizeProfile(await backend.postJson<unknown>("/profiles/personal", {}));
      if (!profile?.personalDefault) throw new Error("Invalid personal profile");
      return profile;
    },
    async buildImage(desktop) {
      const result = await backend.postJson<{ engine?: string; message?: string }>(
        "/engine/build",
        { engine: "selkies", desktop },
        { timeoutMs: 930000 },
      );
      if (result.engine !== "selkies") throw new Error(result.message);
    },
    async setEngine(engine, desktop) {
      await backend.postJson("/engine", { engine, desktop });
    },
    async getState() {
      const raw = await backend.getJson<unknown>("/state");
      return normalizeBrowserState(raw);
    },
    async createProfile(input) {
      const raw = await backend.postJson<unknown>("/profiles", input);
      const parsed = normalizeProfile(raw);
      if (!parsed) {
        throw new Error("Invalid profile payload returned by backend");
      }
      return parsed;
    },
    async deleteProfile(profileId) {
      await backend.deleteJson(`/profiles/${encodeURIComponent(profileId)}`);
    },
    async launchSession(input) {
      const raw = await backend.postJson<unknown>("/sessions", input);
      const parsed = normalizeSession(raw);
      if (!parsed) {
        throw new Error("Invalid session payload returned by backend");
      }
      return parsed;
    },
    async getSession(sessionId) {
      const raw = await backend.getJson<unknown>(`/sessions/${encodeURIComponent(sessionId)}`);
      const parsed = normalizeSession(raw);
      if (!parsed) {
        throw new Error("Invalid session payload returned by backend");
      }
      return parsed;
    },
    async closeSession(sessionId) {
      await backend.deleteJson(`/sessions/${encodeURIComponent(sessionId)}`);
    },
    async navigate(sessionId, url) {
      const raw = await backend.postJson<unknown>(
        `/sessions/${encodeURIComponent(sessionId)}/navigate`,
        { url },
      );
      const parsed = normalizeSession(raw);
      if (!parsed) {
        throw new Error("Invalid session payload returned after navigate");
      }
      return parsed;
    },
    async performAction(sessionId, input) {
      const raw = await backend.postJson<unknown>(
        `/sessions/${encodeURIComponent(sessionId)}/action`,
        input,
      );
      const parsed = normalizeSession(raw);
      if (!parsed) {
        throw new Error("Invalid session payload returned after action");
      }
      return parsed;
    },
    async setTakeover(sessionId, input) {
      const raw = await backend.postJson<unknown>(
        `/sessions/${encodeURIComponent(sessionId)}/takeover`,
        input,
      );
      const parsed = normalizeSession(raw);
      if (!parsed) {
        throw new Error("Invalid session payload returned after takeover toggle");
      }
      return parsed;
    },
    async uploadGrantedFile(sessionId, fileGrantToken) {
      const raw = await backend.postJson<unknown>(
        `/sessions/${encodeURIComponent(sessionId)}/upload`,
        { fileGrantToken },
      );
      const record = asRecord(raw);
      return {
        fileName: asString(record?.fileName, "uploaded-file"),
        sizeBytes: Math.max(0, asNumber(record?.sizeBytes, 0)),
        ...(typeof record?.sandboxPath === "string" ? { sandboxPath: record.sandboxPath } : {}),
      };
    },
    async listDownloads(sessionId) {
      const raw = await backend.getJson<unknown>(
        `/sessions/${encodeURIComponent(sessionId)}/downloads`,
      );
      return normalizeDownloadsSnapshot(raw, sessionId);
    },
    async exportDownload(sessionId, downloadId, saveGrantToken) {
      const raw = await backend.postJson<unknown>(
        `/sessions/${encodeURIComponent(sessionId)}/downloads/${encodeURIComponent(downloadId)}/export`,
        { saveGrantToken },
      );
      const record = asRecord(raw);
      return {
        exported: asBoolean(record?.exported ?? record?.ok, true),
        ...(typeof record?.downloadId === "string" ? { downloadId: record.downloadId } : {}),
        ...(typeof record?.fileName === "string" ? { fileName: record.fileName } : {}),
        ...(typeof record?.sizeBytes === "number" ? { sizeBytes: record.sizeBytes } : {}),
        ...(typeof record?.exportedAt === "string" ? { exportedAt: record.exportedAt } : {}),
      };
    },
    async createBookmark(input) {
      const raw = await backend.postJson<unknown>("/bookmarks", input);
      const parsed = normalizeBookmark(raw);
      if (!parsed) {
        throw new Error("Invalid bookmark payload returned by backend");
      }
      return parsed;
    },
    async deleteBookmark(bookmarkId) {
      await backend.deleteJson(`/bookmarks/${encodeURIComponent(bookmarkId)}`);
    },
    async setIntranet(id, enabled) {
      const path = "/sessions/" + encodeURIComponent(id) + "/intranet";
      const updated = normalizeSession(
        enabled ? await backend.postJson(path, {}) : await backend.deleteJson(path),
      );
      if (!updated) throw new Error("invalid_session");
      return updated;
    },
    async createSessionStreamTicket(sessionId) {
      const ticket = await backend.createStreamTicket({
        path: `/_stream/sessions/${encodeURIComponent(sessionId)}`,
      });
      return {
        wsUrl: ticket.wsUrl,
        directUrl: ticket.directUrl,
      };
    },
  };
}
