import { computed, onScopeDispose, ref, watch, type Ref } from "vue";
import type { DesktopPreferences } from "@desktop/core";
import type { DesktopTheme } from "@desktop/contracts";
import { applyTheme, defaultTheme, accentForeground, resolveAccentColor } from "@desktop/ui/theme";

// Keep the saved preference intact. Adjust only the runtime accent shared by Shell and frames.
export function readableAccent(input: string, mode: DesktopTheme["mode"]) {
  const color = resolveAccentColor(input, mode);
  if (accentForeground(color) !== accentForeground(defaultTheme.accentColor)) return input;
  const linear = [1, 3, 5].map((offset) => {
    const value = parseInt(color.slice(offset, offset + 2), 16) / 255;
    return value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4;
  });
  const luminance = linear[0]! * 0.2126 + linear[1]! * 0.7152 + linear[2]! * 0.0722;
  const maximum = 1.05 / 4.5 - 0.05;
  if (luminance <= maximum) return input;
  // Scale in linear RGB to retain hue, rounding down so quantization cannot reduce contrast.
  return (
    "#" +
    linear
      .map((channel) => {
        const value = (channel * maximum) / luminance;
        const srgb = value <= 0.0031308 ? 12.92 * value : 1.055 * value ** (1 / 2.4) - 0.055;
        return Math.floor(255 * srgb)
          .toString(16)
          .padStart(2, "0");
      })
      .join("")
  );
}

export function useDesktopTheme(
  preferences: Ref<Pick<DesktopPreferences, "themeMode" | "accentColor">>,
) {
  const media = window.matchMedia("(prefers-color-scheme: dark)");
  const systemDark = ref(media.matches);
  const change = () => {
    systemDark.value = media.matches;
  };
  media.addEventListener("change", change);
  const theme = computed<DesktopTheme>(() => {
    const { themeMode, accentColor } = preferences.value;
    const mode = themeMode === "system" ? (systemDark.value ? "dark" : "light") : themeMode;
    return { mode, accentColor: readableAccent(accentColor, mode) };
  });
  watch(theme, applyTheme, { immediate: true });
  onScopeDispose(() => {
    media.removeEventListener("change", change);
    applyTheme(defaultTheme);
  });
  return theme;
}
