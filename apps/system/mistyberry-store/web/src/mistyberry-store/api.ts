import type {
  DesktopAppBackend,
  DesktopFileHandlerDefinition,
  DesktopWidgetDefinition,
  createDesktopClient,
} from "@mistyberry/desktop-sdk";
import { t } from "./i18n";

export type StoreDesktopClient = ReturnType<typeof createDesktopClient>;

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
  indexVerified?: boolean;
  indexExpiresAtMs?: number | null;
  createdAtMs: number;
  updatedAtMs: number;
}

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

export interface PackageStoreApi {
  overview(): Promise<AppStoreOverviewDto>;
  preflight(contentBase64: string): Promise<MbpkgPreflightDto>;
  installUpload(input: {
    fileName: string;
    contentBase64: string;
    allowDowngrade?: boolean;
    expectedUpdatedAtMs: number;
    grantedCapabilities: string[];
    autoInstallAptDependencies?: boolean;
  }): Promise<InstalledAppDto>;
  downloadSource(identity: SourcePackageIdentity, signal: AbortSignal): Promise<SourceDownloadDto>;
  installSource(
    input: SourcePackageIdentity & {
      allowDowngrade?: boolean;
      expectedUpdatedAtMs: number;
      grantedCapabilities: string[];
      autoInstallAptDependencies?: boolean;
    },
  ): Promise<InstalledAppDto>;
  updateApp(
    appId: string,
    input: { enabled: boolean; grantedCapabilities: string[] },
  ): Promise<InstalledAppDto>;
  controlRuntime(appId: string, action: "wake" | "stop" | "restart"): Promise<InstalledAppDto>;
  uninstall(appId: string): Promise<void>;
  rollbackFactory(appId: string): Promise<InstalledAppDto>;
  saveSource(
    input: {
      name: string;
      kind: "local" | "http";
      url: string;
      enabled: boolean;
      indexKeyId?: string | null;
    },
    sourceId?: string,
  ): Promise<PackageSourceDto>;
  deleteSource(sourceId: string): Promise<void>;
  refreshSource(sourceId: string): Promise<PackageSourceDto>;
  trustPublisher(input: { name: string; publicKeyPem: string }): Promise<TrustedPublisherDto>;
  deletePublisher(keyId: string): Promise<void>;
}

interface HttpErrorLike extends Error {
  status?: number;
  code?: string;
}

function createError(status: number, message: string, code = "REQUEST_FAILED"): HttpErrorLike {
  const err = new Error(message) as HttpErrorLike;
  err.status = status;
  err.code = code;
  return err;
}

function parseBodyError(raw: string, status: number): HttpErrorLike {
  try {
    const parsed = JSON.parse(raw) as { message?: string; error?: string; code?: string };
    return createError(status, parsed.message || parsed.error || `HTTP ${status}`, parsed.code);
  } catch {
    return createError(status, raw.trim() || `HTTP ${status}`);
  }
}

export function fileToBase64(file: File): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => {
      const result = String(reader.result ?? "");
      const idx = result.indexOf(",");
      resolve(idx >= 0 ? result.slice(idx + 1) : result);
    };
    reader.onerror = () => reject(new Error(t("readFileFailed")));
    reader.readAsDataURL(file);
  });
}

function getOptionalHostStore(client: StoreDesktopClient): Partial<PackageStoreApi> | undefined {
  const candidate = (client as unknown as { packageStore?: Partial<PackageStoreApi> }).packageStore;
  return candidate && typeof candidate.overview === "function" ? candidate : undefined;
}

export function createPackageStoreApi(client: StoreDesktopClient): PackageStoreApi {
  const appBackend = (client as unknown as { appBackend?: DesktopAppBackend }).appBackend;

  async function request<T>(
    path: string,
    init?: {
      method?: "GET" | "POST" | "PUT" | "DELETE";
      body?: unknown;
      signal?: AbortSignal;
    },
  ): Promise<T> {
    const method = init?.method ?? "GET";
    const serialized =
      init?.body === undefined
        ? undefined
        : typeof init.body === "string"
          ? init.body
          : JSON.stringify(init.body);

    const response = await fetch(path, {
      method,
      credentials: "include",
      headers: serialized !== undefined ? { "Content-Type": "application/json" } : undefined,
      body: serialized,
      signal: init?.signal,
    });
    if (response.status === 204) {
      return undefined as T;
    }
    const text = await response.text();
    if (!response.ok) {
      throw parseBodyError(text, response.status);
    }
    return text ? (JSON.parse(text) as T) : (undefined as T);
  }

  async function callViaBridgeOrHttp<T>(
    path: string,
    init?: {
      method?: "GET" | "POST" | "PUT" | "DELETE";
      body?: unknown;
      signal?: AbortSignal;
    },
  ): Promise<T> {
    if (window.parent !== window && appBackend) {
      try {
        const res = await appBackend.request({
          method: init?.method ?? "GET",
          path,
          body: init?.body,
          signal: init?.signal,
        });
        if (res.status >= 400) {
          throw parseBodyError(res.bodyText, res.status);
        }
        return res.bodyText ? (JSON.parse(res.bodyText) as T) : (undefined as T);
      } catch (err) {
        const msg = err instanceof Error ? err.message : "";
        if (!msg.includes("backend_unavailable")) {
          throw err;
        }
      }
    }
    return request<T>(path, init);
  }

  const hostStore = getOptionalHostStore(client);
  const httpApi: PackageStoreApi = {
    overview: () => callViaBridgeOrHttp<AppStoreOverviewDto>("/api/system/apps/overview"),
    preflight: (contentBase64) =>
      callViaBridgeOrHttp<MbpkgPreflightDto>("/api/system/apps/preflight", {
        method: "POST",
        body: { contentBase64 },
      }),
    installUpload: (input) =>
      callViaBridgeOrHttp<InstalledAppDto>("/api/system/apps/install", {
        method: "POST",
        body: {
          fileName: input.fileName,
          contentBase64: input.contentBase64,
          allowDowngrade: input.allowDowngrade || undefined,
          expectedUpdatedAtMs: input.expectedUpdatedAtMs,
          grantedCapabilities: input.grantedCapabilities,
          autoInstallAptDependencies: input.autoInstallAptDependencies ?? true,
        },
      }),
    downloadSource: (identity, signal) =>
      callViaBridgeOrHttp<SourceDownloadDto>("/api/system/apps/download-source", {
        method: "POST",
        body: { ...identity, grantedCapabilities: [] },
        signal,
      }),
    installSource: (input) =>
      callViaBridgeOrHttp<InstalledAppDto>("/api/system/apps/install-source", {
        method: "POST",
        body: {
          sourceId: input.sourceId,
          appId: input.appId,
          version: input.version,
          publisherKeyId: input.publisherKeyId,
          sha256: input.sha256 || undefined,
          allowDowngrade: input.allowDowngrade || undefined,
          expectedUpdatedAtMs: input.expectedUpdatedAtMs,
          grantedCapabilities: input.grantedCapabilities,
          autoInstallAptDependencies: input.autoInstallAptDependencies ?? true,
        },
      }),
    updateApp: (appId, input) =>
      callViaBridgeOrHttp<InstalledAppDto>(`/api/system/apps/${encodeURIComponent(appId)}`, {
        method: "PUT",
        body: input,
      }),
    controlRuntime: (appId, action) =>
      callViaBridgeOrHttp<InstalledAppDto>(
        `/api/system/apps/${encodeURIComponent(appId)}/runtime`,
        {
          method: "POST",
          body: { action },
        },
      ),
    uninstall: (appId) =>
      callViaBridgeOrHttp<void>(`/api/system/apps/${encodeURIComponent(appId)}`, {
        method: "DELETE",
      }),
    rollbackFactory: (appId) =>
      callViaBridgeOrHttp<InstalledAppDto>(
        `/api/system/apps/${encodeURIComponent(appId)}/rollback-factory`,
        {
          method: "POST",
          body: {},
        },
      ),
    saveSource: (input, sourceId) =>
      callViaBridgeOrHttp<PackageSourceDto>(
        sourceId
          ? `/api/system/apps/sources/${encodeURIComponent(sourceId)}`
          : "/api/system/apps/sources",
        {
          method: sourceId ? "PUT" : "POST",
          body: input,
        },
      ),
    deleteSource: (sourceId) =>
      callViaBridgeOrHttp<void>(`/api/system/apps/sources/${encodeURIComponent(sourceId)}`, {
        method: "DELETE",
      }),
    refreshSource: (sourceId) =>
      callViaBridgeOrHttp<PackageSourceDto>(
        `/api/system/apps/sources/${encodeURIComponent(sourceId)}/refresh`,
        { method: "POST" },
      ),
    trustPublisher: (input) =>
      callViaBridgeOrHttp<TrustedPublisherDto>("/api/system/apps/publishers", {
        method: "POST",
        body: input,
      }),
    deletePublisher: (keyId) =>
      callViaBridgeOrHttp<void>(`/api/system/apps/publishers/${encodeURIComponent(keyId)}`, {
        method: "DELETE",
      }),
  };

  if (hostStore) {
    return {
      overview: () => (hostStore.overview ? hostStore.overview() : httpApi.overview()),
      preflight: (b64) =>
        hostStore.preflight ? hostStore.preflight(b64) : httpApi.preflight(b64),
      installUpload: (input) =>
        hostStore.installUpload ? hostStore.installUpload(input) : httpApi.installUpload(input),
      downloadSource: (identity, signal) =>
        hostStore.downloadSource
          ? hostStore.downloadSource(identity, signal)
          : httpApi.downloadSource(identity, signal),
      installSource: (input) =>
        hostStore.installSource ? hostStore.installSource(input) : httpApi.installSource(input),
      updateApp: (appId, input) =>
        hostStore.updateApp ? hostStore.updateApp(appId, input) : httpApi.updateApp(appId, input),
      controlRuntime: (appId, action) =>
        hostStore.controlRuntime
          ? hostStore.controlRuntime(appId, action)
          : httpApi.controlRuntime(appId, action),
      uninstall: (appId) =>
        hostStore.uninstall ? hostStore.uninstall(appId) : httpApi.uninstall(appId),
      rollbackFactory: (appId) =>
        hostStore.rollbackFactory
          ? hostStore.rollbackFactory(appId)
          : httpApi.rollbackFactory(appId),
      saveSource: (input, sourceId) =>
        hostStore.saveSource
          ? hostStore.saveSource(input, sourceId)
          : httpApi.saveSource(input, sourceId),
      deleteSource: (sourceId) =>
        hostStore.deleteSource ? hostStore.deleteSource(sourceId) : httpApi.deleteSource(sourceId),
      refreshSource: (sourceId) =>
        hostStore.refreshSource
          ? hostStore.refreshSource(sourceId)
          : httpApi.refreshSource(sourceId),
      trustPublisher: (input) =>
        hostStore.trustPublisher ? hostStore.trustPublisher(input) : httpApi.trustPublisher(input),
      deletePublisher: (keyId) =>
        hostStore.deletePublisher
          ? hostStore.deletePublisher(keyId)
          : httpApi.deletePublisher(keyId),
    };
  }

  return httpApi;
}
