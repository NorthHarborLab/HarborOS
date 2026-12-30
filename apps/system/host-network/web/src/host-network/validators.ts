import type { DiagnoseMode, HostInterfaceSnapshot, WireGuardMode } from "./types";

const BASE64_32B_PATTERN = /^[A-Za-z0-9+/]{43}=$/;
const WG_IFACE_NAME_PATTERN = /^wg[a-zA-Z0-9_-]{0,13}$/;
const RFC_HOSTNAME_LABEL_PATTERN = /^(?!-)[A-Za-z0-9-]{1,63}(?<!-)$/;

/** Splits comma, semicolon, whitespace, or newline-delimited input into trimmed unique tokens. */
export function splitTokenList(raw: string): string[] {
  const seen = new Set<string>();
  const result: string[] = [];
  for (const part of raw.split(/[\s,;]+/)) {
    const trimmed = part.trim();
    if (trimmed && !seen.has(trimmed)) {
      seen.add(trimmed);
      result.push(trimmed);
    }
  }
  return result;
}

export function isValidIpv4(value: string): boolean {
  const trimmed = value.trim();
  const parts = trimmed.split(".");
  if (parts.length !== 4) return false;
  for (const part of parts) {
    if (!/^(?:0|[1-9]\d{0,2})$/.test(part)) return false;
    const num = Number(part);
    if (num < 0 || num > 255) return false;
  }
  return true;
}

export function isValidIpv4Cidr(value: string): boolean {
  const trimmed = value.trim();
  const slash = trimmed.indexOf("/");
  if (slash <= 0 || slash !== trimmed.lastIndexOf("/")) return false;
  const ip = trimmed.slice(0, slash);
  const prefixText = trimmed.slice(slash + 1);
  if (!isValidIpv4(ip) || !/^(?:0|[1-9]\d?)$/.test(prefixText)) return false;
  const prefix = Number(prefixText);
  return prefix >= 0 && prefix <= 32;
}

export function isValidIpv6(value: string): boolean {
  const trimmed = value.trim();
  if (!trimmed || trimmed.includes("/") || trimmed.includes("%")) return false;
  if (trimmed.includes(":::")) return false;

  const doubleColonParts = trimmed.split("::");
  if (doubleColonParts.length > 2) return false;

  const parseGroups = (segment: string): { count: number; ok: boolean } => {
    if (!segment) return { count: 0, ok: true };
    const tokens = segment.split(":");
    let count = 0;
    for (let i = 0; i < tokens.length; i += 1) {
      const token = tokens[i]!;
      if (i === tokens.length - 1 && token.includes(".")) {
        if (!isValidIpv4(token)) return { count: 0, ok: false };
        count += 2;
      } else {
        if (!/^[0-9a-fA-F]{1,4}$/.test(token)) return { count: 0, ok: false };
        count += 1;
      }
    }
    return { count, ok: true };
  };

  if (doubleColonParts.length === 1) {
    const parsed = parseGroups(doubleColonParts[0]!);
    return parsed.ok && parsed.count === 8;
  }

  const left = parseGroups(doubleColonParts[0]!);
  const right = parseGroups(doubleColonParts[1]!);
  return left.ok && right.ok && left.count + right.count < 8;
}

export function isValidIpv6Cidr(value: string): boolean {
  const trimmed = value.trim();
  const slash = trimmed.indexOf("/");
  if (slash <= 0 || slash !== trimmed.lastIndexOf("/")) return false;
  const ip = trimmed.slice(0, slash);
  const prefixText = trimmed.slice(slash + 1);
  if (!isValidIpv6(ip) || !/^(?:0|[1-9]\d{0,2})$/.test(prefixText)) return false;
  const prefix = Number(prefixText);
  return prefix >= 0 && prefix <= 128;
}

export function isValidIpAddress(value: string): boolean {
  return isValidIpv4(value) || isValidIpv6(value);
}

export function isValidIpCidr(value: string): boolean {
  return isValidIpv4Cidr(value) || isValidIpv6Cidr(value);
}

function base64CharIndex(ch: string): number {
  const code = ch.charCodeAt(0);
  if (code >= 65 && code <= 90) return code - 65;
  if (code >= 97 && code <= 122) return code - 97 + 26;
  if (code >= 48 && code <= 57) return code - 48 + 52;
  if (ch === "+") return 62;
  if (ch === "/") return 63;
  return -1;
}

/** Validates a 32-byte Base64-encoded WireGuard X25519 public/private/preshared key (44 chars). */
export function isValidWireGuardKey(value: string): boolean {
  const trimmed = value.trim();
  if (!BASE64_32B_PATTERN.test(trimmed)) return false;
  const char42Val = base64CharIndex(trimmed[42]!);
  // 43 sextets = 258 bits; for exact 256-bit (32-byte) canonical Base64, trailing 2 bits must be 0.
  return char42Val >= 0 && (char42Val & 0x03) === 0;
}

/** Validates WireGuard virtual interface name (`^wg[a-zA-Z0-9_-]{0,13}$`). */
export function isValidWireGuardInterfaceName(value: string): boolean {
  return WG_IFACE_NAME_PATTERN.test(value.trim());
}

export function isValidPort(value: number | string): boolean {
  const text = typeof value === "number" ? String(value) : value.trim();
  if (!/^[1-9]\d{0,4}$/.test(text)) return false;
  const num = Number(text);
  return Number.isInteger(num) && num >= 1 && num <= 65535;
}

export function isValidMtu(value: number | string, minMtu = 576, maxMtu = 9216): boolean {
  const text = typeof value === "number" ? String(value) : value.trim();
  if (!/^[1-9]\d{2,3}$/.test(text)) return false;
  const num = Number(text);
  return Number.isInteger(num) && num >= minMtu && num <= maxMtu;
}

export function isValidHostname(value: string): boolean {
  const trimmed = value.trim();
  if (!trimmed || trimmed.length > 253) return false;
  if (isValidIpAddress(trimmed)) return false;
  const normalized = trimmed.endsWith(".") ? trimmed.slice(0, -1) : trimmed;
  if (!normalized) return false;
  const labels = normalized.split(".");
  for (const label of labels) {
    if (!RFC_HOSTNAME_LABEL_PATTERN.test(label)) return false;
  }
  const lastLabel = labels[labels.length - 1]!;
  if (/^\d+$/.test(lastLabel)) return false;
  return true;
}

export function isValidHostOrIp(value: string): boolean {
  const trimmed = value.trim();
  return isValidIpAddress(trimmed) || isValidHostname(trimmed);
}

/** Validates WireGuard endpoint `host:port`, `ipv4:port`, or `[ipv6]:port`. */
export function isValidEndpoint(value: string): boolean {
  const trimmed = value.trim();
  if (!trimmed) return false;
  if (trimmed.startsWith("[")) {
    const closeIdx = trimmed.indexOf("]:");
    if (closeIdx <= 1) return false;
    const ipv6 = trimmed.slice(1, closeIdx);
    const port = trimmed.slice(closeIdx + 2);
    return isValidIpv6(ipv6) && isValidPort(port);
  }
  const colonIdx = trimmed.lastIndexOf(":");
  if (colonIdx <= 0 || colonIdx !== trimmed.indexOf(":")) return false;
  const host = trimmed.slice(0, colonIdx);
  const port = trimmed.slice(colonIdx + 1);
  return (isValidIpv4(host) || isValidHostname(host)) && isValidPort(port);
}

/** Determines whether an interface is a transient container/virtual veth pair hidden by default. */
export function isTransientContainerInterface(
  iface: Pick<HostInterfaceSnapshot, "name" | "kind">,
): boolean {
  const lower = iface.name.toLowerCase();
  if (iface.kind === "veth") return true;
  return (
    lower.startsWith("veth") ||
    lower.startsWith("cali") ||
    lower.startsWith("flannel") ||
    lower.startsWith("cni")
  );
}

export function filterVisibleInterfaces(
  interfaces: readonly HostInterfaceSnapshot[],
  options: { search: string; showTransientVeth: boolean },
): HostInterfaceSnapshot[] {
  const kw = options.search.trim().toLowerCase();
  return interfaces.filter((iface) => {
    if (!options.showTransientVeth && isTransientContainerInterface(iface)) {
      return false;
    }
    if (!kw) return true;
    const fields = [
      iface.name,
      iface.kind,
      iface.operState,
      iface.macAddress ?? "",
      iface.persistenceBackend,
      iface.gatewayIpv4 ?? "",
      iface.gatewayIpv6 ?? "",
      ...iface.ipv4Addresses,
      ...iface.ipv6Addresses,
      ...iface.dnsServers,
    ];
    return fields.some((f) => f.toLowerCase().includes(kw));
  });
}

export type ValidationErrorKey =
  | "errInvalidMtu"
  | "errStaticIpv4Required"
  | "errInvalidIpv4Cidr"
  | "errInvalidGatewayIpv4"
  | "errStaticIpv6Required"
  | "errInvalidIpv6Cidr"
  | "errInvalidGatewayIpv6"
  | "errInvalidDnsIp"
  | "errManagementDisableBlocked"
  | "errInvalidWgInterfaceName"
  | "errDisplayNameRequired"
  | "errInvalidListenPort"
  | "errWgAddressesRequired"
  | "errInvalidIpCidr"
  | "errInvalidClientPoolCidr"
  | "errInvalidPublicEndpoint"
  | "errInvalidWgPrivateKey"
  | "errPeerNameRequired"
  | "errInvalidWgPublicKey"
  | "errInvalidWgPresharedKey"
  | "errAllowedIpsRequired"
  | "errInvalidEndpoint"
  | "errInvalidKeepalive"
  | "errDiagnoseTargetInvalid"
  | "errDiagnosePortRequired";

export interface NicFormDraft {
  isUp: boolean;
  mtu: string;
  ipv4Mode: "dhcp" | "static";
  staticIpv4Text: string;
  gatewayIpv4: string;
  ipv6Mode: "auto" | "static" | "disabled";
  staticIpv6Text: string;
  gatewayIpv6: string;
  dnsText: string;
  isSoleManagementInterface?: boolean;
}

export function validateNicFormDraft(draft: NicFormDraft): ValidationErrorKey | null {
  if (!draft.isUp && draft.isSoleManagementInterface) {
    return "errManagementDisableBlocked";
  }
  const minMtu = draft.ipv6Mode !== "disabled" ? 1280 : 576;
  if (!isValidMtu(draft.mtu, minMtu, 9216)) {
    return "errInvalidMtu";
  }
  if (draft.ipv4Mode === "static") {
    const cidrs = splitTokenList(draft.staticIpv4Text);
    if (cidrs.length === 0) return "errStaticIpv4Required";
    if (!cidrs.every(isValidIpv4Cidr)) return "errInvalidIpv4Cidr";
    if (draft.gatewayIpv4.trim() && !isValidIpv4(draft.gatewayIpv4)) {
      return "errInvalidGatewayIpv4";
    }
  }
  if (draft.ipv6Mode === "static") {
    const cidrs = splitTokenList(draft.staticIpv6Text);
    if (cidrs.length === 0) return "errStaticIpv6Required";
    if (!cidrs.every(isValidIpv6Cidr)) return "errInvalidIpv6Cidr";
    if (draft.gatewayIpv6.trim() && !isValidIpv6(draft.gatewayIpv6)) {
      return "errInvalidGatewayIpv6";
    }
  }
  const dnsList = splitTokenList(draft.dnsText);
  if (!dnsList.every(isValidIpAddress)) {
    return "errInvalidDnsIp";
  }
  return null;
}

export interface WgInterfaceFormDraft {
  interfaceName: string;
  displayName: string;
  mode: WireGuardMode;
  listenPort: string;
  addressesText: string;
  clientPoolCidr: string;
  publicEndpoint: string;
  dnsText: string;
  mtu: string;
  privateKey: string;
}

export function validateWgInterfaceFormDraft(
  draft: WgInterfaceFormDraft,
): ValidationErrorKey | null {
  if (!isValidWireGuardInterfaceName(draft.interfaceName)) {
    return "errInvalidWgInterfaceName";
  }
  if (!draft.displayName.trim()) {
    return "errDisplayNameRequired";
  }
  if (draft.listenPort.trim() && !isValidPort(draft.listenPort)) {
    return "errInvalidListenPort";
  }
  if (draft.mode === "hub" && !draft.listenPort.trim()) {
    return "errInvalidListenPort";
  }
  const addresses = splitTokenList(draft.addressesText);
  if (addresses.length === 0) {
    return "errWgAddressesRequired";
  }
  if (!addresses.every(isValidIpCidr)) {
    return "errInvalidIpCidr";
  }
  if (
    draft.mode === "hub" &&
    draft.clientPoolCidr.trim() &&
    !isValidIpv4Cidr(draft.clientPoolCidr)
  ) {
    return "errInvalidClientPoolCidr";
  }
  if (draft.publicEndpoint.trim()) {
    const ep = draft.publicEndpoint.trim();
    if (!isValidHostOrIp(ep) && !isValidEndpoint(ep)) {
      return "errInvalidPublicEndpoint";
    }
  }
  if (draft.dnsText.trim()) {
    const dns = splitTokenList(draft.dnsText);
    if (!dns.every(isValidIpAddress)) return "errInvalidDnsIp";
  }
  if (draft.mtu.trim() && !isValidMtu(draft.mtu, 1280, 9000)) {
    return "errInvalidMtu";
  }
  if (draft.privateKey.trim() && !isValidWireGuardKey(draft.privateKey)) {
    return "errInvalidWgPrivateKey";
  }
  return null;
}

export interface WgPeerFormDraft {
  name: string;
  autoGenerateKeys: boolean;
  publicKey: string;
  presharedKey: string;
  allowedIpsText: string;
  endpoint: string;
  persistentKeepaliveSec: string;
  isHubMode: boolean;
  isEditing: boolean;
}

export function validateWgPeerFormDraft(draft: WgPeerFormDraft): ValidationErrorKey | null {
  if (!draft.name.trim()) {
    return "errPeerNameRequired";
  }
  const useAutoKeys = draft.isHubMode && !draft.isEditing && draft.autoGenerateKeys;
  if (!useAutoKeys && !isValidWireGuardKey(draft.publicKey)) {
    return "errInvalidWgPublicKey";
  }
  if (draft.presharedKey.trim() && !isValidWireGuardKey(draft.presharedKey)) {
    return "errInvalidWgPresharedKey";
  }
  if (!useAutoKeys) {
    const allowed = splitTokenList(draft.allowedIpsText);
    if (allowed.length === 0) return "errAllowedIpsRequired";
    if (!allowed.every(isValidIpCidr)) return "errInvalidIpCidr";
  } else if (draft.allowedIpsText.trim()) {
    const allowed = splitTokenList(draft.allowedIpsText);
    if (!allowed.every(isValidIpCidr)) return "errInvalidIpCidr";
  }
  if (draft.endpoint.trim() && !isValidEndpoint(draft.endpoint)) {
    return "errInvalidEndpoint";
  }
  if (draft.persistentKeepaliveSec.trim()) {
    const text = draft.persistentKeepaliveSec.trim();
    if (!/^(?:0|[1-9]\d{0,3})$/.test(text)) return "errInvalidKeepalive";
    const sec = Number(text);
    if (sec < 0 || sec > 3600) return "errInvalidKeepalive";
  }
  return null;
}

export function validateDiagnoseInput(draft: {
  mode: DiagnoseMode;
  target: string;
  port: string;
}): ValidationErrorKey | null {
  if (!isValidHostOrIp(draft.target)) {
    return "errDiagnoseTargetInvalid";
  }
  if (draft.mode === "tcp" && !isValidPort(draft.port)) {
    return "errDiagnosePortRequired";
  }
  return null;
}
