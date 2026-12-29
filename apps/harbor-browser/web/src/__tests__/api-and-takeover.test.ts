import { describe, expect, it, vi } from "vitest";
import {
  createBrowserApi,
  normalizeDownloadsSnapshot,
  normalizeSession,
  type BrowserBackendTransport,
} from "../api";
import { createBrowserPreviewHandlers } from "../preview";
import { resolveCoBrowseMode } from "../security";

describe("Browser API client contracts and Privacy Curtain takeover workflow", () => {
  it("calls exact REST routes and normalizes responses across profiles, sessions, actions, takeover, uploads, downloads, bookmarks, and intranet grants", async () => {
    const calls: Array<{ method: string; path: string; body?: unknown }> = [];
    const mockBackend: BrowserBackendTransport = {
      async getJson<T = unknown>(path: string): Promise<T> {
        calls.push({ method: "GET", path });
        if (path === "/state") {
          return {
            profiles: [
              {
                id: "p-auth",
                name: "Personal Vault",
                kind: "authenticated",
                upstreamProxyUrl: "socks5://127.0.0.1:10808",
                sealed: true,
                createdAt: "2026-12-29T00:00:00Z",
              },
            ],
            sessions: [
              {
                id: "s-1",
                profileId: "p-auth",
                tabs: [{ id: "t-1", title: "Home", url: "https://harbor.io/", active: true }],
                takeoverActive: false,
                mindActive: true,
                mindSummary: "Reading release notes",
                viewportWidth: 1280,
                viewportHeight: 720,
              },
            ],
            bookmarks: [{ id: "b-1", title: "Harbor", url: "https://harbor.io/" }],
            intranetGrants: [],
            runtimeAvailable: true,
            browserBinary: "/usr/bin/chromium",
            xvfbAvailable: true,
          } as unknown as T;
        }
        if (path === "/sessions/s-1/downloads") {
          return {
            items: [
              {
                id: "dl-1",
                fileName: "report.pdf",
                sizeBytes: 2048,
                sha256: "abcd1234",
                status: "quarantined",
              },
            ],
            usedBytes: 2048,
            limitBytes: 268435456,
          } as unknown as T;
        }
        return { id: "s-1", profileId: "p-auth", tabs: [] } as unknown as T;
      },
      async postJson<T = unknown>(path: string, body?: unknown): Promise<T> {
        calls.push({ method: "POST", path, body });
        if (path === "/profiles") {
          const input = body as Record<string, unknown>;
          return {
            id: "p-anon",
            name: input.name,
            kind: input.kind,
            upstreamProxyUrl: input.upstreamProxyUrl,
            createdAt: "2026-12-29T00:01:00Z",
          } as unknown as T;
        }
        if (path === "/sessions/s-1/takeover") {
          const input = body as { active: boolean; reason?: string };
          return {
            id: "s-1",
            profileId: "p-auth",
            profileKind: "authenticated",
            currentUrl: "https://harbor.io/login",
            tabs: [{ id: "t-1", title: "Login", url: "https://harbor.io/login", active: true }],
            takeoverActive: input.active,
            takeoverReason: input.reason ?? null,
            mindActive: false,
            viewportWidth: 1280,
            viewportHeight: 720,
          } as unknown as T;
        }
        if (path === "/sessions/s-1/upload") {
          return {
            fileName: "invoice.pdf",
            sizeBytes: 8192,
            sandboxPath: "/sandbox/uploads/invoice.pdf",
          } as unknown as T;
        }
        if (path === "/sessions/s-1/downloads/dl-1/export") {
          return { exported: true, downloadId: "dl-1" } as unknown as T;
        }
        if (path === "/bookmarks") {
          const input = body as { title: string; url: string };
          return { id: "b-2", title: input.title, url: input.url } as unknown as T;
        }
        if (path === "/intranet-grants") {
          const input = body as Record<string, unknown>;
          return {
            id: "g-1",
            ...input,
            createdAt: "2026-12-29T00:00:00Z",
            expiresAt: "2026-12-29T00:30:00Z",
          } as unknown as T;
        }
        return {
          id: "s-1",
          profileId: "p-auth",
          profileKind: "authenticated",
          currentUrl: "https://harbor.io/next",
          tabs: [{ id: "t-1", title: "Next", url: "https://harbor.io/next", active: true }],
          takeoverActive: false,
          mindActive: false,
          viewportWidth: 1280,
          viewportHeight: 720,
        } as unknown as T;
      },
      async deleteJson<T = unknown>(path: string): Promise<T> {
        calls.push({ method: "DELETE", path });
        return { ok: true } as unknown as T;
      },
      createStreamTicket: vi.fn(async ({ path }) => ({
        ticket: "tkt-123",
        directUrl: `http://127.0.0.1:81/api/apps/harbor-browser/backend${path}?ticket=tkt-123`,
        wsUrl: `ws://127.0.0.1:81/api/apps/harbor-browser/backend${path}?ticket=tkt-123`,
        expiresAtMs: Date.now() + 60_000,
      })),
    };

    const api = createBrowserApi(mockBackend);

    const state = await api.getState();
    expect(state.profiles).toHaveLength(1);
    expect(state.sessions[0]?.profileName).toBe("Personal Vault");
    expect(state.sessions[0]?.profileKind).toBe("authenticated");
    expect(resolveCoBrowseMode(state.sessions[0])).toBe("mind-active");

    // Privacy Curtain takeover toggle ON -> blocks Mind
    const takenOver = await api.setTakeover("s-1", {
      active: true,
      reason: "entering_2fa_totp",
    });
    expect(takenOver.takeoverActive).toBe(true);
    expect(takenOver.takeoverReason).toBe("entering_2fa_totp");
    expect(resolveCoBrowseMode(takenOver)).toBe("takeover");

    // Explicit one-way paste action
    await api.performAction("s-1", { action: "paste", text: "123456" });
    expect(calls).toContainEqual({
      method: "POST",
      path: "/sessions/s-1/action",
      body: { action: "paste", text: "123456" },
    });

    // Privacy Curtain takeover toggle OFF -> hands control back
    const released = await api.setTakeover("s-1", { active: false });
    expect(released.takeoverActive).toBe(false);
    expect(resolveCoBrowseMode(released)).toBe("idle");

    // Upload granted file & export quarantined download
    const uploadRes = await api.uploadGrantedFile("s-1", "file-grant-abc");
    expect(uploadRes.fileName).toBe("invoice.pdf");

    const downloads = await api.listDownloads("s-1");
    expect(downloads.items[0]?.fileName).toBe("report.pdf");
    expect(downloads.limitBytes).toBe(256 * 1024 * 1024);

    const exported = await api.exportDownload("s-1", "dl-1", "save-grant-xyz");
    expect(exported.exported).toBe(true);
    expect(calls).toContainEqual({
      method: "POST",
      path: "/sessions/s-1/downloads/dl-1/export",
      body: { saveGrantToken: "save-grant-xyz" },
    });

    // Intranet grant creation & revocation
    const grant = await api.createIntranetGrant({
      profileId: "p-auth",
      hostOrCidr: "100.64.12.5",
      allowedPorts: [443, 8443],
      ttlMinutes: 30,
      reason: "Tailscale node console",
    });
    expect(grant.hostOrCidr).toBe("100.64.12.5");
    await api.revokeIntranetGrant(grant.id);
    expect(calls).toContainEqual({ method: "DELETE", path: "/intranet-grants/g-1" });

    // Stream ticket URL
    const ticket = await api.createSessionStreamTicket("s-1");
    expect(ticket.wsUrl).toContain("/_stream/sessions/s-1");
  });

  it("normalizes both array and envelope download payloads and wrapped session objects", () => {
    const fromArray = normalizeDownloadsSnapshot(
      [{ id: "d-1", fileName: "archive.tar.gz", sizeBytes: 1024 }],
      "s-9",
    );
    expect(fromArray.items[0]?.sessionId).toBe("s-9");
    expect(fromArray.usedBytes).toBe(1024);
    expect(fromArray.limitBytes).toBe(256 * 1024 * 1024);

    const wrappedSession = normalizeSession({
      session: {
        id: "s-wrapped",
        profileId: "p-1",
        tabs: [{ id: "tab-a", title: "Docs", url: "https://docs.example.com", active: true }],
      },
    });
    expect(wrappedSession?.id).toBe("s-wrapped");
    expect(wrappedSession?.currentUrl).toBe("https://docs.example.com");
  });

  it("executes standalone preview mock handlers end-to-end without external backend", async () => {
    const handlers = createBrowserPreviewHandlers();
    const dispatch = handlers["appBackend.request"];
    expect(dispatch).toBeTypeOf("function");

    const initialRes = (await dispatch!({ method: "GET", path: "/state" })) as {
      status: number;
      bodyText: string;
    };
    expect(initialRes.status).toBe(200);
    const parsedState = JSON.parse(initialRes.bodyText) as {
      sessions: Array<{ id: string }>;
    };
    const sid = parsedState.sessions[0]?.id ?? "";
    expect(sid).toBeTruthy();

    const takeoverRes = (await dispatch!({
      method: "POST",
      path: `/sessions/${sid}/takeover`,
      body: { active: true, reason: "password_entry" },
    })) as { status: number; bodyText: string };
    expect(takeoverRes.status).toBe(200);
    expect(JSON.parse(takeoverRes.bodyText).takeoverActive).toBe(true);
  });
});
