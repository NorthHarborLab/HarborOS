import type {
  DesktopHostPortExposure,
  DesktopHostPortIpFamily,
  DesktopHostPortItem,
  DesktopHostPortProtocol,
  DesktopHostPortTerminateProcessResult,
  DesktopHostPortsList,
  DesktopHostPortsSummary,
  DesktopPortPreviewTicket,
} from "@desktop/contracts";

function asRecord(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) {
    throw new Error("端口与本地预览响应格式无效");
  }
  return value as Record<string, unknown>;
}

function asString(value: unknown): string {
  if (typeof value !== "string") throw new Error("端口与本地预览响应字符串字段无效");
  return value;
}

function asNullableString(value: unknown): string | null {
  if (value === null || value === undefined) return null;
  return asString(value);
}

function asNumber(value: unknown): number {
  if (typeof value === "number" && Number.isFinite(value)) return value;
  if (typeof value === "string" && /^-?\d+(?:\.\d+)?$/.test(value)) return Number(value);
  throw new Error("端口与本地预览响应数值字段无效");
}

function asNullableNumber(value: unknown): number | null {
  if (value === null || value === undefined) return null;
  return asNumber(value);
}

function asBool(value: unknown): boolean {
  if (typeof value !== "boolean") throw new Error("端口与本地预览响应布尔字段无效");
  return value;
}

function parseProtocol(value: unknown): DesktopHostPortProtocol {
  const raw = asString(value).toLowerCase();
  if (raw === "tcp" || raw === "tcp6") return "tcp";
  if (raw === "udp" || raw === "udp6") return "udp";
  throw new Error(`未知端口协议: ${raw}`);
}

function parseIpFamily(value: unknown): DesktopHostPortIpFamily {
  const raw = asString(value).toLowerCase();
  if (raw === "ipv6" || raw === "v6" || raw === "tcp6" || raw === "udp6") return "ipv6";
  return "ipv4";
}

function parseExposure(value: unknown): DesktopHostPortExposure {
  const raw = asString(value).toLowerCase();
  if (raw === "loopback" || raw === "private" || raw === "public") return raw;
  throw new Error(`未知端口暴露级别: ${raw}`);
}

function parseHttpUrl(value: unknown, field: string): string {
  const raw = asString(value);
  const parsed = new URL(raw);
  if (parsed.protocol !== "http:" && parsed.protocol !== "https:") {
    throw new Error(`${field} 协议不受信任`);
  }
  return raw;
}

function parseSummary(value: unknown, items: DesktopHostPortItem[]): DesktopHostPortsSummary {
  if (!value || typeof value !== "object" || Array.isArray(value)) {
    return {
      total: items.length,
      tcpCount: items.filter((item) => item.protocol === "tcp").length,
      udpCount: items.filter((item) => item.protocol === "udp").length,
      publicCount: items.filter((item) => item.exposure === "public").length,
      loopbackCount: items.filter((item) => item.exposure === "loopback").length,
    };
  }
  const r = asRecord(value);
  return {
    total: asNumber(r.total),
    tcpCount: asNumber(r.tcpCount),
    udpCount: asNumber(r.udpCount),
    publicCount: asNumber(r.publicCount),
    loopbackCount: asNumber(r.loopbackCount),
  };
}

function parseHostPortItem(value: unknown): DesktopHostPortItem {
  const r = asRecord(value);
  return {
    key: asString(r.key),
    protocol: parseProtocol(r.protocol),
    localAddress: asString(r.localAddress),
    port: asNumber(r.port),
    ipFamily: parseIpFamily(r.ipFamily),
    state: asString(r.state),
    exposure: parseExposure(r.exposure),
    pid: asNullableNumber(r.pid),
    processName: asNullableString(r.processName),
    commandLine: asNullableString(r.commandLine),
    username: asNullableString(r.username),
    uid: asNullableNumber(r.uid),
    workingDirectory: asNullableString(r.workingDirectory),
    isProtected: r.isProtected === undefined ? false : asBool(r.isProtected),
    isMistyBerryPort: r.isMistyBerryPort === undefined ? false : asBool(r.isMistyBerryPort),
    canPreviewPort: r.canPreviewPort === undefined ? false : asBool(r.canPreviewPort),
    canTerminate: r.canTerminate === undefined ? false : asBool(r.canTerminate),
  };
}

export function parseHostPortsList(value: unknown): DesktopHostPortsList {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("端口监听列表无效");
  const items = r.items.map(parseHostPortItem);
  return {
    hostAgentConnected: asBool(r.hostAgentConnected),
    canPreview: r.canPreview === undefined ? false : asBool(r.canPreview),
    canManage: r.canManage === undefined ? false : asBool(r.canManage),
    allowSudo: r.allowSudo === undefined ? false : asBool(r.allowSudo),
    sudoElevated: r.sudoElevated === undefined ? false : asBool(r.sudoElevated),
    previewOrigin:
      typeof r.previewOrigin === "string" && r.previewOrigin
        ? new URL(parseHttpUrl(r.previewOrigin, "previewOrigin")).origin
        : "",
    summary: parseSummary(r.summary, items),
    items,
    total: r.total === undefined ? items.length : asNumber(r.total),
  };
}

export function parsePortPreviewTicket(value: unknown): DesktopPortPreviewTicket {
  const r = asRecord(value);
  return {
    port: asNumber(r.port),
    ticket: asString(r.ticket),
    bootstrapUrl: parseHttpUrl(r.bootstrapUrl, "bootstrapUrl"),
    previewOrigin: new URL(parseHttpUrl(r.previewOrigin, "previewOrigin")).origin,
    targetPath: asString(r.targetPath),
    expiresAt: asString(r.expiresAt),
  };
}

export function parseHostPortTerminateProcessResult(
  value: unknown,
): DesktopHostPortTerminateProcessResult {
  const r = asRecord(value);
  return {
    pid: asNumber(r.pid),
    signal: asString(r.signal),
    terminated: r.terminated !== undefined ? asBool(r.terminated) : asBool(r.ok),
  };
}
