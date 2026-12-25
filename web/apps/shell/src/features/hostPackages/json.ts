import type {
  DesktopAptSource,
  DesktopHostInstalledPackageItem,
  DesktopHostInstalledPackageList,
  DesktopHostPackageDetail,
  DesktopHostPackageJob,
  DesktopHostPackageJobAction,
  DesktopHostPackageJobLogLine,
  DesktopHostPackageJobStatus,
  DesktopHostPackageOverview,
  DesktopHostRepositoryPackageItem,
  DesktopHostRepositorySearchResult,
  DesktopHostUpgradablePackageItem,
  DesktopHostUpgradablePackageList,
} from "@desktop/contracts";

function asRecord(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) {
    throw new Error("软件包管理响应格式无效");
  }
  return value as Record<string, unknown>;
}

function asString(value: unknown): string {
  if (typeof value !== "string") throw new Error("软件包管理响应字符串字段无效");
  return value;
}

function asNumber(value: unknown): number {
  if (typeof value !== "number" || !Number.isFinite(value)) {
    throw new Error("软件包管理响应数值字段无效");
  }
  return value;
}

function asBool(value: unknown): boolean {
  if (typeof value !== "boolean") throw new Error("软件包管理响应布尔字段无效");
  return value;
}

function asNullableString(value: unknown): string | null {
  if (value === null || value === undefined) return null;
  return asString(value);
}

function asNullableNumber(value: unknown): number | null {
  if (value === null || value === undefined) return null;
  return asNumber(value);
}

export function parseHostPackageOverview(value: unknown): DesktopHostPackageOverview {
  const r = asRecord(value);
  return {
    hostAgentConnected: r.hostAgentConnected === undefined ? true : asBool(r.hostAgentConnected),
    backend: asString(r.backend),
    available: r.available === undefined ? true : asBool(r.available),
    osPrettyName: asNullableString(r.osPrettyName),
    architecture: asNullableString(r.architecture),
    installedCount: asNumber(r.installedCount),
    upgradableCount: asNumber(r.upgradableCount),
    securityUpgradableCount:
      r.securityUpgradableCount === undefined ? 0 : asNumber(r.securityUpgradableCount),
    installedSizeBytes: asNullableNumber(r.installedSizeBytes),
    lastUpdatedAt: asNullableString(r.lastUpdatedAt),
    rebootRequired: r.rebootRequired === undefined ? false : asBool(r.rebootRequired),
    canManage: r.canManage === undefined ? false : asBool(r.canManage),
  };
}

export function parseHostInstalledPackageItem(value: unknown): DesktopHostInstalledPackageItem {
  const r = asRecord(value);
  return {
    name: asString(r.name),
    version: asString(r.version),
    installedSizeBytes: asNumber(r.installedSizeBytes),
    status: r.status === undefined ? "ii" : asString(r.status),
    architecture: asString(r.architecture),
    summary: r.summary === undefined ? "" : asString(r.summary),
    protected: r.protected === undefined ? false : asBool(r.protected),
  };
}

export function parseHostInstalledPackageList(value: unknown): DesktopHostInstalledPackageList {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("已安装软件包列表无效");
  return {
    items: r.items.map(parseHostInstalledPackageItem),
    total: asNumber(r.total),
    page: asNumber(r.page),
    pageSize: asNumber(r.pageSize),
  };
}

export function parseHostUpgradablePackageItem(value: unknown): DesktopHostUpgradablePackageItem {
  const r = asRecord(value);
  return {
    name: asString(r.name),
    currentVersion: asString(r.currentVersion),
    candidateVersion: asString(r.candidateVersion),
    architecture: r.architecture === undefined ? "" : asString(r.architecture),
    repository: asNullableString(r.repository),
    isSecurity: r.isSecurity === undefined ? false : asBool(r.isSecurity),
    summary: asNullableString(r.summary),
  };
}

export function parseHostUpgradablePackageList(value: unknown): DesktopHostUpgradablePackageList {
  if (Array.isArray(value)) {
    const items = value.map(parseHostUpgradablePackageItem);
    return {
      items,
      total: items.length,
      securityCount: items.filter((item) => item.isSecurity).length,
    };
  }
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("可升级软件包列表无效");
  const items = r.items.map(parseHostUpgradablePackageItem);
  return {
    items,
    total: r.total === undefined ? items.length : asNumber(r.total),
    securityCount:
      r.securityCount === undefined
        ? items.filter((item) => item.isSecurity).length
        : asNumber(r.securityCount),
  };
}

function parseRepositoryPackageItem(value: unknown): DesktopHostRepositoryPackageItem {
  const r = asRecord(value);
  return {
    name: asString(r.name),
    summary: r.summary === undefined ? "" : asString(r.summary),
    version: asNullableString(r.version),
    architecture: asNullableString(r.architecture),
    installed: r.installed === undefined ? false : asBool(r.installed),
    installedVersion: asNullableString(r.installedVersion),
  };
}

export function parseHostRepositorySearchResult(value: unknown): DesktopHostRepositorySearchResult {
  if (Array.isArray(value)) {
    const items = value.map(parseRepositoryPackageItem);
    return { query: "", items, total: items.length };
  }
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("软件源搜索结果无效");
  const items = r.items.map(parseRepositoryPackageItem);
  return {
    query: r.query === undefined ? "" : asString(r.query),
    items,
    total: r.total === undefined ? items.length : asNumber(r.total),
  };
}

export function parseHostPackageDetail(value: unknown): DesktopHostPackageDetail {
  const r = asRecord(value);
  return {
    name: asString(r.name),
    version: asString(r.version),
    candidateVersion: asNullableString(r.candidateVersion),
    installedVersion: asNullableString(r.installedVersion),
    installed: r.installed === undefined ? false : asBool(r.installed),
    protected: r.protected === undefined ? false : asBool(r.protected),
    architecture: r.architecture === undefined ? "" : asString(r.architecture),
    section: asNullableString(r.section),
    priority: asNullableString(r.priority),
    maintainer: asNullableString(r.maintainer),
    homepage: asNullableString(r.homepage),
    installedSizeBytes: asNullableNumber(r.installedSizeBytes),
    downloadSizeBytes: asNullableNumber(r.downloadSizeBytes),
    depends: Array.isArray(r.depends) ? r.depends.map(asString) : [],
    summary: r.summary === undefined ? "" : asString(r.summary),
    description: r.description === undefined ? "" : asString(r.description),
    rawOutput: asNullableString(r.rawOutput),
  };
}

function parseJobLogLine(value: unknown): DesktopHostPackageJobLogLine {
  const r = asRecord(value);
  const rawStream = r.stream === undefined ? "stdout" : asString(r.stream);
  const stream = rawStream === "stderr" || rawStream === "system" ? rawStream : ("stdout" as const);
  return {
    seq: asNumber(r.seq),
    timestamp: r.timestamp === undefined ? "" : asString(r.timestamp),
    stream,
    line: asString(r.line),
  };
}

export function parseHostPackageJob(value: unknown): DesktopHostPackageJob {
  const r = asRecord(value);
  const action = asString(r.action);
  if (
    action !== "update" &&
    action !== "install" &&
    action !== "upgrade" &&
    action !== "remove" &&
    action !== "upgrade-all"
  ) {
    throw new Error("软件包任务动作无效");
  }
  const rawStatus = asString(r.status).toLowerCase();
  const status: DesktopHostPackageJobStatus =
    rawStatus === "queued" ||
    rawStatus === "running" ||
    rawStatus === "succeeded" ||
    rawStatus === "failed" ||
    rawStatus === "cancelled"
      ? rawStatus
      : rawStatus === "completed"
        ? "succeeded"
        : (() => {
            throw new Error("软件包任务状态无效");
          })();
  const logs = Array.isArray(r.logs) ? r.logs.map(parseJobLogLine) : [];
  const computedNext = logs.reduce((acc, item) => Math.max(acc, item.seq), 0);
  return {
    jobId: asString(r.jobId),
    action: action as DesktopHostPackageJobAction,
    packages: Array.isArray(r.packages) ? r.packages.map(asString) : [],
    status,
    startedAt: asString(r.startedAt),
    completedAt: asNullableString(r.completedAt),
    exitCode: asNullableNumber(r.exitCode),
    errorMessage: asNullableString(r.errorMessage),
    nextSeq: r.nextSeq === undefined ? computedNext : asNumber(r.nextSeq),
    logs,
  };
}

export function parseAptSources(value: unknown): DesktopAptSource[] {
  if (!Array.isArray(value)) throw new Error("软件源列表无效");
  return value.map((item: unknown) => {
    const row = asRecord(item);
    return {
      id: asString(row.id),
      revision: asString(row.revision),
      file: asString(row.file),
      types: asString(row.types),
      uri: asString(row.uri),
      suites: asString(row.suites),
      components: asString(row.components),
      signedBy: asString(row.signedBy),
      enabled: asBool(row.enabled),
      editable: asBool(row.editable),
    };
  });
}

export function parseSourceSaved(value: unknown): void {
  if (asRecord(value).saved !== true) throw new Error("软件源未保存");
}
