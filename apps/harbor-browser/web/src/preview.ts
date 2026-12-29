import {
  createFallbackUuid,
  type DesktopAppBackendResponse,
  type DesktopAppBackendWireRequest,
  type DesktopMethod,
} from "@harbor/desktop-sdk";
import type {
  BrowserBookmark,
  BrowserDownload,
  BrowserIntranetGrant,
  BrowserProfile,
  BrowserSession,
} from "./types";

function jsonResponse(status: number, payload: unknown): DesktopAppBackendResponse {
  return {
    status,
    headers: { "content-type": "application/json" },
    bodyText: JSON.stringify(payload),
  };
}

export function createBrowserPreviewHandlers(): Partial<
  Record<DesktopMethod, (params: unknown) => unknown | Promise<unknown>>
> {
  const nowIso = new Date().toISOString();
  const expiresIso = new Date(Date.now() + 45 * 60 * 1000).toISOString();

  const profiles: BrowserProfile[] = [
    {
      id: "prof-anon-default",
      name: "Public Docs Ephemeral",
      kind: "anonymous",
      upstreamProxyUrl: null,
      sealed: false,
      createdAt: nowIso,
    },
    {
      id: "prof-auth-work",
      name: "GitHub Workspace Vault",
      kind: "authenticated",
      upstreamProxyUrl: "socks5://127.0.0.1:10808",
      sealed: true,
      createdAt: nowIso,
    },
  ];

  const sessions: BrowserSession[] = [
    {
      id: "sess-preview-1",
      profileId: "prof-anon-default",
      profileName: "Public Docs Ephemeral",
      profileKind: "anonymous",
      status: "running",
      activeTabId: "tab-1",
      currentUrl: "https://harbor-os.example/docs/security",
      title: "HarborOS Zero-Trust Browser Architecture",
      canGoBack: false,
      canGoForward: false,
      tabs: [
        {
          id: "tab-1",
          title: "HarborOS Zero-Trust Browser Architecture",
          url: "https://harbor-os.example/docs/security",
          active: true,
        },
        {
          id: "tab-2",
          title: "MDN Web Standards",
          url: "https://developer.mozilla.org/en-US/",
          active: false,
        },
      ],
      takeoverActive: false,
      takeoverReason: null,
      mindActive: false,
      mindSummary: null,
      viewportWidth: 1280,
      viewportHeight: 720,
      createdAt: nowIso,
      lastActiveAt: nowIso,
    },
  ];

  const bookmarks: BrowserBookmark[] = [
    {
      id: "bm-1",
      title: "HarborOS Security Specs",
      url: "https://harbor-os.example/docs/security",
      createdAt: nowIso,
    },
    {
      id: "bm-2",
      title: "MDN Web Docs",
      url: "https://developer.mozilla.org/en-US/",
      createdAt: nowIso,
    },
  ];

  const intranetGrants: BrowserIntranetGrant[] = [
    {
      id: "grant-1",
      profileId: "prof-auth-work",
      hostOrCidr: "192.168.10.0/24",
      allowedPorts: [80, 443, 8443],
      ttlMinutes: 45,
      reason: "Router gateway audit",
      createdAt: nowIso,
      expiresAt: expiresIso,
    },
  ];

  const downloadsBySession = new Map<string, BrowserDownload[]>([
    [
      "sess-preview-1",
      [
        {
          id: "dl-preview-1",
          sessionId: "sess-preview-1",
          fileName: "harbor-architecture-whitepaper.pdf",
          sizeBytes: 1_842_176,
          mimeType: "application/pdf",
          sourceUrl: "https://harbor-os.example/assets/whitepaper.pdf",
          sha256: "8f434346648f6b96df89dda901c5176b10a6d83961dd3c1ac88b59b2dc327aa4",
          status: "quarantined",
          createdAt: nowIso,
        },
      ],
    ],
  ]);

  return {
    "appBackend.request": (raw: unknown): DesktopAppBackendResponse => {
      const req = (raw ?? {}) as DesktopAppBackendWireRequest;
      const method = (req.method ?? "GET").toUpperCase();
      const path = req.path ?? "/";
      const body =
        req.body && typeof req.body === "object" ? (req.body as Record<string, unknown>) : {};

      if (method === "GET" && path === "/state") {
        return jsonResponse(200, {
          profiles,
          sessions,
          bookmarks,
          intranetGrants,
          runtimeAvailable: true,
          browserBinary: "/usr/bin/chromium",
          xvfbAvailable: true,
        });
      }

      if (method === "POST" && path === "/profiles") {
        const created: BrowserProfile = {
          id: `prof-${createFallbackUuid().slice(0, 8)}`,
          name: typeof body.name === "string" ? body.name : "Vault",
          kind: body.kind === "authenticated" ? "authenticated" : "anonymous",
          upstreamProxyUrl:
            typeof body.upstreamProxyUrl === "string" && body.upstreamProxyUrl
              ? body.upstreamProxyUrl
              : null,
          sealed: body.kind === "authenticated",
          createdAt: new Date().toISOString(),
        };
        profiles.push(created);
        return jsonResponse(200, created);
      }

      const deleteProfileMatch = /^\/profiles\/([^/]+)$/.exec(path);
      if (method === "DELETE" && deleteProfileMatch?.[1]) {
        const id = decodeURIComponent(deleteProfileMatch[1]);
        const idx = profiles.findIndex((p) => p.id === id);
        if (idx >= 0) {
          profiles.splice(idx, 1);
        }
        return jsonResponse(200, { ok: true, id });
      }

      if (method === "POST" && path === "/sessions") {
        const profileId = typeof body.profileId === "string" ? body.profileId : "";
        const profile = profiles.find((p) => p.id === profileId) ?? profiles[0];
        const initialUrl =
          typeof body.initialUrl === "string" && body.initialUrl ? body.initialUrl : "about:blank";
        const tabId = `tab-${createFallbackUuid().slice(0, 8)}`;
        const created: BrowserSession = {
          id: `sess-${createFallbackUuid().slice(0, 8)}`,
          profileId: profile?.id ?? "prof-anon",
          profileName: profile?.name ?? "Ephemeral",
          profileKind: profile?.kind ?? "anonymous",
          status: "running",
          activeTabId: tabId,
          currentUrl: initialUrl,
          title: initialUrl,
          canGoBack: false,
          canGoForward: false,
          tabs: [{ id: tabId, title: initialUrl, url: initialUrl, active: true }],
          takeoverActive: false,
          takeoverReason: null,
          mindActive: false,
          mindSummary: null,
          viewportWidth: typeof body.viewportWidth === "number" ? body.viewportWidth : 1280,
          viewportHeight: typeof body.viewportHeight === "number" ? body.viewportHeight : 720,
          createdAt: new Date().toISOString(),
          lastActiveAt: new Date().toISOString(),
        };
        sessions.unshift(created);
        return jsonResponse(200, created);
      }

      const sessionMatch = /^\/sessions\/([^/]+)$/.exec(path);
      if (sessionMatch?.[1]) {
        const sessionId = decodeURIComponent(sessionMatch[1]);
        const session = sessions.find((s) => s.id === sessionId);
        if (method === "GET") {
          return session
            ? jsonResponse(200, session)
            : jsonResponse(404, { code: "session_not_found", message: "Session not found" });
        }
        if (method === "DELETE") {
          const idx = sessions.findIndex((s) => s.id === sessionId);
          if (idx >= 0) {
            sessions.splice(idx, 1);
          }
          return jsonResponse(200, { ok: true, id: sessionId });
        }
      }

      const navMatch = /^\/sessions\/([^/]+)\/navigate$/.exec(path);
      if (method === "POST" && navMatch?.[1]) {
        const sessionId = decodeURIComponent(navMatch[1]);
        const session = sessions.find((s) => s.id === sessionId);
        if (!session) {
          return jsonResponse(404, { code: "session_not_found", message: "Session not found" });
        }
        const nextUrl = typeof body.url === "string" ? body.url : session.currentUrl;
        session.currentUrl = nextUrl;
        session.title = nextUrl;
        session.canGoBack = true;
        const activeTab = session.tabs.find((tab) => tab.id === session.activeTabId);
        if (activeTab) {
          activeTab.url = nextUrl;
          activeTab.title = nextUrl;
        }
        return jsonResponse(200, session);
      }

      const actionMatch = /^\/sessions\/([^/]+)\/action$/.exec(path);
      if (method === "POST" && actionMatch?.[1]) {
        const sessionId = decodeURIComponent(actionMatch[1]);
        const session = sessions.find((s) => s.id === sessionId);
        if (!session) {
          return jsonResponse(404, { code: "session_not_found", message: "Session not found" });
        }
        const action = typeof body.action === "string" ? body.action : "";
        if (action === "new-tab") {
          for (const tab of session.tabs) {
            tab.active = false;
          }
          const nextTabId = `tab-${createFallbackUuid().slice(0, 8)}`;
          const nextUrl = typeof body.url === "string" && body.url ? body.url : "about:blank";
          session.tabs.push({
            id: nextTabId,
            title: nextUrl,
            url: nextUrl,
            active: true,
          });
          session.activeTabId = nextTabId;
          session.currentUrl = nextUrl;
          session.title = nextUrl;
        } else if (action === "switch-tab" && typeof body.tabId === "string") {
          const target = session.tabs.find((tab) => tab.id === body.tabId);
          if (target) {
            for (const tab of session.tabs) {
              tab.active = tab.id === target.id;
            }
            session.activeTabId = target.id;
            session.currentUrl = target.url;
            session.title = target.title;
          }
        } else if (action === "close-tab" && typeof body.tabId === "string") {
          if (session.tabs.length > 1) {
            session.tabs = session.tabs.filter((tab) => tab.id !== body.tabId);
            const fallback = session.tabs[session.tabs.length - 1];
            if (fallback) {
              for (const tab of session.tabs) {
                tab.active = tab.id === fallback.id;
              }
              session.activeTabId = fallback.id;
              session.currentUrl = fallback.url;
              session.title = fallback.title;
            }
          }
        }
        return jsonResponse(200, session);
      }

      const takeoverMatch = /^\/sessions\/([^/]+)\/takeover$/.exec(path);
      if (method === "POST" && takeoverMatch?.[1]) {
        const sessionId = decodeURIComponent(takeoverMatch[1]);
        const session = sessions.find((s) => s.id === sessionId);
        if (!session) {
          return jsonResponse(404, { code: "session_not_found", message: "Session not found" });
        }
        session.takeoverActive = Boolean(body.active);
        session.takeoverReason =
          session.takeoverActive && typeof body.reason === "string" ? body.reason : null;
        if (session.takeoverActive) {
          session.mindActive = false;
        }
        return jsonResponse(200, session);
      }

      const uploadMatch = /^\/sessions\/([^/]+)\/upload$/.exec(path);
      if (method === "POST" && uploadMatch?.[1]) {
        return jsonResponse(200, {
          fileName: "granted-upload.dat",
          sizeBytes: 4096,
          sandboxPath: "/sandbox/uploads/granted-upload.dat",
        });
      }

      const downloadsMatch = /^\/sessions\/([^/]+)\/downloads$/.exec(path);
      if (method === "GET" && downloadsMatch?.[1]) {
        const sessionId = decodeURIComponent(downloadsMatch[1]);
        const items = downloadsBySession.get(sessionId) ?? [];
        const usedBytes = items.reduce((sum, item) => sum + item.sizeBytes, 0);
        return jsonResponse(200, {
          items,
          usedBytes,
          limitBytes: 256 * 1024 * 1024,
        });
      }

      const exportMatch = /^\/sessions\/([^/]+)\/downloads\/([^/]+)\/export$/.exec(path);
      if (method === "POST" && exportMatch?.[1] && exportMatch?.[2]) {
        const sessionId = decodeURIComponent(exportMatch[1]);
        const downloadId = decodeURIComponent(exportMatch[2]);
        const list = downloadsBySession.get(sessionId) ?? [];
        const found = list.find((d) => d.id === downloadId);
        if (found) {
          found.status = "exported";
        }
        return jsonResponse(200, { exported: true, downloadId });
      }

      if (method === "POST" && path === "/bookmarks") {
        const created: BrowserBookmark = {
          id: `bm-${createFallbackUuid().slice(0, 8)}`,
          title: typeof body.title === "string" ? body.title : "Bookmark",
          url: typeof body.url === "string" ? body.url : "https://example.com",
          createdAt: new Date().toISOString(),
        };
        bookmarks.unshift(created);
        return jsonResponse(200, created);
      }

      const deleteBmMatch = /^\/bookmarks\/([^/]+)$/.exec(path);
      if (method === "DELETE" && deleteBmMatch?.[1]) {
        const id = decodeURIComponent(deleteBmMatch[1]);
        const idx = bookmarks.findIndex((b) => b.id === id);
        if (idx >= 0) {
          bookmarks.splice(idx, 1);
        }
        return jsonResponse(200, { ok: true, id });
      }

      if (method === "POST" && path === "/intranet-grants") {
        const ttl = typeof body.ttlMinutes === "number" ? body.ttlMinutes : 30;
        const created: BrowserIntranetGrant = {
          id: `grant-${createFallbackUuid().slice(0, 8)}`,
          profileId: typeof body.profileId === "string" ? body.profileId : "",
          hostOrCidr: typeof body.hostOrCidr === "string" ? body.hostOrCidr : "192.168.1.1",
          allowedPorts: Array.isArray(body.allowedPorts)
            ? body.allowedPorts.map(Number).filter((n) => Number.isInteger(n))
            : [80, 443],
          ttlMinutes: ttl,
          reason: typeof body.reason === "string" ? body.reason : "",
          createdAt: new Date().toISOString(),
          expiresAt: new Date(Date.now() + ttl * 60_000).toISOString(),
        };
        intranetGrants.unshift(created);
        return jsonResponse(200, created);
      }

      const deleteGrantMatch = /^\/intranet-grants\/([^/]+)$/.exec(path);
      if (method === "DELETE" && deleteGrantMatch?.[1]) {
        const id = decodeURIComponent(deleteGrantMatch[1]);
        const idx = intranetGrants.findIndex((g) => g.id === id);
        if (idx >= 0) {
          intranetGrants.splice(idx, 1);
        }
        return jsonResponse(200, { ok: true, id });
      }

      return jsonResponse(404, {
        code: "not_found",
        message: `Unhandled preview route ${method} ${path}`,
      });
    },
  };
}
