import type { StoreCatalogPackageDto } from "./api";

/** Only request Shell assets and the authenticated proxy URL for this exact catalog entry. */
export function catalogIconUrl(
  pkg: Pick<StoreCatalogPackageDto, "appId" | "sourceId" | "version" | "iconUrl">,
): string | undefined {
  const { appId, sourceId, version, iconUrl } = pkg;
  if (!iconUrl || !/^[a-z][a-z0-9-]{1,47}$/.test(appId)) return;
  if (iconUrl === `/store-icons/${appId}.svg` || iconUrl === "/store-icons/fallback.svg")
    return iconUrl;
  if (!/^[a-zA-Z0-9_-]+$/.test(sourceId) || !/^[a-zA-Z0-9._+-]+$/.test(version)) return;
  const expected = `/api/system/apps/sources/${sourceId}/icon/${appId}?version=${encodeURIComponent(version)}`;
  return iconUrl === expected ? iconUrl : undefined;
}
