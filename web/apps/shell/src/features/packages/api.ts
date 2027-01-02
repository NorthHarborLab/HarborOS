import type { DesktopFileHandlerDefinition, DesktopWidgetDefinition } from "@desktop/contracts";
import { request } from "../auth/api";

export interface AptDependencyStatusDto {
  package: string;
  minVersion?: string | null;
  installedVersion?: string | null;
  installed: boolean;
  satisfied: boolean;
  reason?: string | null;
}

export interface InstalledAppDto {
  appId: string;
  name: string;
  description: string;
  activeVersion: string;
  installedVersions: string[];
  icon: string;
  enabled: boolean;
  hasBackend: boolean;
  runtimeState: string;
  pid: number | null;
  activeRequests: number;
  idleTimeoutSeconds: number;
  lastActiveAtMs: number | null;
  publisherKeyId: string;
  publisherName: string;
  requestedCapabilities: string[];
  grantedCapabilities: string[];
  aptDependencies: AptDependencyStatusDto[];
  installedAtMs: number;
  updatedAtMs: number;
  widgets: DesktopWidgetDefinition[];
  fileHandlers: DesktopFileHandlerDefinition[];
  aptInstallLog?: string | null;
  isSystemPackage: boolean;
  canUninstall: boolean;
  factoryVersion?: string | null;
}

export interface StoreCatalogPackageDto {
  packageFileName: string;
  appId: string;
  name: string;
  description: string;
  version: string;
  icon: string;
  hasBackend: boolean;
  publisherKeyId: string;
  signatureTrusted: boolean;
  signatureVerified?: boolean;
  iconUrl?: string | null;
  capabilities: string[];
  aptDependencies: AptDependencyStatusDto[];
  installedVersion: string | null;
  sourceId: string;
  sourceName: string;
  downloadUrl: string | null;
  sizeBytes: number;
  sha256: string | null;
  widgets: DesktopWidgetDefinition[];
  fileHandlers: DesktopFileHandlerDefinition[];
  isSystemPackage?: boolean;
}

export interface TrustedPublisherDto {
  keyId: string;
  name: string;
  publicKeyPem: string;
  isBuiltin: boolean;
  createdAtMs: number;
}

export interface PackageSourceDto {
  id: string;
  name: string;
  kind: "local" | "http";
  url: string;
  enabled: boolean;
  isBuiltin: boolean;
  lastSyncedAtMs: number | null;
  lastError: string | null;
  packageCount: number;
  indexKeyId?: string | null;
  indexVerified: boolean;
  indexExpiresAtMs?: number | null;
  createdAtMs: number;
  updatedAtMs: number;
}

// Management endpoints are private to the Shell, outside the application SDK.
export type SourcePackageIdentity = Pick<
  StoreCatalogPackageDto,
  "sourceId" | "appId" | "version" | "publisherKeyId" | "sha256"
>;

export interface SourceDownloadDto {
  downloadedBytes: number;
  totalBytes: number;
  complete: boolean;
}

export interface AppStoreOverviewDto {
  installed: InstalledAppDto[];
  catalog: StoreCatalogPackageDto[];
  publishers: TrustedPublisherDto[];
  sources: PackageSourceDto[];
}

export interface MbpkgPreflightDto {
  appId: string;
  name: string;
  description: string;
  version: string;
  publisherKeyId: string;
  signatureTrusted: boolean;
  capabilities: string[];
  aptDependencies: AptDependencyStatusDto[];
  allAptSatisfied: boolean;
  isSystemPackage?: boolean;
  installedVersion?: string | null;
}

export function fileToBase64(file: File): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => {
      const result = String(reader.result ?? "");
      const idx = result.indexOf(",");
      resolve(idx >= 0 ? result.slice(idx + 1) : result);
    };
    reader.onerror = () => reject(new Error("读取软件包文件失败"));
    reader.readAsDataURL(file);
  });
}

export const packageStoreApi = {
  overview: () => request<AppStoreOverviewDto>("/api/system/apps/overview"),
  preflight: (contentBase64: string) =>
    request<MbpkgPreflightDto>("/api/system/apps/preflight", {
      method: "POST",
      body: JSON.stringify({ contentBase64 }),
    }),
  installUpload: (input: {
    fileName: string;
    contentBase64: string;
    allowDowngrade?: boolean;
    expectedUpdatedAtMs: number;
    grantedCapabilities: string[];
    autoInstallAptDependencies?: boolean;
  }) =>
    request<InstalledAppDto>("/api/system/apps/install", {
      method: "POST",
      body: JSON.stringify({
        fileName: input.fileName,
        contentBase64: input.contentBase64,
        allowDowngrade: input.allowDowngrade || undefined,
        expectedUpdatedAtMs: input.expectedUpdatedAtMs,
        grantedCapabilities: input.grantedCapabilities,
        autoInstallAptDependencies: input.autoInstallAptDependencies ?? true,
      }),
    }),
  downloadSource: (identity: SourcePackageIdentity, signal: AbortSignal) =>
    request<SourceDownloadDto>("/api/system/apps/download-source", {
      method: "POST",
      body: JSON.stringify({ ...identity, grantedCapabilities: [] }),
      signal,
    }),
  installSource: (
    input: SourcePackageIdentity & {
      allowDowngrade?: boolean;
      expectedUpdatedAtMs: number;
      grantedCapabilities: string[];
      autoInstallAptDependencies?: boolean;
    },
  ) =>
    request<InstalledAppDto>("/api/system/apps/install-source", {
      method: "POST",
      body: JSON.stringify({
        sourceId: input.sourceId,
        appId: input.appId,
        version: input.version,
        publisherKeyId: input.publisherKeyId,
        sha256: input.sha256 || undefined,
        allowDowngrade: input.allowDowngrade || undefined,
        expectedUpdatedAtMs: input.expectedUpdatedAtMs,
        grantedCapabilities: input.grantedCapabilities,
        autoInstallAptDependencies: input.autoInstallAptDependencies ?? true,
      }),
    }),
  updateApp: (appId: string, input: { enabled: boolean; grantedCapabilities: string[] }) =>
    request<InstalledAppDto>(`/api/system/apps/${encodeURIComponent(appId)}`, {
      method: "PUT",
      body: JSON.stringify(input),
    }),
  controlRuntime: (appId: string, action: "wake" | "stop" | "restart") =>
    request<InstalledAppDto>(`/api/system/apps/${encodeURIComponent(appId)}/runtime`, {
      method: "POST",
      body: JSON.stringify({ action }),
    }),
  uninstall: (appId: string) =>
    request<void>(`/api/system/apps/${encodeURIComponent(appId)}`, {
      method: "DELETE",
    }),
  rollbackFactory: (appId: string) =>
    request<InstalledAppDto>(`/api/system/apps/${encodeURIComponent(appId)}/rollback-factory`, {
      method: "POST",
      body: "{}",
    }),
  saveSource: (
    input: {
      name: string;
      kind: "local" | "http";
      url: string;
      enabled: boolean;
      indexKeyId?: string | null;
    },
    sourceId?: string,
  ) =>
    request<PackageSourceDto>(
      sourceId
        ? `/api/system/apps/sources/${encodeURIComponent(sourceId)}`
        : "/api/system/apps/sources",
      {
        method: sourceId ? "PUT" : "POST",
        body: JSON.stringify(input),
      },
    ),
  deleteSource: (sourceId: string) =>
    request<void>(`/api/system/apps/sources/${encodeURIComponent(sourceId)}`, {
      method: "DELETE",
    }),
  refreshSource: (sourceId: string) =>
    request<PackageSourceDto>(`/api/system/apps/sources/${encodeURIComponent(sourceId)}/refresh`, {
      method: "POST",
    }),
  trustPublisher: (input: { name: string; publicKeyPem: string }) =>
    request<TrustedPublisherDto>("/api/system/apps/publishers", {
      method: "POST",
      body: JSON.stringify(input),
    }),
  deletePublisher: (keyId: string) =>
    request<void>(`/api/system/apps/publishers/${encodeURIComponent(keyId)}`, {
      method: "DELETE",
    }),
};
