import type { HarborFileHandlerDefinition, HarborWidgetDefinition } from "@harbor/app-sdk";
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

export interface HostAptDependencyStatusDto {
  readonly package: string;
  readonly minVersion: string | null;
  readonly installed: boolean;
  readonly installedVersion: string | null;
  readonly satisfied: boolean;
}

export interface PackageSourceDto {
  readonly id: string;
  readonly name: string;
  readonly kind: "local" | "http";
  readonly url: string;
  readonly enabled: boolean;
  readonly isBuiltin: boolean;
  readonly lastSyncedAtMs: number | null;
  readonly lastError: string | null;
  readonly packageCount: number;
  readonly createdAtMs: number;
  readonly updatedAtMs: number;
}

export interface UpsertPackageSourceInput {
  readonly name: string;
  readonly kind: "local" | "http";
  readonly url: string;
  readonly enabled: boolean;
}

export interface InstalledAppDto {
  readonly appId: string;
  readonly name: string;
  readonly description: string;
  readonly activeVersion: string;
  readonly installedVersions: readonly string[];
  readonly icon: string;
  readonly enabled: boolean;
  readonly hasBackend: boolean;
  readonly runtimeState: "static" | "stopped" | "running";
  readonly pid: number | null;
  readonly activeRequests: number;
  readonly idleTimeoutSeconds: number;
  readonly lastActiveAtMs: number | null;
  readonly publisherKeyId: string;
  readonly publisherName: string;
  readonly requestedCapabilities: readonly string[];
  readonly grantedCapabilities: readonly string[];
  readonly aptDependencies: readonly HostAptDependencyStatusDto[];
  readonly installedAtMs: number;
  readonly updatedAtMs: number;
  readonly widgets?: readonly HarborWidgetDefinition[];
  readonly fileHandlers?: readonly HarborFileHandlerDefinition[];
  readonly aptInstallLog?: string | null;
}

export interface StoreCatalogPackageDto {
  readonly packageFileName: string;
  readonly appId: string;
  readonly name: string;
  readonly description: string;
  readonly version: string;
  readonly icon: string;
  readonly hasBackend: boolean;
  readonly publisherKeyId: string;
  readonly signatureTrusted: boolean;
  readonly capabilities: readonly string[];
  readonly aptDependencies: readonly HostAptDependencyStatusDto[];
  readonly installedVersion: string | null;
  readonly sourceId: string;
  readonly sourceName: string;
  readonly downloadUrl?: string | null;
  readonly sizeBytes?: number;
  readonly sha256?: string | null;
  readonly widgets?: readonly HarborWidgetDefinition[];
  readonly fileHandlers?: readonly HarborFileHandlerDefinition[];
}

export interface TrustedPublisherDto {
  readonly keyId: string;
  readonly name: string;
  readonly publicKeyPem: string;
  readonly isBuiltin: boolean;
  readonly createdAtMs: number;
}

export interface AppStoreOverviewResponse {
  readonly installed: readonly InstalledAppDto[];
  readonly catalog: readonly StoreCatalogPackageDto[];
  readonly publishers: readonly TrustedPublisherDto[];
  readonly sources: readonly PackageSourceDto[];
}

export interface HpkgPreflightResponse {
  readonly appId: string;
  readonly name: string;
  readonly description: string;
  readonly version: string;
  readonly publisherKeyId: string;
  readonly signatureTrusted: boolean;
  readonly capabilities: readonly string[];
  readonly aptDependencies: readonly HostAptDependencyStatusDto[];
  readonly allAptSatisfied: boolean;
}

export const appStoreApi = {
  getOverview: () => requestJson<AppStoreOverviewResponse>("/api/system/apps/overview"),

  preflightUpload: (contentBase64: string) =>
    requestJson<HpkgPreflightResponse>("/api/system/apps/preflight", {
      method: "POST",
      body: JSON.stringify({ contentBase64 }),
    }),

  installFromCatalog: (
    packageFileName: string,
    grantedCapabilities: readonly string[],
    autoInstallAptDependencies = true,
  ) =>
    requestJson<InstalledAppDto>("/api/system/apps/install-catalog", {
      method: "POST",
      body: JSON.stringify({
        packageFileName,
        grantedCapabilities,
        autoInstallAptDependencies,
      }),
    }),

  installFromSource: (
    sourceId: string,
    appId: string,
    version: string,
    grantedCapabilities: readonly string[],
    autoInstallAptDependencies = true,
  ) =>
    requestJson<InstalledAppDto>("/api/system/apps/install-source", {
      method: "POST",
      body: JSON.stringify({
        sourceId,
        appId,
        version,
        grantedCapabilities,
        autoInstallAptDependencies,
      }),
    }),

  installUploadBase64: (
    fileName: string,
    contentBase64: string,
    grantedCapabilities: readonly string[],
    autoInstallAptDependencies = true,
  ) =>
    requestJson<InstalledAppDto>("/api/system/apps/install", {
      method: "POST",
      body: JSON.stringify({
        fileName,
        contentBase64,
        grantedCapabilities,
        autoInstallAptDependencies,
      }),
    }),

  updateInstalledApp: (
    appId: string,
    enabled: boolean,
    grantedCapabilities: readonly string[],
  ) =>
    requestJson<InstalledAppDto>(`/api/system/apps/${encodeURIComponent(appId)}`, {
      method: "PUT",
      body: JSON.stringify({ enabled, grantedCapabilities }),
    }),

  controlRuntime: (appId: string, action: "wake" | "stop" | "restart") =>
    requestJson<InstalledAppDto>(`/api/system/apps/${encodeURIComponent(appId)}/runtime`, {
      method: "POST",
      body: JSON.stringify({ action }),
    }),

  uninstallApp: (appId: string) =>
    requestJson<void>(`/api/system/apps/${encodeURIComponent(appId)}`, {
      method: "DELETE",
    }),

  trustPublisher: (name: string, publicKeyPem: string) =>
    requestJson<TrustedPublisherDto>("/api/system/apps/publishers", {
      method: "POST",
      body: JSON.stringify({ name, publicKeyPem }),
    }),

  removePublisher: (keyId: string) =>
    requestJson<void>(`/api/system/apps/publishers/${encodeURIComponent(keyId)}`, {
      method: "DELETE",
    }),

  createSource: (input: UpsertPackageSourceInput) =>
    requestJson<PackageSourceDto>("/api/system/apps/sources", {
      method: "POST",
      body: JSON.stringify(input),
    }),

  updateSource: (sourceId: string, input: UpsertPackageSourceInput) =>
    requestJson<PackageSourceDto>(`/api/system/apps/sources/${encodeURIComponent(sourceId)}`, {
      method: "PUT",
      body: JSON.stringify(input),
    }),

  refreshSource: (sourceId: string) =>
    requestJson<PackageSourceDto>(`/api/system/apps/sources/${encodeURIComponent(sourceId)}/refresh`, {
      method: "POST",
      body: "{}",
    }),

  deleteSource: (sourceId: string) =>
    requestJson<void>(`/api/system/apps/sources/${encodeURIComponent(sourceId)}`, {
      method: "DELETE",
    }),

  getLocalRepoIndex: () => requestJson<unknown>("/api/system/apps/local-repo/index.json"),
};
