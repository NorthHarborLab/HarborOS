import { setDesktopLocale } from "./locale";
import type { DesktopContext, DesktopEventName, DesktopTheme } from "@desktop/contracts";
import { DEFAULT_DESKTOP_TIME_ZONE, setDesktopTimeZone } from "./dateTime";

export interface ThemeBindableClient {
  theme: {
    subscribe(listener: (theme: DesktopTheme) => void): () => void;
  };
  locale?: {
    subscribe(listener: (locale: string) => void): () => void;
  };
  timeZone?: {
    subscribe(listener: (timeZone: string) => void): () => void;
  };
  on(event: DesktopEventName, listener: (value: unknown) => void): () => void;
}

export const defaultTheme: DesktopTheme = { mode: "light", accentColor: "#0067C0" };

const darkAccentMap: Record<string, string> = {
  "#0067c0": "#60CDFF",
  "#7c3aed": "#B492FF",
  "#0f766e": "#4CD4C8",
  "#be185d": "#FF85B3",
  "#c2410c": "#FFA36C",
  "#475569": "#A3B1C2",
};

/** Adapt preset accents for Neutral Dark Mica contrast. */
export function resolveAccentColor(accentColor: string, mode: DesktopTheme["mode"]): string {
  const valid = /^#[0-9a-f]{6}$/i.test(accentColor) ? accentColor : defaultTheme.accentColor;
  return mode === "dark" ? (darkAccentMap[valid.toLowerCase()] ?? valid) : valid;
}

/** Pick the higher-contrast foreground for arbitrary user-selected accent colors. */
export function accentForeground(color: string): string {
  const rgb = [1, 3, 5].map((offset) => parseInt(color.slice(offset, offset + 2), 16) / 255);
  const linear = rgb.map((value) =>
    value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4,
  );
  const luminance = linear[0]! * 0.2126 + linear[1]! * 0.7152 + linear[2]! * 0.0722;
  const blackContrast = (luminance + 0.05) / 0.05;
  const whiteContrast = 1.05 / (luminance + 0.05);
  return blackContrast > whiteContrast ? "#000000" : "#ffffff";
}

export function applyTheme(theme: DesktopTheme) {
  const mode = theme.mode === "dark" ? "dark" : "light";
  const color = resolveAccentColor(theme.accentColor, mode);
  const root = document.documentElement;
  root.dataset.theme = mode;
  root.style.setProperty("--accent", color);
  const foreground = accentForeground(color);
  root.style.setProperty("--on-accent", foreground);
  // Move interaction backgrounds away from the foreground to preserve contrast.
  root.style.setProperty("--accent-shade", foreground === "#ffffff" ? "#000000" : "#ffffff");
}

/** Subscribe before ready(), so a live update cannot be overwritten by an older handshake. */
export function bindModuleTheme(client: ThemeBindableClient) {
  let changed = false;
  let timeZoneChanged = false;
  let localeChanged = false;
  let stopped = false;
  const unsubscribe = client.theme.subscribe((theme) => {
    if (stopped) return;
    changed = true;
    applyTheme(theme);
  });
  const unsubscribeLocale = client.locale?.subscribe((value) => {
    if (stopped) return;
    localeChanged = true;
    setDesktopLocale(value);
  });
  const unsubscribeTimeZone = client.timeZone?.subscribe((timeZone) => {
    if (stopped) return;
    timeZoneChanged = true;
    setDesktopTimeZone(timeZone);
  });
  const end = client.on("session-ended", () => {
    stop();
    applyTheme(defaultTheme);
    setDesktopLocale();
    setDesktopTimeZone(DEFAULT_DESKTOP_TIME_ZONE);
  });
  function stop() {
    stopped = true;
    unsubscribe();
    unsubscribeTimeZone?.();
    unsubscribeLocale?.();
    end();
  }
  return {
    initialize(context: DesktopContext) {
      if (!changed && !stopped)
        applyTheme({
          mode: context.theme ?? "light",
          accentColor: context.accentColor ?? defaultTheme.accentColor,
        });
      if (!localeChanged && !stopped) setDesktopLocale(context.locale);
      if (!timeZoneChanged && !stopped && context.timeZone) {
        setDesktopTimeZone(context.timeZone);
      }
    },
    stop,
  };
}
