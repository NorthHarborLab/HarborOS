import type { DesktopAppIntentEnvelope, DesktopOpenParams } from "@mistyberry/desktop-sdk";
import type { BrowserMessageKey } from "./i18n";
import type {
  BrowserLaunchIntent,
  BrowserSecurityBadgeKind,
  BrowserSession,
  CoBrowseMode,
} from "./types";

const FORBIDDEN_SCHEME_PREFIXES = [
  "javascript:",
  "data:",
  "file:",
  "vbscript:",
  "blob:",
  "filesystem:",
  "devtools:",
  "chrome-extension:",
  "view-source:",
] as const;

const FORBIDDEN_CHROME_PREFIXES = [
  "chrome://extensions",
  "chrome://flags",
  "chrome://inspect",
  "chrome://settings",
] as const;

/**
 * Normalizes user omnibox text or external URL into a safe navigable HTTP/HTTPS URL or `about:blank`.
 * Rejects dangerous protocols (`file:`, `javascript:`, `data:`, `devtools:`, `chrome://extensions`, etc.).
 */
export function normalizeNavigableUrl(raw: string): string | null {
  const trimmed = raw.trim();
  if (!trimmed || /[\0\r\n]/.test(trimmed)) {
    return null;
  }
  const lower = trimmed.toLowerCase();
  if (lower === "about:blank") {
    return "about:blank";
  }
  for (const prefix of FORBIDDEN_SCHEME_PREFIXES) {
    if (lower.startsWith(prefix)) {
      return null;
    }
  }
  for (const prefix of FORBIDDEN_CHROME_PREFIXES) {
    if (lower.startsWith(prefix)) {
      return null;
    }
  }
  if (/^[a-z][a-z0-9+.-]*:/i.test(trimmed) && !/^https?:\/\//i.test(trimmed)) {
    return null;
  }
  const withScheme = /^https?:\/\//i.test(trimmed) ? trimmed : `https://${trimmed}`;
  try {
    const parsed = new URL(withScheme);
    if (parsed.protocol !== "http:" && parsed.protocol !== "https:") {
      return null;
    }
    if (!parsed.hostname) {
      return null;
    }
    return parsed.toString();
  } catch {
    return null;
  }
}

export function resolveCoBrowseMode(
  session: Pick<BrowserSession, "takeoverActive" | "mindActive"> | null | undefined,
): CoBrowseMode {
  if (!session) {
    return "idle";
  }
  if (session.takeoverActive) {
    return "takeover";
  }
  if (session.mindActive) {
    return "mind-active";
  }
  return "idle";
}

function parseIpv4ToUint32(host: string): number | null {
  const parts = host.split(".");
  if (parts.length !== 4) {
    return null;
  }
  let acc = 0;
  for (const part of parts) {
    if (!/^\d{1,3}$/.test(part)) {
      return null;
    }
    const octet = Number(part);
    if (!Number.isInteger(octet) || octet < 0 || octet > 255) {
      return null;
    }
    acc = ((acc << 8) | octet) >>> 0;
  }
  return acc >>> 0;
}

function ipv4MatchesCidr(ipUint32: number, cidrHost: string, prefixBits: number): boolean {
  const network = parseIpv4ToUint32(cidrHost);
  if (network === null || prefixBits < 0 || prefixBits > 32) {
    return false;
  }
  if (prefixBits === 0) {
    return true;
  }
  const mask = prefixBits === 32 ? 0xffffffff : ~((1 << (32 - prefixBits)) - 1) >>> 0;
  return (ipUint32 & mask) >>> 0 === (network & mask) >>> 0;
}

export interface BrowserUrlSecurityClassification {
  badge: BrowserSecurityBadgeKind;
  vaultBadge: "anonymous-vault" | "authenticated-vault";
}

export function classifyUrlSecurity(
  url: string,
  session: Pick<BrowserSession, "profileKind" | "intranetAllowed"> | null | undefined,
): BrowserUrlSecurityClassification {
  const vaultBadge =
    session?.profileKind === "authenticated" ? "authenticated-vault" : "anonymous-vault";
  const trimmed = url.trim();
  if (!trimmed || trimmed.toLowerCase() === "about:blank") {
    return {
      badge: vaultBadge,
      vaultBadge,
    };
  }
  try {
    const parsed = new URL(trimmed);
    // Only label literal private addresses. DNS and port checks remain on the server.
    if (
      session?.intranetAllowed &&
      ["http:", "https:"].includes(parsed.protocol) &&
      !isPermanentlyBlockedSsrfTarget(parsed.hostname)
    ) {
      const ip = parseIpv4ToUint32(parsed.hostname);
      if (
        /^\[f[cd][0-9a-f]{2}:/i.test(parsed.hostname) ||
        (ip !== null &&
          (ipv4MatchesCidr(ip, "10.0.0.0", 8) ||
            ipv4MatchesCidr(ip, "172.16.0.0", 12) ||
            ipv4MatchesCidr(ip, "192.168.0.0", 16) ||
            ipv4MatchesCidr(ip, "100.64.0.0", 10)))
      ) {
        return { badge: "lan-authorized", vaultBadge };
      }
    }
    if (parsed.protocol === "https:") {
      return {
        badge: "https",
        vaultBadge,
      };
    }
    if (parsed.protocol === "http:") {
      return {
        badge: "http",
        vaultBadge,
      };
    }
  } catch {
    // Fall back to vault isolation badge when URL is unparseable.
  }
  return {
    badge: vaultBadge,
    vaultBadge,
  };
}

export function validateUpstreamProxyUrl(raw: string): {
  valid: boolean;
  normalized: string | null;
  reasonKey?: BrowserMessageKey;
} {
  const trimmed = raw.trim();
  if (!trimmed) {
    return { valid: true, normalized: null };
  }
  try {
    const parsed = new URL(trimmed);
    const allowedSchemes = new Set(["http:", "https:", "socks5:", "socks5h:"]);
    if (!allowedSchemes.has(parsed.protocol) || !parsed.hostname) {
      return { valid: false, normalized: null, reasonKey: "invalidProxyUrlTip" };
    }
    if (parsed.port) {
      const port = Number(parsed.port);
      if (!Number.isInteger(port) || port < 1 || port > 65535) {
        return { valid: false, normalized: null, reasonKey: "invalidProxyUrlTip" };
      }
    } else {
      return { valid: false, normalized: null, reasonKey: "invalidProxyUrlTip" };
    }
    return { valid: true, normalized: trimmed };
  } catch {
    return { valid: false, normalized: null, reasonKey: "invalidProxyUrlTip" };
  }
}

/**
 * Checks if a host or CIDR falls into permanently prohibited SSRF ranges that even Sudo intranet grants
 * must never unlock: loopback (`127.0.0.0/8`, `::1`, `localhost`), unspecified (`0.0.0.0/8`, `::`),
 * cloud metadata & link-local (`169.254.0.0/16`, `100.100.100.200`, `fe80::/10`, `fd00:ec2::254`), multicast.
 */
export function isPermanentlyBlockedSsrfTarget(hostOrCidr: string): boolean {
  const trimmed = hostOrCidr.trim().toLowerCase();
  if (!trimmed) {
    return false;
  }
  const [rawHost = ""] = trimmed.split("/", 2);
  const host = rawHost.replace(/^\[|\]$/g, "");
  if (
    host === "localhost" ||
    host.endsWith(".localhost") ||
    host === "::1" ||
    host === "0:0:0:0:0:0:0:1" ||
    host === "::" ||
    host === "fd00:ec2::254" ||
    host.startsWith("fe80:") ||
    host.startsWith("fe90:") ||
    host.startsWith("fea0:") ||
    host.startsWith("feb0:") ||
    host.startsWith("ff")
  ) {
    return true;
  }
  const mappedMatch = /^::ffff:(\d+\.\d+\.\d+\.\d+)$/i.exec(host);
  const ipv4Candidate = mappedMatch?.[1] ?? host;
  const ipv4 = parseIpv4ToUint32(ipv4Candidate);
  if (ipv4 !== null) {
    if (
      ipv4MatchesCidr(ipv4, "127.0.0.0", 8) ||
      ipv4MatchesCidr(ipv4, "0.0.0.0", 8) ||
      ipv4MatchesCidr(ipv4, "169.254.0.0", 16) ||
      ipv4MatchesCidr(ipv4, "100.100.100.200", 32) ||
      ipv4MatchesCidr(ipv4, "224.0.0.0", 4) ||
      ipv4 === 0xffffffff
    ) {
      return true;
    }
  }
  return false;
}

/**
 * Extracts a safe HTTP(S) target URL from a Windows/freedesktop `.url` internet shortcut
 * (`URL=https://...`) or an HTML `<meta http-equiv="refresh" content="0;url=https://...">`.
 */
export function extractHttpUrlFromShortcutOrHtml(content: string): string | null {
  const urlIniMatch = /^\s*URL\s*=\s*(.+?)\s*$/im.exec(content);
  if (urlIniMatch?.[1]) {
    return normalizeNavigableUrl(urlIniMatch[1]);
  }
  const metaRefreshMatch = /content\s*=\s*["'][^"']*?\burl\s*=\s*([^"';>\s]+)/i.exec(content);
  if (metaRefreshMatch?.[1]) {
    return normalizeNavigableUrl(metaRefreshMatch[1]);
  }
  return null;
}

export function parseBrowserLaunchIntent(
  params: DesktopOpenParams | undefined,
): BrowserLaunchIntent | null {
  if (!params || typeof params !== "object") {
    return null;
  }
  const intent = typeof params.intent === "string" ? params.intent.trim() : "";
  const rawUrl = typeof params.url === "string" ? params.url.trim() : "";

  if (intent === "open-url" || (!intent && rawUrl)) {
    const normalized = normalizeNavigableUrl(rawUrl);
    return normalized ? { kind: "open-url", url: normalized } : null;
  }

  if (
    intent === "preview-port" &&
    (typeof params.port === "number" || typeof params.port === "string")
  ) {
    const port = Number(params.port);
    if (Number.isInteger(port) && port >= 1 && port <= 65535) {
      const rawPath =
        typeof params.path === "string" && params.path.trim() ? params.path.trim() : "/";
      const path = rawPath.startsWith("/") ? rawPath : `/${rawPath}`;
      const candidate = normalizeNavigableUrl(`http://127.0.0.1:${port}${path}`);
      if (candidate) {
        return { kind: "open-url", url: candidate };
      }
    }
  }

  const filePath =
    typeof params.filePath === "string" && params.filePath.trim()
      ? params.filePath.trim()
      : typeof params.path === "string" && params.path.trim()
        ? params.path.trim()
        : "";

  if (intent === "open-web-document" || /\.(?:html?|url)$/i.test(filePath)) {
    if (!filePath) {
      return null;
    }
    const inlineContent = typeof params.content === "string" ? params.content : "";
    const extracted =
      (rawUrl ? normalizeNavigableUrl(rawUrl) : null) ??
      (inlineContent ? extractHttpUrlFromShortcutOrHtml(inlineContent) : null);
    return {
      kind: "open-web-document",
      filePath,
      extractedUrl: extracted,
    };
  }

  return null;
}

export function parseBrowserIntentEnvelope(
  envelope: DesktopAppIntentEnvelope,
): BrowserLaunchIntent | null {
  if (!envelope || typeof envelope !== "object") {
    return null;
  }
  if (envelope.intent === "open-url") {
    if (typeof envelope.payload === "string") {
      const normalized = normalizeNavigableUrl(envelope.payload);
      return normalized ? { kind: "open-url", url: normalized } : null;
    }
    if (envelope.payload && typeof envelope.payload === "object") {
      const candidate = (envelope.payload as Record<string, unknown>).url;
      if (typeof candidate === "string") {
        const normalized = normalizeNavigableUrl(candidate);
        return normalized ? { kind: "open-url", url: normalized } : null;
      }
    }
  }
  return null;
}
