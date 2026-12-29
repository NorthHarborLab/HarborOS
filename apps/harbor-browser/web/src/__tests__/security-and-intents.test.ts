import { describe, expect, it } from "vitest";
import {
  classifyUrlSecurity,
  extractHttpUrlFromShortcutOrHtml,
  isPermanentlyBlockedSsrfTarget,
  normalizeNavigableUrl,
  parseBrowserIntentEnvelope,
  parseBrowserLaunchIntent,
  validateIntranetGrantDraft,
  validateUpstreamProxyUrl,
} from "../security";
import type { BrowserIntranetGrant } from "../types";

describe("URL security guard, intranet SSRF grant validation, and window intents", () => {
  it("normalizes safe HTTP/HTTPS URLs and blocks dangerous protocols", () => {
    expect(normalizeNavigableUrl("harbor-os.dev/docs")).toBe("https://harbor-os.dev/docs");
    expect(normalizeNavigableUrl("http://192.168.1.1:8080/admin")).toBe(
      "http://192.168.1.1:8080/admin",
    );
    expect(normalizeNavigableUrl("about:blank")).toBe("about:blank");

    expect(normalizeNavigableUrl("")).toBeNull();
    expect(normalizeNavigableUrl("javascript:alert(1)")).toBeNull();
    expect(normalizeNavigableUrl("data:text/html,<h1>x</h1>")).toBeNull();
    expect(normalizeNavigableUrl("file:///etc/passwd")).toBeNull();
    expect(normalizeNavigableUrl("devtools://devtools/bundled/inspector.html")).toBeNull();
    expect(normalizeNavigableUrl("chrome://extensions")).toBeNull();
    expect(normalizeNavigableUrl("chrome://flags")).toBeNull();
  });

  it("classifies URL security badges across HTTPS, HTTP, LAN Authorized, Anonymous Vault, and Authenticated Vault", () => {
    const now = Date.parse("2026-12-29T01:00:00Z");
    const grants: BrowserIntranetGrant[] = [
      {
        id: "grant-lan",
        profileId: "prof-auth",
        hostOrCidr: "192.168.50.0/24",
        allowedPorts: [80, 8443],
        ttlMinutes: 30,
        reason: "NAS Admin",
        createdAt: "2026-12-29T00:45:00Z",
        expiresAt: "2026-12-29T01:15:00Z",
      },
    ];

    expect(
      classifyUrlSecurity(
        "about:blank",
        { profileId: "prof-anon", profileKind: "anonymous" },
        grants,
        now,
      ).badge,
    ).toBe("anonymous-vault");

    expect(
      classifyUrlSecurity(
        "about:blank",
        { profileId: "prof-auth", profileKind: "authenticated" },
        grants,
        now,
      ).badge,
    ).toBe("authenticated-vault");

    expect(
      classifyUrlSecurity(
        "https://example.com/path",
        { profileId: "prof-anon", profileKind: "anonymous" },
        grants,
        now,
      ).badge,
    ).toBe("https");

    expect(
      classifyUrlSecurity(
        "http://example.com/path",
        { profileId: "prof-anon", profileKind: "anonymous" },
        grants,
        now,
      ).badge,
    ).toBe("http");

    // Matching CIDR + port + profile + active TTL -> LAN Authorized
    const lanMatch = classifyUrlSecurity(
      "https://192.168.50.12:8443/dashboard",
      { profileId: "prof-auth", profileKind: "authenticated" },
      grants,
      now,
    );
    expect(lanMatch.badge).toBe("lan-authorized");
    expect(lanMatch.matchingGrantId).toBe("grant-lan");

    // Expired TTL falls back to standard protocol badge
    const afterExpiry = Date.parse("2026-12-29T02:00:00Z");
    expect(
      classifyUrlSecurity(
        "https://192.168.50.12:8443/dashboard",
        { profileId: "prof-auth", profileKind: "authenticated" },
        grants,
        afterExpiry,
      ).badge,
    ).toBe("https");
  });

  it("validates upstream proxy URLs for Harbor Ladder SOCKS5 and HTTP exit nodes", () => {
    expect(validateUpstreamProxyUrl("")).toEqual({ valid: true, normalized: null });
    expect(validateUpstreamProxyUrl("socks5://127.0.0.1:10808")).toEqual({
      valid: true,
      normalized: "socks5://127.0.0.1:10808",
    });
    expect(validateUpstreamProxyUrl("http://127.0.0.1:7890")).toEqual({
      valid: true,
      normalized: "http://127.0.0.1:7890",
    });
    expect(validateUpstreamProxyUrl("ftp://127.0.0.1:21").valid).toBe(false);
    expect(validateUpstreamProxyUrl("socks5://127.0.0.1").valid).toBe(false);
  });

  it("rejects permanently blocked loopback/metadata SSRF ranges and accepts scoped RFC 1918 & Tailscale grants", () => {
    for (const forbidden of [
      "127.0.0.1",
      "127.0.0.0/8",
      "localhost",
      "api.localhost",
      "::1",
      "::ffff:127.0.0.1",
      "0.0.0.0",
      "169.254.169.254",
      "169.254.0.0/16",
      "100.100.100.200",
      "fe80::1",
      "fd00:ec2::254",
      "224.0.0.1",
    ]) {
      expect(isPermanentlyBlockedSsrfTarget(forbidden), `Expected ${forbidden} to be blocked`).toBe(
        true,
      );
      const res = validateIntranetGrantDraft({
        profileId: "prof-1",
        hostOrCidr: forbidden,
        allowedPortsText: "80, 443",
        ttlMinutes: 30,
        reason: "Attempted forbidden grant",
      });
      expect(res).toEqual({ valid: false, reasonKey: "grantErrPermanentlyBlocked" });
    }

    // Valid RFC 1918 and Tailscale CGNAT 100.64.0.0/10 grants pass
    const validLan = validateIntranetGrantDraft({
      profileId: "prof-1",
      hostOrCidr: "100.64.0.0/10",
      allowedPortsText: "443, 80, 443, 8443",
      ttlMinutes: 60,
      reason: "Tailscale internal service inspection",
    });
    expect(validLan).toEqual({
      valid: true,
      payload: {
        profileId: "prof-1",
        hostOrCidr: "100.64.0.0/10",
        allowedPorts: [80, 443, 8443],
        ttlMinutes: 60,
        reason: "Tailscale internal service inspection",
      },
    });

    // Invalid ports, TTL, and empty reason are rejected
    expect(
      validateIntranetGrantDraft({
        profileId: "prof-1",
        hostOrCidr: "192.168.1.1",
        allowedPortsText: "0, 70000",
        ttlMinutes: 30,
        reason: "Router check",
      }),
    ).toEqual({ valid: false, reasonKey: "grantErrInvalidPorts" });

    expect(
      validateIntranetGrantDraft({
        profileId: "prof-1",
        hostOrCidr: "192.168.1.1",
        allowedPortsText: "443",
        ttlMinutes: 2000,
        reason: "Router check",
      }),
    ).toEqual({ valid: false, reasonKey: "grantErrInvalidTtl" });
  });

  it("parses open-url intents, preview-port intents, and .url/.html file handler payloads", () => {
    expect(
      parseBrowserLaunchIntent({ intent: "open-url", url: "https://harbor.io/welcome" }),
    ).toEqual({
      kind: "open-url",
      url: "https://harbor.io/welcome",
    });

    expect(
      parseBrowserIntentEnvelope({
        appId: "harbor-browser",
        intent: "open-url",
        payload: { url: "docs.harbor.io" },
      }),
    ).toEqual({
      kind: "open-url",
      url: "https://docs.harbor.io/",
    });

    expect(parseBrowserLaunchIntent({ intent: "preview-port", port: 5173, path: "/app" })).toEqual({
      kind: "open-url",
      url: "http://127.0.0.1:5173/app",
    });

    const shortcutText = "[InternetShortcut]\r\nURL=https://harbor-os.example/portal\r\n";
    expect(extractHttpUrlFromShortcutOrHtml(shortcutText)).toBe("https://harbor-os.example/portal");

    expect(
      parseBrowserLaunchIntent({
        intent: "open-web-document",
        filePath: "/home/user/Desktop/portal.url",
        content: shortcutText,
      }),
    ).toEqual({
      kind: "open-web-document",
      filePath: "/home/user/Desktop/portal.url",
      extractedUrl: "https://harbor-os.example/portal",
    });

    expect(
      parseBrowserLaunchIntent({
        intent: "open-web-document",
        filePath: "/home/user/report.html",
      }),
    ).toEqual({
      kind: "open-web-document",
      filePath: "/home/user/report.html",
      extractedUrl: null,
    });
  });
});
