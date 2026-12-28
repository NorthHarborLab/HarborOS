import type { AppManifest } from "@desktop/core";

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
