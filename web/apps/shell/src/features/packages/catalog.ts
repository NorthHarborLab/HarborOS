import type { InstalledAppDto, StoreCatalogPackageDto } from "./api";

export type CatalogEntry = StoreCatalogPackageDto & {
  action: "install" | "update" | "reinstall" | null;
};

function compareIdentifier(a: string, b: string): number {
  if (a === b) return 0;
  const numericA = /^\d+$/.test(a);
  const numericB = /^\d+$/.test(b);
  if (numericA !== numericB) return numericA ? -1 : 1;
  // Compare digit counts before text to avoid precision loss for large numeric identifiers.
  if (numericA && a.length !== b.length) return a.length - b.length;
  return a < b ? -1 : 1;
}

function versionParts(version: string) {
  const match = /^v?(\d+\.\d+\.\d+)(?:-([\w.-]+))?(?:\+[\w.-]+)?$/i.exec(version.trim());
  if (!match?.[1]) return null;
  return { core: match[1].split("."), pre: match[2]?.split(".") ?? [] };
}

function compareVersions(a: string, b: string): number {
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

export function buildCatalog(
  packages: readonly StoreCatalogPackageDto[],
  installed: readonly Pick<InstalledAppDto, "appId" | "activeVersion" | "publisherKeyId">[],
) {
  const latest = new Map<string, StoreCatalogPackageDto>();
  for (const pkg of packages) {
    const key = JSON.stringify([pkg.sourceId, pkg.publisherKeyId, pkg.appId]);
    const previous = latest.get(key);
    if (
      !previous ||
      (pkg.signatureTrusted !== previous.signatureTrusted
        ? pkg.signatureTrusted
        : compareVersions(pkg.version, previous.version) > 0)
    ) {
      latest.set(key, pkg);
    }
  }

  const active = new Map(installed.map((app) => [app.appId, app]));
  const entries: CatalogEntry[] = [];
  const updates = new Map<string, CatalogEntry>();
  for (const pkg of latest.values()) {
    const app = active.get(pkg.appId);
    const installedVersion = app?.activeVersion ?? pkg.installedVersion;
    let action: CatalogEntry["action"] = null;
    if (!installedVersion) action = "install";
    else if (pkg.signatureTrusted && (!app || app.publisherKeyId === pkg.publisherKeyId)) {
      if (installedVersion === pkg.version) action = "reinstall";
      else if (versionParts(installedVersion) && compareVersions(pkg.version, installedVersion) > 0)
        action = "update";
    }
    const entry = { ...pkg, installedVersion, action };
    entries.push(entry);
    if (action !== "update") continue;
    const previous = updates.get(pkg.appId);
    if (!previous || compareVersions(pkg.version, previous.version) > 0)
      updates.set(pkg.appId, entry);
  }
  return { entries, updates };
}
