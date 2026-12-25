import type { DesktopPreferences } from "@desktop/core";
import { DEFAULT_DESKTOP_TIME_ZONE, isValidDesktopTimeZone } from "@desktop/ui/dateTime";
import { request as desktopRequest } from "../auth/api";

const PREFS_KEY = "desktop-preferences:v1";

function defaultPreferences(): DesktopPreferences {
  return {
    themeMode: "light",
    accentColor: "#0067c0",
    wallpaperId: "aurora",
    backgroundColor: "#eef3f9",
    timeZone: DEFAULT_DESKTOP_TIME_ZONE,
    shortcutAppIds: [
      "builtin-package-manager",
      "local-files",
      "object-storage",
      "host-monitor",
      "host-terminal",
      "host-disks",
      "host-services",
      "host-packages",
      "host-firewall",
      "host-ports",
      "host-gateway",
      "host-logs",
      "host-backup",
      "ai-playground",
      "ai-settings",
      "ai-invocations",
      "user-management",
      "secret-management",
      "system-audit",
      "task-management",
      "notification-channels",
      "notification-center",
      "personal-center",
      "harbor-info",
      "builtin-memos",
      "builtin-calendar",
      "builtin-calculator",
    ],
    version: 1,
  };
}

export function parsePreferences(value: unknown): DesktopPreferences {
  if (!value || typeof value !== "object") throw new Error("桌面偏好响应无效");
  const data = value as Record<string, unknown>;
  const themeMode = data.themeMode ?? "light";
  const accentColor = data.accentColor ?? "#0067c0";
  const rawTimeZone = data.timeZoneId ?? data.timeZone ?? DEFAULT_DESKTOP_TIME_ZONE;
  if (
    (themeMode !== "light" && themeMode !== "dark" && themeMode !== "system") ||
    typeof accentColor !== "string" ||
    !/^#[0-9a-f]{6}$/i.test(accentColor) ||
    typeof rawTimeZone !== "string" ||
    !isValidDesktopTimeZone(rawTimeZone) ||
    typeof data.wallpaperId !== "string" ||
    typeof data.backgroundColor !== "string" ||
    !Array.isArray(data.shortcutAppIds) ||
    !data.shortcutAppIds.every((id: unknown) => typeof id === "string") ||
    typeof data.version !== "number" ||
    !Number.isSafeInteger(data.version)
  )
    throw new Error("桌面偏好字段无效");
  return {
    themeMode,
    accentColor: accentColor.toLowerCase(),
    wallpaperId: data.wallpaperId,
    backgroundColor: data.backgroundColor,
    timeZone: rawTimeZone.trim(),
    shortcutAppIds: data.shortcutAppIds,
    version: data.version,
  };
}

export async function getPreferences(): Promise<DesktopPreferences> {
  const snapshot = await desktopRequest<{
    entries?: Array<{ appId: string; key: string; valueJson?: string }>;
  }>("/api/desktop/storage").catch(() => undefined);
  const found = snapshot?.entries?.find((e) => e.appId === "__desktop__" && e.key === PREFS_KEY);
  if (found?.valueJson) {
    try {
      return parsePreferences(JSON.parse(found.valueJson) as unknown);
    } catch {
      // fallback to defaults
    }
  }
  return defaultPreferences();
}

export async function putPreferences(value: DesktopPreferences): Promise<DesktopPreferences> {
  const next: DesktopPreferences = {
    ...value,
    version: value.version + 1,
  };
  await desktopRequest("/api/desktop/storage/mutate", {
    method: "POST",
    body: JSON.stringify({
      mutations: [
        {
          appId: "__desktop__",
          key: PREFS_KEY,
          valueJson: JSON.stringify({
            themeMode: next.themeMode,
            accentColor: next.accentColor,
            wallpaperId: next.wallpaperId,
            backgroundColor: next.backgroundColor,
            timeZoneId: next.timeZone,
            shortcutAppIds: next.shortcutAppIds,
            version: next.version,
          }),
        },
      ],
    }),
  });
  const me = await desktopRequest<{
    displayName?: string;
    preferredLocale?: string;
    timeZoneId?: string;
  }>("/api/auth/me").catch(() => undefined);
  if (me?.displayName && me.timeZoneId !== next.timeZone) {
    await desktopRequest("/api/auth/preferences", {
      method: "PUT",
      body: JSON.stringify({
        displayName: me.displayName,
        preferredLocale: me.preferredLocale ?? "zh-CN",
        timeZoneId: next.timeZone,
      }),
    }).catch(() => undefined);
  }
  return next;
}
