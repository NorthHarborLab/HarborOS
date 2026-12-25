import { harborEnv } from "@harbor/app-sdk/svelte";
import { HarborApiError } from "./api";

async function requestJson<T>(path: string, init?: RequestInit): Promise<T> {
  const headers = new Headers(init?.headers);
  headers.set("Accept", "application/json");
  headers.set("Accept-Language", harborEnv.locale);
  if (init?.body !== undefined && !headers.has("Content-Type")) {
    headers.set("Content-Type", "application/json");
  }

  const resp = await fetch(path, {
    ...init,
    credentials: "include",
    headers,
  });

  if (resp.status === 204) {
    return undefined as T;
  }

  const text = await resp.text();
  let parsed: unknown = null;
  if (text) {
    try {
      parsed = JSON.parse(text);
    } catch {
      parsed = null;
    }
  }

  if (!resp.ok) {
    const err = parsed as { code?: string; message?: string } | null;
    throw new HarborApiError(
      resp.status,
      err?.code ?? `http_${resp.status}`,
      err?.message ?? `HTTP ${resp.status}`,
    );
  }

  return parsed as T;
}

// Terminal & SSH Profiles
export interface SshProfileDto {
  readonly id: string;
  readonly name: string;
  readonly host: string;
  readonly port: number;
  readonly username: string;
  readonly authKind: string;
  readonly secretKeyRef: string | null;
  readonly defaultDirectory: string;
  readonly updatedAtMs: number;
}

export interface SshProfileInput {
  readonly name: string;
  readonly host: string;
  readonly port: number;
  readonly username: string;
  readonly authKind: string;
  readonly secretKeyRef: string | null;
  readonly defaultDirectory: string;
}

export interface TerminalTicketDto {
  readonly ticket: string;
  readonly wsPath: string;
  readonly targetLabel: string;
}

export interface TerminalWsFrame {
  readonly type: "input" | "output" | "exit" | "error" | "ready";
  readonly data: string;
  readonly exitCode?: number | null;
}

// Firewall & 30s Rollback
export interface FirewallRuleDto {
  readonly id: string;
  readonly priority: number;
  readonly direction: string;
  readonly action: string;
  readonly protocol: string;
  readonly portRange: string;
  readonly sourceCidr: string;
  readonly comment: string;
  readonly enabled: boolean;
  readonly summaryZh: string;
  readonly summaryEn: string;
  readonly updatedAtMs: number;
}

export interface FirewallRuleInput {
  readonly priority: number;
  readonly direction: string;
  readonly action: string;
  readonly protocol: string;
  readonly portRange: string;
  readonly sourceCidr: string;
  readonly comment: string;
  readonly enabled: boolean;
}

export interface FirewallPendingDto {
  readonly changeId: string;
  readonly expiresAtMs: number;
  readonly remainingSeconds: number;
}

export interface FirewallStateDto {
  readonly defaultInputPolicy: string;
  readonly protectedPorts: readonly number[];
  readonly rules: readonly FirewallRuleDto[];
  readonly liveBackend: string;
  readonly generatedRuleset: string;
  readonly pendingConfirmation: FirewallPendingDto | null;
}

// Gateway
export interface GatewayRouteDto {
  readonly id: string;
  readonly name: string;
  readonly domain: string;
  readonly pathPrefix: string;
  readonly upstreamUrl: string;
  readonly tlsMode: string;
  readonly certSecretRef: string | null;
  readonly preserveHost: boolean;
  readonly websocketEnabled: boolean;
  readonly enabled: boolean;
  readonly lastHealthStatus: string | null;
  readonly lastCheckedAtMs: number | null;
  readonly updatedAtMs: number;
}

export interface GatewayRouteInput {
  readonly name: string;
  readonly domain: string;
  readonly pathPrefix: string;
  readonly upstreamUrl: string;
  readonly tlsMode: string;
  readonly certSecretRef: string | null;
  readonly preserveHost: boolean;
  readonly websocketEnabled: boolean;
  readonly enabled: boolean;
}

export interface GatewayProbeResultDto {
  readonly id: string;
  readonly healthy: boolean;
  readonly statusCode: number;
  readonly latencyMs: number;
  readonly detail: string;
}

export interface GatewayConfigPreviewDto {
  readonly engine: string;
  readonly configText: string;
}

// Backup
export interface BackupRecordDto {
  readonly id: string;
  readonly name: string;
  readonly includeDatabases: boolean;
  readonly includeWorkspace: boolean;
  readonly fileName: string;
  readonly sizeBytes: number;
  readonly sha256Hex: string;
  readonly customPassphrase: boolean;
  readonly createdBy: string;
  readonly createdAtMs: number;
}

export interface BackupVerifyResultDto {
  readonly id: string;
  readonly valid: boolean;
  readonly sha256Hex: string;
  readonly entries: readonly string[];
  readonly detail: string;
}

// Disks, SMART, LUKS2 & MD RAID
export interface HostBlockDeviceIdentity {
  readonly devicePath: string;
  readonly kernelName: string;
  readonly major: number;
  readonly minor: number;
  readonly diskSequence: number | null;
  readonly sizeBytes: number;
  readonly model: string | null;
  readonly serial: string | null;
  readonly wwn: string | null;
  readonly partitionTableUuid: string | null;
  readonly partitionUuid: string | null;
  readonly fileSystemUuid: string | null;
  readonly stableDeviceLink: string | null;
}

export interface HostDiskMountUsage {
  readonly mountId: number;
  readonly mountPoint: string;
  readonly mountSource: string;
  readonly fileSystemType: string;
  readonly isReadOnly: boolean;
  readonly totalBytes: number;
  readonly usedBytes: number;
  readonly availableBytes: number;
  readonly usagePercent: number;
  readonly isManagedFstab: boolean;
}

export interface HostDiskFreeRegion {
  readonly startBytes: number;
  readonly lengthBytes: number;
  readonly alignedStartBytes: number;
  readonly alignedLengthBytes: number;
}

export interface HostBlockNodeSnapshot {
  readonly identity: HostBlockDeviceIdentity;
  readonly nodeType: string;
  readonly transport: string | null;
  readonly vendor: string | null;
  readonly model: string | null;
  readonly serial: string | null;
  readonly sizeBytes: number;
  readonly logicalSectorBytes: number;
  readonly physicalSectorBytes: number;
  readonly isRotational: boolean;
  readonly isReadOnly: boolean;
  readonly isRemovable: boolean;
  readonly partitionTableType: string | null;
  readonly partitionNumber: number | null;
  readonly fileSystemType: string | null;
  readonly fileSystemLabel: string | null;
  readonly safetyState: string | number;
  readonly protectionReasons: readonly string[];
  readonly mounts: readonly HostDiskMountUsage[];
  readonly freeRegions: readonly HostDiskFreeRegion[];
  readonly children: readonly HostBlockNodeSnapshot[];
}

export interface HostMdRaidMemberSnapshot {
  readonly devicePath: string;
  readonly role: string;
  readonly slot: number | null;
  readonly state: string;
}

export interface HostMdRaidArraySnapshot {
  readonly mdDevicePath: string;
  readonly name: string;
  readonly raidLevel: string;
  readonly arrayState: string;
  readonly syncAction: string | null;
  readonly syncPercent: number | null;
  readonly activeDevices: number;
  readonly totalDevices: number;
  readonly failedDevices: number;
  readonly spareDevices: number;
  readonly arrayUuid: string | null;
  readonly sizeBytes: number;
  readonly isManagedMdadmConf: boolean;
  readonly safetyState: string | number;
  readonly members: readonly HostMdRaidMemberSnapshot[];
}

export interface HostLuksVolumeSnapshot {
  readonly backingDevicePath: string;
  readonly luksUuid: string;
  readonly version: string;
  readonly cipher: string | null;
  readonly isUnlocked: boolean;
  readonly mapperName: string | null;
  readonly mapperDevicePath: string | null;
  readonly isManagedCrypttab: boolean;
  readonly safetyState: string | number;
}

export interface HostDiskToolCapabilities {
  readonly hostAgentConnected: boolean;
  readonly sfdiskAvailable: boolean;
  readonly blkidAvailable: boolean;
  readonly mkfsExt4Available: boolean;
  readonly mkfsXfsAvailable: boolean;
  readonly mdadmAvailable: boolean;
  readonly cryptsetupAvailable: boolean;
  readonly nvmeIoctlSupported: boolean;
  readonly sgIoSupported: boolean;
}

export interface HostStorageTopologySnapshot {
  readonly sampledAt: string;
  readonly capabilities: HostDiskToolCapabilities;
  readonly disks: readonly HostBlockNodeSnapshot[];
  readonly raidArrays: readonly HostMdRaidArraySnapshot[];
  readonly luksVolumes: readonly HostLuksVolumeSnapshot[];
}

export interface HostSmartRawAttribute {
  readonly attributeId: number | null;
  readonly name: string;
  readonly currentValue: number | null;
  readonly worstValue: number | null;
  readonly thresholdValue: number | null;
  readonly rawDecimal: string;
  readonly isPreFail: boolean;
}

export interface HostSmartDeviceReport {
  readonly devicePath: string;
  readonly skippedDueToStandby: boolean;
  readonly protocol: string;
  readonly powerState: string;
  readonly assessment: string | number;
  readonly assessmentReason: string;
  readonly model: string | null;
  readonly serial: string | null;
  readonly firmware: string | null;
  readonly capacityBytes: number;
  readonly temperatureCelsius: number | null;
  readonly availableSparePercent: number | null;
  readonly lifeUsedPercent: number | null;
  readonly powerOnHours: number | null;
  readonly powerCycleCount: number | null;
  readonly unsafeShutdownCount: number | null;
  readonly reallocatedSectors: number | null;
  readonly pendingSectors: number | null;
  readonly uncorrectableErrors: number | null;
  readonly sampledAt: string;
  readonly attributes: readonly HostSmartRawAttribute[];
}

export interface HostDiskOperationExecutionResult {
  readonly operationId: string;
  readonly kind: string | number;
  readonly state: string | number;
  readonly targetDevicePath: string;
  readonly summary: string;
  readonly errorCode: string | null;
  readonly errorMessage: string | null;
  readonly startedAt: string;
  readonly completedAt: string | null;
}

export const m2cApi = {
  // Terminal & SSH Profiles
  listSshProfiles: () => requestJson<{ items: SshProfileDto[] }>("/api/system/terminal/profiles"),
  createSshProfile: (input: SshProfileInput) =>
    requestJson<SshProfileDto>("/api/system/terminal/profiles", {
      method: "POST",
      body: JSON.stringify(input),
    }),
  updateSshProfile: (id: string, input: SshProfileInput) =>
    requestJson<SshProfileDto>(`/api/system/terminal/profiles/${encodeURIComponent(id)}`, {
      method: "PUT",
      body: JSON.stringify(input),
    }),
  deleteSshProfile: (id: string) =>
    requestJson<void>(`/api/system/terminal/profiles/${encodeURIComponent(id)}`, {
      method: "DELETE",
    }),
  issueTerminalTicket: (profileId: string | null = null, cols = 100, rows = 28) =>
    requestJson<TerminalTicketDto>("/api/system/terminal/ticket", {
      method: "POST",
      body: JSON.stringify({ profileId, cols, rows }),
    }),

  // Firewall & 30s Auto-Rollback
  getFirewallState: () => requestJson<FirewallStateDto>("/api/system/host/firewall"),
  createFirewallRule: (input: FirewallRuleInput) =>
    requestJson<FirewallRuleDto>("/api/system/host/firewall/rules", {
      method: "POST",
      body: JSON.stringify(input),
    }),
  updateFirewallRule: (id: string, input: FirewallRuleInput) =>
    requestJson<FirewallRuleDto>(`/api/system/host/firewall/rules/${encodeURIComponent(id)}`, {
      method: "PUT",
      body: JSON.stringify(input),
    }),
  deleteFirewallRule: (id: string) =>
    requestJson<void>(`/api/system/host/firewall/rules/${encodeURIComponent(id)}`, {
      method: "DELETE",
    }),
  applyFirewall: (defaultInputPolicy = "ACCEPT") =>
    requestJson<FirewallStateDto>("/api/system/host/firewall/apply", {
      method: "POST",
      body: JSON.stringify({ defaultInputPolicy }),
    }),
  confirmFirewall: () =>
    requestJson<FirewallStateDto>("/api/system/host/firewall/confirm", {
      method: "POST",
    }),
  rollbackFirewall: () =>
    requestJson<FirewallStateDto>("/api/system/host/firewall/rollback", {
      method: "POST",
    }),

  // Gateway
  listGatewayRoutes: () =>
    requestJson<{ items: GatewayRouteDto[] }>("/api/system/gateway/routes"),
  createGatewayRoute: (input: GatewayRouteInput) =>
    requestJson<GatewayRouteDto>("/api/system/gateway/routes", {
      method: "POST",
      body: JSON.stringify(input),
    }),
  updateGatewayRoute: (id: string, input: GatewayRouteInput) =>
    requestJson<GatewayRouteDto>(`/api/system/gateway/routes/${encodeURIComponent(id)}`, {
      method: "PUT",
      body: JSON.stringify(input),
    }),
  deleteGatewayRoute: (id: string) =>
    requestJson<void>(`/api/system/gateway/routes/${encodeURIComponent(id)}`, {
      method: "DELETE",
    }),
  probeGatewayRoute: (id: string) =>
    requestJson<GatewayProbeResultDto>(
      `/api/system/gateway/routes/${encodeURIComponent(id)}/probe`,
      { method: "POST" },
    ),
  previewGatewayConfig: (engine: "caddy" | "nginx") =>
    requestJson<GatewayConfigPreviewDto>(`/api/system/gateway/config-preview?engine=${engine}`),

  // Backup
  listBackups: () => requestJson<{ items: BackupRecordDto[] }>("/api/system/backups"),
  createBackup: (input: {
    name: string;
    includeDatabases: boolean;
    includeWorkspace: boolean;
    passphrase?: string | null;
  }) =>
    requestJson<BackupRecordDto>("/api/system/backups", {
      method: "POST",
      body: JSON.stringify(input),
    }),
  verifyBackup: (id: string, passphrase?: string | null) =>
    requestJson<BackupVerifyResultDto>(`/api/system/backups/${encodeURIComponent(id)}/verify`, {
      method: "POST",
      body: JSON.stringify({ passphrase: passphrase ?? null }),
    }),
  downloadBackupUrl: (id: string) => `/api/system/backups/${encodeURIComponent(id)}/download`,
  deleteBackup: (id: string) =>
    requestJson<void>(`/api/system/backups/${encodeURIComponent(id)}`, {
      method: "DELETE",
    }),

  // Disks, SMART, LUKS2 & MD RAID
  getDiskTopology: () =>
    requestJson<HostStorageTopologySnapshot>("/api/system/host/disks/topology"),
  getDiskSmart: (devicePath?: string, includeStandby = false) => {
    const qs = new URLSearchParams({ includeStandby: String(includeStandby) });
    if (devicePath) qs.set("devicePath", devicePath);
    return requestJson<{ items: HostSmartDeviceReport[] }>(
      `/api/system/host/disks/smart?${qs.toString()}`,
    );
  },
  getDiskJournal: () =>
    requestJson<{ items: HostDiskOperationExecutionResult[] }>(
      "/api/system/host/disks/operations/journal",
    ),
  previewDiskOperation: (payload: Record<string, unknown>) =>
    requestJson<Record<string, unknown>>("/api/system/host/disks/operations/preview", {
      method: "POST",
      body: JSON.stringify(payload),
    }),
  submitDiskOperation: (payload: Record<string, unknown>) =>
    requestJson<HostDiskOperationExecutionResult>("/api/system/host/disks/operations/submit", {
      method: "POST",
      body: JSON.stringify(payload),
    }),
};
