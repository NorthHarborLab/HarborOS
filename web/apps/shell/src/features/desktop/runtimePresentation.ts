import type { AppManifest, DesktopWindow } from "@desktop/core";

/** Refresh chrome without replacing the executing package or its window state. */
export function refreshWindowPresentation(
  window: DesktopWindow,
  latest: AppManifest,
  customTitle = false,
): void {
  if (window.app.id !== latest.id) return;
  const name = latest.navigation?.name ?? latest.name;
  const icon = latest.navigation?.icon ?? latest.icon;
  if (!customTitle) window.title = name;
  window.app.name = name;
  window.app.icon = icon;
  window.app.navigation = latest.navigation;
}
