import type {
  InstalledAppDto,
  StoreCatalogPackageDto,
  PackageSourceDto,
  TrustedPublisherDto,
} from "./api";

export type CatalogEntry = StoreCatalogPackageDto & {
  action: "install" | "update" | "reinstall" | "downgrade" | null;
  blocked?: "locked" | "indexBlocked" | "publisherMismatch";
  priority?: number;
};

export type QueueTaskState =
  | "queued"
  | "downloading"
  | "pausing"
  | "paused"
  | "installing"
  | "succeeded"
  | "failed";

export function isActiveQueueTaskState(state: QueueTaskState): boolean {
  return (
    state === "queued" ||
    state === "downloading" ||
    state === "pausing" ||
    state === "paused" ||
    state === "installing"
  );
}

function compareIdentifier(a: string, b: string): number {
  if (a === b) return 0;
  const numericA = /^\d+$/.test(a);
  const numericB = /^\d+$/.test(b);
  if (numericA !== numericB) return numericA ? -1 : 1;
  if (numericA && a.length !== b.length) return a.length - b.length;
  return a < b ? -1 : 1;
}

function versionParts(version: string) {
  const match = /^v?(\d+\.\d+\.\d+)(?:-([\w.-]+))?(?:\+[\w.-]+)?$/i.exec(version.trim());
  if (!match?.[1]) return null;
  return { core: match[1].split("."), pre: match[2]?.split(".") ?? [] };
}

export function compareVersions(a: string, b: string): number {
  const left = versionParts(a);
  const right = versionParts(b);
  if (!left || !right) return Number(!!left) - Number(!!right);
  for (const [index, part] of left.core.entries()) {
    const result = compareIdentifier(part, right.core[index]!);
    if (result) return result;
  }
  if (!left.pre.length || !right.pre.length) return right.pre.length - left.pre.length;
  for (const [index, part] of left.pre.entries()) {
    const other = right.pre[index];
    if (other === undefined) return 1;
    const result = compareIdentifier(part, other);
    if (result) return result;
  }
  return left.pre.length - right.pre.length;
}

export interface CatalogPreferences {
  includeTesting: boolean;
  sourceOrder: string[];
  locked: string[];
}

export function parsePreferences(raw: unknown): CatalogPreferences {
  const value = (raw ?? {}) as Partial<CatalogPreferences>;
  const strings = (list: unknown) =>
    Array.isArray(list)
      ? [...new Set(list.filter((item): item is string => typeof item === "string"))]
      : [];
  return {
    includeTesting: value.includeTesting === true,
    sourceOrder: strings(value.sourceOrder),
    locked: strings(value.locked),
  };
}

export function indexStatus(
  src: Pick<PackageSourceDto, "isBuiltin" | "indexKeyId" | "indexVerified" | "indexExpiresAtMs">,
  publishers: readonly Pick<TrustedPublisherDto, "keyId">[],
  now = Date.now(),
): "builtin" | "unsignedIndex" | "expiredIndex" | "indexBlocked" | "signedIndex" {
  if (src.isBuiltin) return "builtin";
  if (!src.indexKeyId) return "unsignedIndex";
  if (src.indexExpiresAtMs && src.indexExpiresAtMs <= now) return "expiredIndex";
  if (!src.indexVerified || !publishers.some((pub) => pub.keyId === src.indexKeyId))
    return "indexBlocked";
  if (!src.indexExpiresAtMs) return "indexBlocked";
  return "signedIndex";
}

type InstalledVersion = Pick<InstalledAppDto, "appId" | "activeVersion" | "publisherKeyId">;

export function releaseAction(
  pkg: Pick<
    StoreCatalogPackageDto,
    "appId" | "publisherKeyId" | "installedVersion" | "version" | "signatureTrusted"
  >,
  app: InstalledVersion | undefined,
  locked: boolean,
  blockedIndex: boolean,
): Pick<CatalogEntry, "action" | "blocked"> {
  const installed = app?.activeVersion ?? pkg.installedVersion;
  if (blockedIndex) return { action: null, blocked: "indexBlocked" };
  if (app && app.publisherKeyId !== pkg.publisherKeyId)
    return { action: null, blocked: "publisherMismatch" };
  if (locked && installed) return { action: null, blocked: "locked" };
  if (!installed) return { action: "install" };
  if (!pkg.signatureTrusted) return { action: null };
  if (installed === pkg.version) return { action: "reinstall" };
  if (!versionParts(installed) || !versionParts(pkg.version)) return { action: null };
  const direction = compareVersions(pkg.version, installed);
  return { action: direction > 0 ? "update" : direction < 0 ? "downgrade" : null };
}

export function buildCatalog(
  packages: readonly StoreCatalogPackageDto[],
  installed: readonly InstalledVersion[],
  preferences = parsePreferences(null),
  blockedSources: ReadonlySet<string> = new Set(),
) {
  const priorities = new Map(preferences.sourceOrder.map((id, index) => [id, index + 1]));
  const locks = new Set(preferences.locked);
  const active = new Map(installed.map((app) => [app.appId, app]));
  const latest = new Map<string, StoreCatalogPackageDto>();
  const available = new Map<string, StoreCatalogPackageDto[]>();
  for (const pkg of packages) {
    if (!preferences.includeTesting && versionParts(pkg.version)?.pre.length) continue;
    const bucket = available.get(pkg.appId) ?? [];
    bucket.push(pkg);
    available.set(pkg.appId, bucket);
    const key = JSON.stringify([pkg.sourceId, pkg.publisherKeyId, pkg.appId]);
    const previous = latest.get(key);
    if (
      !previous ||
      (pkg.signatureTrusted !== previous.signatureTrusted
        ? pkg.signatureTrusted
        : compareVersions(pkg.version, previous.version) > 0)
    )
      latest.set(key, pkg);
  }

  function release(pkg: StoreCatalogPackageDto): CatalogEntry {
    const app = active.get(pkg.appId);
    return {
      ...pkg,
      installedVersion: app?.activeVersion ?? pkg.installedVersion,
      priority: priorities.get(pkg.sourceId),
      ...releaseAction(pkg, app, locks.has(pkg.appId), blockedSources.has(pkg.sourceId)),
    };
  }
  function preferred(a: CatalogEntry, b: CatalogEntry) {
    return (
      (a.priority ?? Infinity) - (b.priority ?? Infinity) ||
      compareVersions(b.version, a.version) ||
      a.sourceId.localeCompare(b.sourceId)
    );
  }
  const entries: CatalogEntry[] = [];
  const updates = new Map<string, CatalogEntry>();
  for (const pkg of latest.values()) {
    const entry = release(pkg);
    if (entry.action === "downgrade") entry.action = null;
    entries.push(entry);
    if (entry.action !== "update") continue;
    const previous = updates.get(pkg.appId);
    if (!previous || preferred(entry, previous) < 0) updates.set(pkg.appId, entry);
  }
  return {
    entries,
    updates,
    history: (appId: string) => (available.get(appId) ?? []).map(release).sort(preferred),
  };
}

type PackageChangesInput = Pick<StoreCatalogPackageDto, "capabilities" | "aptDependencies">;
type CurrentPermissions = Pick<
  InstalledAppDto,
  "requestedCapabilities" | "grantedCapabilities" | "aptDependencies"
>;

export function packageChanges(pkg: PackageChangesInput, app?: CurrentPermissions) {
  const current = new Set(app?.requestedCapabilities);
  const next = new Set(pkg.capabilities);
  const granted = new Set(app?.grantedCapabilities);
  const oldDeps = new Map((app?.aptDependencies ?? []).map((dep) => [dep.package, dep]));
  const newDeps = new Map((pkg.aptDependencies ?? []).map((dep) => [dep.package, dep]));
  return {
    added: [...next].filter((cap) => !current.has(cap)),
    removed: [...current].filter((cap) => !next.has(cap)),
    grants: [...next].filter((cap) => !current.has(cap) || granted.has(cap)),
    dependencies: [...new Set([...oldDeps.keys(), ...newDeps.keys()])].flatMap((name) => {
      const before = oldDeps.get(name);
      const after = newDeps.get(name);
      if (before && after?.satisfied && before.minVersion === after.minVersion) return [];
      return [{ name, before, after }];
    }),
  };
}
