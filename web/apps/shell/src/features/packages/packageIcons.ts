import type { AppManifest } from "@desktop/core";
import type { StoreCatalogPackageDto } from "./api";

const photos = new URL("./harbor-photos.svg", import.meta.url).href;

/** Resolve Shell artwork before installation without downloading a repository asset. */
export function packageIconUrl(appId: string, icon: string): string | undefined {
  if (appId === "harbor-photos" && (icon === "harbor:harbor-photos" || icon === "lucide:images"))
    return photos;
  return undefined;
}

export function withPackageIcon(app: AppManifest): AppManifest {
  const iconUrl = !app.iconUrl && packageIconUrl(app.id, app.icon);
  return iconUrl ? { ...app, iconUrl } : app;
}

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
