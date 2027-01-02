import { setDesktopLocale, type DesktopSudoStatus } from "@mistyberry/desktop-sdk";
import { describe, expect, it, vi } from "vitest";
import {
  computeSudoRemainingSeconds,
  createHostNetworkApi,
  executeWithSudoAutoElevation,
  type HostNetworkDesktopClient,
} from "./host-network/api";
import {
  computeCountdownProgress,
  createIdleCountdown,
  syncCountdownFromPendingRollback,
  tickCountdown,
} from "./host-network/countdown";
import {
  createNetworkEnumDictionaries,
  formatInterfaceKindLabel,
  formatPersistenceBackendLabel,
  formatWireGuardModeLabel,
  NETWORK_DICTIONARY,
  t,
} from "./host-network/i18n";
import { encodeQrMatrix, renderQrSvg } from "./host-network/qrcode";
import type { HostInterfaceSnapshot, NetworkOverview } from "./host-network/types";
import {
  filterVisibleInterfaces,
  isValidEndpoint,
  isValidHostOrIp,
  isValidIpCidr,
  isValidIpv4,
  isValidIpv4Cidr,
  isValidIpv6,
  isValidIpv6Cidr,
  isValidWireGuardInterfaceName,
  isValidWireGuardKey,
  validateDiagnoseInput,
  validateNicFormDraft,
  validateWgInterfaceFormDraft,
  validateWgPeerFormDraft,
} from "./host-network/validators";

const SAMPLE_WG_PUBLIC_KEY = "c2VydmVycHVibGlja2V5MTIzNDU2Nzg5MDEyMzQ1Njc="; // trailing 'c' = index 28 (28 & 3 === 0)
const SAMPLE_WG_PRIVATE_KEY = "Y2xpZW50cHJpdmF0ZWtleTEyMzQ1Njc4OTAxMjM0NTY="; // trailing 'Y' = index 24 (24 & 3 === 0)

const SAMPLE_WG_CLIENT_CONF = `[Interface]
PrivateKey = ${SAMPLE_WG_PRIVATE_KEY}
Address = 10.66.66.2/32, fd00:66::2/128
DNS = 223.5.5.5, 1.1.1.1
MTU = 1420

[Peer]
PublicKey = ${SAMPLE_WG_PUBLIC_KEY}
AllowedIPs = 0.0.0.0/0, ::/0
Endpoint = vpn.mistyberry.example.com:51820
PersistentKeepalive = 25
`;

function verifyFinderCorner(
  modules: ReadonlyArray<ReadonlyArray<boolean>>,
  topLeftX: number,
  topLeftY: number,
): void {
  for (let dy = 0; dy < 7; dy += 1) {
    for (let dx = 0; dx < 7; dx += 1) {
      const dist = Math.max(Math.abs(dx - 3), Math.abs(dy - 3));
      const expectedDark = dist !== 2;
      expect(modules[topLeftY + dy]?.[topLeftX + dx]).toBe(expectedDark);
    }
  }
}

describe("Pure TypeScript Local QR Code Matrix & Inline SVG Encoder", () => {
  it("encodes short payloads and full WireGuard .conf files with valid ISO 18004 structure", () => {
    const small = encodeQrMatrix("wg0", "M");
    expect(small.version).toBe(1);
    expect(small.size).toBe(21);
    verifyFinderCorner(small.modules, 0, 0);
    verifyFinderCorner(small.modules, small.size - 7, 0);
    verifyFinderCorner(small.modules, 0, small.size - 7);
    // Fixed dark module at (x=8, y=4*v+9)
    expect(small.modules[4 * small.version + 9]?.[8]).toBe(true);

    const wgQr = encodeQrMatrix(SAMPLE_WG_CLIENT_CONF, "M");
    expect(wgQr.version).toBeGreaterThanOrEqual(7);
    expect(wgQr.size).toBe(17 + wgQr.version * 4);
    verifyFinderCorner(wgQr.modules, 0, 0);
    verifyFinderCorner(wgQr.modules, wgQr.size - 7, 0);
    verifyFinderCorner(wgQr.modules, 0, wgQr.size - 7);
    expect(wgQr.modules[4 * wgQr.version + 9]?.[8]).toBe(true);
  });

  it("renders standalone inline SVG without external URLs or hardcoded hex colors", () => {
    const rendered = renderQrSvg(SAMPLE_WG_CLIENT_CONF, {
      margin: 4,
      errorCorrectionLevel: "M",
      ariaLabel: "MacBook WireGuard QR",
    });

    expect(rendered.viewBoxSize).toBe(rendered.size + 8);
    expect(rendered.pathData.startsWith("M4 4h7v1h-7Z")).toBe(true);
    expect(rendered.svgMarkup).toContain("<svg ");
    expect(rendered.svgMarkup).toContain(
      `viewBox="0 0 ${rendered.viewBoxSize} ${rendered.viewBoxSize}"`,
    );
    expect(rendered.svgMarkup).toContain('aria-label="MacBook WireGuard QR"');
    expect(rendered.svgMarkup).toContain('fill="Canvas"');
    expect(rendered.svgMarkup).toContain('fill="currentColor"');
    // Zero external image/CDN requests and zero hardcoded hex literals
    expect(rendered.svgMarkup).not.toMatch(/https?:\/\/(?!www\.w3\.org\/2000\/svg)/i);
    expect(rendered.svgMarkup).not.toMatch(/#[0-9a-fA-F]{3,8}/);
  });

  it("automatically falls back from level M to L for very large payloads", () => {
    const largeConf = SAMPLE_WG_CLIENT_CONF + "# " + "a".repeat(2400);
    const matrix = encodeQrMatrix(largeConf, "M");
    expect(matrix.errorCorrectionLevel).toBe("L");
    expect(matrix.version).toBeLessThanOrEqual(40);
  });
});

describe("IP, CIDR, WireGuard Key & Form Validation", () => {
  it("validates IPv4, IPv6, and CIDR notations accurately", () => {
    expect(isValidIpv4("192.168.1.10")).toBe(true);
    expect(isValidIpv4("0.0.0.0")).toBe(true);
    expect(isValidIpv4("256.0.0.1")).toBe(false);
    expect(isValidIpv4("01.1.1.1")).toBe(false);

    expect(isValidIpv4Cidr("10.66.66.1/24")).toBe(true);
    expect(isValidIpv4Cidr("0.0.0.0/0")).toBe(true);
    expect(isValidIpv4Cidr("10.66.66.1/33")).toBe(false);
    expect(isValidIpv4Cidr("10.66.66.1")).toBe(false);

    expect(isValidIpv6("2001:db8::1")).toBe(true);
    expect(isValidIpv6("fe80::1ff:fe23:4567:890a")).toBe(true);
    expect(isValidIpv6("::")).toBe(true);
    expect(isValidIpv6("2001:db8:::1")).toBe(false);

    expect(isValidIpv6Cidr("fd00:66::1/64")).toBe(true);
    expect(isValidIpv6Cidr("::/0")).toBe(true);
    expect(isValidIpv6Cidr("fd00:66::1/129")).toBe(false);
    expect(isValidIpCidr("10.66.66.0/24")).toBe(true);
    expect(isValidIpCidr("fd00:66::/64")).toBe(true);
  });

  it("validates canonical 32-byte Base64 WireGuard keys and interface names", () => {
    expect(isValidWireGuardKey(SAMPLE_WG_PUBLIC_KEY)).toBe(true);
    expect(isValidWireGuardKey(SAMPLE_WG_PRIVATE_KEY)).toBe(true);
    // 'B' at index 42 has value 1 -> non-zero trailing bits -> invalid 32-byte canonical base64
    expect(isValidWireGuardKey("c2VydmVycHVibGlja2V5MTIzNDU2Nzg5MDEyMzQ1NjB=")).toBe(false);
    expect(isValidWireGuardKey("shortkey=")).toBe(false);

    expect(isValidWireGuardInterfaceName("wg0")).toBe(true);
    expect(isValidWireGuardInterfaceName("wg-hub_prod1")).toBe(true);
    expect(isValidWireGuardInterfaceName("eth0")).toBe(false);
    expect(isValidWireGuardInterfaceName("wg01234567890123")).toBe(false); // > 15 chars
  });

  it("prevents shell metacharacters in diagnose targets and validates endpoints", () => {
    expect(isValidHostOrIp("10.66.66.2")).toBe(true);
    expect(isValidHostOrIp("vpn.mistyberry.example.com")).toBe(true);
    expect(isValidHostOrIp("127.0.0.1; id")).toBe(false);
    expect(isValidHostOrIp("$(whoami)")).toBe(false);
    expect(isValidHostOrIp("http://example.com")).toBe(false);

    expect(isValidEndpoint("vpn.example.com:51820")).toBe(true);
    expect(isValidEndpoint("203.0.113.5:51820")).toBe(true);
    expect(isValidEndpoint("[2001:db8::1]:51820")).toBe(true);
    expect(isValidEndpoint("vpn.example.com:70000")).toBe(false);
    expect(isValidEndpoint("vpn.example.com")).toBe(false);
  });

  it("enforces physical NIC anti-lockout, static CIDR, WG interface, peer, and diagnose rules", () => {
    expect(
      validateNicFormDraft({
        isUp: false,
        mtu: "1500",
        ipv4Mode: "dhcp",
        staticIpv4Text: "",
        gatewayIpv4: "",
        ipv6Mode: "auto",
        staticIpv6Text: "",
        gatewayIpv6: "",
        dnsText: "1.1.1.1",
        isSoleManagementInterface: true,
      }),
    ).toBe("errManagementDisableBlocked");

    expect(
      validateNicFormDraft({
        isUp: true,
        mtu: "1500",
        ipv4Mode: "static",
        staticIpv4Text: "192.168.1.10/24",
        gatewayIpv4: "192.168.1.1",
        ipv6Mode: "auto",
        staticIpv6Text: "",
        gatewayIpv6: "",
        dnsText: "223.5.5.5, 1.1.1.1",
        isSoleManagementInterface: true,
      }),
    ).toBeNull();

    expect(
      validateWgInterfaceFormDraft({
        interfaceName: "wg0",
        displayName: "Office Hub",
        mode: "hub",
        listenPort: "51820",
        addressesText: "10.66.66.1/24",
        clientPoolCidr: "10.66.66.0/24",
        publicEndpoint: "vpn.example.com",
        dnsText: "1.1.1.1",
        mtu: "1420",
        privateKey: "",
      }),
    ).toBeNull();

    // Hub mode peer with autoGenerateKeys does not require manual publicKey
    expect(
      validateWgPeerFormDraft({
        name: "iPhone-16",
        autoGenerateKeys: true,
        publicKey: "",
        presharedKey: "",
        allowedIpsText: "",
        endpoint: "",
        persistentKeepaliveSec: "25",
        isHubMode: true,
        isEditing: false,
      }),
    ).toBeNull();

    // Site-to-site peer requires valid publicKey and AllowedIPs
    expect(
      validateWgPeerFormDraft({
        name: "Branch-Gateway",
        autoGenerateKeys: false,
        publicKey: "invalid",
        presharedKey: "",
        allowedIpsText: "192.168.20.0/24",
        endpoint: "198.51.100.2:51820",
        persistentKeepaliveSec: "25",
        isHubMode: false,
        isEditing: false,
      }),
    ).toBe("errInvalidWgPublicKey");

    expect(validateDiagnoseInput({ mode: "tcp", target: "10.66.66.2", port: "" })).toBe(
      "errDiagnosePortRequired",
    );
    expect(validateDiagnoseInput({ mode: "ping", target: "10.66.66.2", port: "" })).toBeNull();
  });
});

describe("Bilingual Dictionary (zh-CN / en-US) Completeness & Hot Switching", () => {
  it("contains non-empty zh-CN and en-US entries with matching placeholders for every key", () => {
    const extractPlaceholders = (str: string) =>
      [...str.matchAll(/\{(\w+)\}/g)].map((m) => m[1]).sort();

    for (const [key, entry] of Object.entries(NETWORK_DICTIONARY)) {
      expect(entry["zh-CN"].trim().length, `zh-CN empty for ${key}`).toBeGreaterThan(0);
      expect(entry["en-US"].trim().length, `en-US empty for ${key}`).toBeGreaterThan(0);
      expect(extractPlaceholders(entry["zh-CN"]), `Placeholder mismatch on ${key}`).toEqual(
        extractPlaceholders(entry["en-US"]),
      );
    }
  });

  it("switches translator and EnumTag dictionaries reactively between zh-CN and en-US", async () => {
    setDesktopLocale("en-US");
    expect(t("navWireGuard")).toBe("WireGuard VPN");
    expect(formatPersistenceBackendLabel("network-manager")).toBe("NetworkManager");
    expect(formatInterfaceKindLabel("physical")).toBe("Physical");
    expect(formatWireGuardModeLabel("hub")).toBe("Hub Gateway");
    const enDict = await createNetworkEnumDictionaries("en-US").get("peerStatus");
    expect(enDict.items.find((i) => i.value === "online")?.label).toBe("Online");

    setDesktopLocale("zh-CN");
    expect(t("navWireGuard")).toBe("WireGuard 组网");
    expect(formatInterfaceKindLabel("physical")).toBe("物理网卡");
    expect(formatWireGuardModeLabel("hub")).toBe("Hub 接入网关");
    const zhDict = await createNetworkEnumDictionaries("zh-CN").get("peerStatus");
    expect(zhDict.items.find((i) => i.value === "online")?.label).toBe("在线");
  });
});

describe("Module State Logic: Rollback Countdown, Interface Filter, Sudo & API Client", () => {
  it("tracks 30-second anti-lockout rollback countdown and expiration accurately", () => {
    const now = 1_700_000_000_000;
    const idle = createIdleCountdown();
    expect(idle.open).toBe(false);

    const active = syncCountdownFromPendingRollback(
      {
        rollbackToken: "rb-token-123",
        reason: "eth0 static IP change",
        expiresAtUnixMs: now + 24_000,
        remainingSeconds: 24,
      },
      null,
      now,
    );
    expect(active.open).toBe(true);
    expect(active.rollbackToken).toBe("rb-token-123");
    expect(active.remainingSeconds).toBe(24);
    expect(computeCountdownProgress(active)).toBeCloseTo(24 / 30, 3);

    const ticked = tickCountdown(active, now + 14_000);
    expect(ticked.remainingSeconds).toBe(10);
    expect(ticked.expired).toBe(false);

    const expired = tickCountdown(active, now + 25_000);
    expect(expired.remainingSeconds).toBe(0);
    expect(expired.expired).toBe(true);
  });

  it("hides transient container veth* interfaces unless toggled on", () => {
    const makeIface = (name: string, kind: string, ip: string): HostInterfaceSnapshot => ({
      name,
      kind,
      operState: "UP",
      isUp: true,
      carrier: true,
      mtu: 1500,
      ipv4Addresses: ip ? [ip] : [],
      ipv6Addresses: [],
      dnsServers: [],
      rxBytes: 0,
      txBytes: 0,
      rxPackets: 0,
      txPackets: 0,
      rxErrors: 0,
      txErrors: 0,
      rxDropped: 0,
      txDropped: 0,
      persistenceBackend: "systemd-networkd",
      ipv4Mode: "static",
      isManagementInterface: name === "eth0",
    });

    const list = [
      makeIface("eth0", "physical", "192.168.1.10/24"),
      makeIface("wg0", "wireguard", "10.66.66.1/24"),
      makeIface("veth9a12b", "veth", ""),
    ];

    expect(
      filterVisibleInterfaces(list, { search: "", showTransientVeth: false }).map((i) => i.name),
    ).toEqual(["eth0", "wg0"]);
    expect(
      filterVisibleInterfaces(list, { search: "", showTransientVeth: true }).map((i) => i.name),
    ).toEqual(["eth0", "wg0", "veth9a12b"]);
    expect(
      filterVisibleInterfaces(list, { search: "10.66.66", showTransientVeth: true }).map(
        (i) => i.name,
      ),
    ).toEqual(["wg0"]);
  });

  it("auto-elevates Sudo and retries on 403 sudo_elevation_required", async () => {
    let elevated = true;
    const requestElevation = vi.fn(async (): Promise<DesktopSudoStatus> => {
      elevated = true;
      return {
        isSuperAdmin: true,
        allowSudo: true,
        requireMfa: false,
        hostAgentConnected: true,
        elevated: true,
        remainingSeconds: 300,
        elevatedUntil: new Date(Date.now() + 300_000).toISOString(),
      };
    });

    let calls = 0;
    const result = await executeWithSudoAutoElevation({
      isCurrentlyElevated: () => elevated,
      requestElevation,
      reason: "Apply NIC",
      operation: async () => {
        calls += 1;
        if (calls === 1) {
          elevated = false;
          throw Object.assign(new Error("Sudo elevation required"), {
            status: 403,
            code: "sudo_elevation_required",
          });
        }
        return "applied-ok";
      },
    });

    expect(result).toBe("applied-ok");
    expect(calls).toBe(2);
    expect(requestElevation).toHaveBeenCalledTimes(1);
    expect(
      computeSudoRemainingSeconds(
        {
          isSuperAdmin: true,
          allowSudo: true,
          requireMfa: false,
          hostAgentConnected: true,
          elevated: true,
          remainingSeconds: 120,
          elevatedUntil: null,
        },
        Date.now(),
      ),
    ).toBe(120);
  });

  it("maps REST API paths, query params, and import warnings accurately", async () => {
    const sampleOverview: NetworkOverview = {
      hostAgentConnected: true,
      caller: { username: "admin", isAdmin: true, sudoActive: true },
      primaryPersistenceBackend: "netplan",
      managementInterfaces: ["eth0"],
      pendingRollback: null,
      interfaces: [],
      wireGuardProfiles: [],
      routes: [],
      dnsServers: ["1.1.1.1"],
      sampledAtMs: 1_700_000_000_000,
    };

    const calls: Array<{ method: string; path: string; body?: unknown; query?: unknown }> = [];
    const fakeClient = {
      appBackend: {
        getJson: vi.fn(async (path: string) => {
          calls.push({ method: "GET", path });
          if (path.endsWith("/client-config")) {
            return { fileName: "phone.conf", configText: SAMPLE_WG_CLIENT_CONF, canRenderQr: true };
          }
          return sampleOverview;
        }),
        postJson: vi.fn(async (path: string, body?: unknown) => {
          calls.push({ method: "POST", path, body });
          if (path.endsWith("/import")) {
            return { overview: sampleOverview, warnings: ["Stripped PostUp script"] };
          }
          if (path.endsWith("/peers")) {
            return {
              overview: sampleOverview,
              peerId: "p-1",
              clientConfigText: SAMPLE_WG_CLIENT_CONF,
              fileName: "phone.conf",
            };
          }
          return sampleOverview;
        }),
        putJson: vi.fn(async (path: string, body?: unknown) => {
          calls.push({ method: "PUT", path, body });
          return sampleOverview;
        }),
        deleteJson: vi.fn(async (path: string, opts?: { query?: unknown }) => {
          calls.push({ method: "DELETE", path, query: opts?.query });
          return sampleOverview;
        }),
      },
    } as unknown as HostNetworkDesktopClient;

    const api = createHostNetworkApi(fakeClient);
    await api.getOverview();
    await api.toggleWireGuardInterface("wg-1", true, 3);
    const imp = await api.importWireGuardConfig("new", {
      interfaceName: "wg0",
      displayName: "Imported",
      configText: SAMPLE_WG_CLIENT_CONF,
      enabled: true,
    });
    expect(imp.warnings).toEqual(["Stripped PostUp script"]);
    await api.deleteWireGuardInterface("wg-1", 4);
    const cfg = await api.getWireGuardClientConfig("wg-1", "p-1");
    expect(cfg.canRenderQr).toBe(true);

    expect(calls.map((c) => `${c.method} ${c.path}`)).toEqual([
      "GET /overview",
      "POST /wireguard/interfaces/wg-1/toggle",
      "POST /wireguard/interfaces/new/import",
      "DELETE /wireguard/interfaces/wg-1",
      "GET /wireguard/interfaces/wg-1/peers/p-1/client-config",
    ]);
    expect(calls[3]?.query).toEqual({ version: 4 });
  });
});
