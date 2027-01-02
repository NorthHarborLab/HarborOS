import { describe, expect, it } from "vitest";
import {
  classifyUrlSecurity,
  extractHttpUrlFromShortcutOrHtml,
  isPermanentlyBlockedSsrfTarget,
  normalizeNavigableUrl,
  parseBrowserIntentEnvelope,
  parseBrowserLaunchIntent,
  validateUpstreamProxyUrl,
} from "../security";

describe("URL security guard, intranet SSRF grant validation, and window intents", () => {
  it("normalizes safe HTTP/HTTPS URLs and blocks dangerous protocols", () => {
    expect(normalizeNavigableUrl("mistyberry.example/docs")).toBe("https://mistyberry.example/docs");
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
    const session = { profileKind: "authenticated", intranetAllowed: true } as const;
    expect(classifyUrlSecurity("about:blank", session).badge).toBe("authenticated-vault");
    expect(classifyUrlSecurity("", null).badge).toBe("anonymous-vault");
    expect(classifyUrlSecurity("https://example.org", session).badge).toBe("https");
    for (const host of ["192.168.1.9", "100.96.0.1", "10.0.0.1", "172.21.1.3", "[fd42::1]"]) {
      const url = "http://" + host + ":8392/";
      expect(classifyUrlSecurity(url, session).badge).toBe("lan-authorized");
      expect(classifyUrlSecurity(url, { ...session, intranetAllowed: false }).badge).toBe("http");
    }
    for (const host of ["127.0.0.1", "100.100.100.200", "[fd00:ec2::254]"]) {
      expect(classifyUrlSecurity("http://" + host, session).badge).toBe("http");
    }
  });

  it("validates upstream proxy URLs for MistyBerry Ladder SOCKS5 and HTTP exit nodes", () => {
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

  it("rejects permanently blocked loopback/metadata SSRF ranges", () => {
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
    }
  });

  it("parses open-url intents, preview-port intents, and .url/.html file handler payloads", () => {
    expect(
      parseBrowserLaunchIntent({ intent: "open-url", url: "https://mistyberry.io/welcome" }),
    ).toEqual({
      kind: "open-url",
      url: "https://mistyberry.io/welcome",
    });

    expect(
      parseBrowserIntentEnvelope({
        appId: "mistyberry-browser",
        intent: "open-url",
        payload: { url: "docs.mistyberry.io" },
      }),
    ).toEqual({
      kind: "open-url",
      url: "https://docs.mistyberry.io/",
    });

    expect(parseBrowserLaunchIntent({ intent: "preview-port", port: 5173, path: "/app" })).toEqual({
      kind: "open-url",
      url: "http://127.0.0.1:5173/app",
    });

    const shortcutText = "[InternetShortcut]\r\nURL=https://mistyberry.example/portal\r\n";
    expect(extractHttpUrlFromShortcutOrHtml(shortcutText)).toBe("https://mistyberry.example/portal");

    expect(
      parseBrowserLaunchIntent({
        intent: "open-web-document",
        filePath: "/home/user/Desktop/portal.url",
        content: shortcutText,
      }),
    ).toEqual({
      kind: "open-web-document",
      filePath: "/home/user/Desktop/portal.url",
      extractedUrl: "https://mistyberry.example/portal",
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
