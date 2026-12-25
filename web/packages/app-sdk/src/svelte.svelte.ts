/**
 * Svelte 5 Runes 响应式全局语言、时区与 Win11 主题状态中心。
 * 切换语言或主题时，整个桌面及所有打开的 T0 同源工具窗口 0 刷新实时重绘。
 */

import {
  applyHarborDocumentTheme,
  type GpuProfile,
  type MotionLevel,
  type ThemeMode,
  type ThemePreference,
} from "./bridge";
import {
  detectInitialLocale,
  normalizeLocale,
  translateMessage,
  type LocaleCode,
  type TranslationCatalog,
  type TranslationParams,
} from "./i18n";
import { detectRecommendedGpuProfile } from "./safeBrowser";

export const ACCENT_PRESETS = [
  { id: "win-blue", light: "#0067c0", dark: "#60cdff", labelZh: "Windows 蓝", labelEn: "Windows Blue" },
  { id: "violet", light: "#7c3aed", dark: "#b4a0ff", labelZh: "紫罗兰", labelEn: "Violet" },
  { id: "seafoam", light: "#0f766e", dark: "#4ad4c2", labelZh: "松石绿", labelEn: "Seafoam Teal" },
  { id: "rose", light: "#be185d", dark: "#ff99c2", labelZh: "玫瑰红", labelEn: "Rose" },
  { id: "sunset", light: "#c2410c", dark: "#ffb37c", labelZh: "落日橙", labelEn: "Sunset Orange" },
  { id: "slate", light: "#475569", dark: "#9fb0b8", labelZh: "石墨灰", labelEn: "Slate Gray" },
] as const;

function resolveSystemTheme(): ThemeMode {
  if (typeof window !== "undefined" && window.matchMedia?.("(prefers-color-scheme: light)").matches) {
    return "light";
  }
  return "dark";
}

function isHexColor(value: string | null | undefined): value is string {
  return typeof value === "string" && /^#[0-9a-fA-F]{6}$/.test(value);
}

class HarborEnvironmentState {
  locale = $state<LocaleCode>(detectInitialLocale());
  themePreference = $state<ThemePreference>("dark");
  systemTheme = $state<ThemeMode>(resolveSystemTheme());
  presetId = $state<string>("win-blue");
  customAccentColor = $state<string | null>(null);
  timeZoneId = $state<string>("Asia/Shanghai");
  gpuProfile = $state<GpuProfile>(detectRecommendedGpuProfile());
  motionLevel = $state<MotionLevel>("full");

  readonly theme = $derived<ThemeMode>(
    this.themePreference === "system" ? this.systemTheme : this.themePreference,
  );

  readonly accentColor = $derived.by(() => {
    if (isHexColor(this.customAccentColor)) {
      return this.customAccentColor;
    }
    const preset = ACCENT_PRESETS.find((p) => p.id === this.presetId) ?? ACCENT_PRESETS[0];
    return this.theme === "dark" ? preset.dark : preset.light;
  });

  readonly effectiveMotion = $derived.by<MotionLevel>(() => {
    if (this.motionLevel === "off") {
      return "off";
    }
    if (
      typeof window !== "undefined" &&
      window.matchMedia?.("(prefers-reduced-motion: reduce)").matches
    ) {
      return this.motionLevel === "reduced" ? "off" : "reduced";
    }
    return this.motionLevel;
  });

  constructor() {
    if (typeof localStorage !== "undefined") {
      try {
        const savedPref = localStorage.getItem("harbor.themePreference") ?? localStorage.getItem("harbor.theme");
        if (savedPref === "light" || savedPref === "dark" || savedPref === "system") {
          this.themePreference = savedPref;
        }
        const savedPreset = localStorage.getItem("harbor.accentPreset");
        if (savedPreset && ACCENT_PRESETS.some((p) => p.id === savedPreset)) {
          this.presetId = savedPreset;
        }
        const savedCustom = localStorage.getItem("harbor.customAccent");
        if (isHexColor(savedCustom)) {
          this.customAccentColor = savedCustom;
        }
        const savedGpu = localStorage.getItem("harbor.gpuProfile");
        if (savedGpu === "standard" || savedGpu === "low") {
          this.gpuProfile = savedGpu;
        }
        const savedMotion = localStorage.getItem("harbor.motionLevel");
        if (savedMotion === "full" || savedMotion === "reduced" || savedMotion === "off") {
          this.motionLevel = savedMotion;
        }
      } catch {
        // Ignore storage errors
      }
    }
    if (typeof window !== "undefined" && window.matchMedia) {
      const mql = window.matchMedia("(prefers-color-scheme: light)");
      const handler = (ev: MediaQueryListEvent) => {
        this.systemTheme = ev.matches ? "light" : "dark";
        if (this.themePreference === "system") {
          this.syncDocument();
        }
      };
      mql.addEventListener?.("change", handler);
    }
    this.syncDocument();
  }

  setLocale(next: LocaleCode): void {
    this.locale = normalizeLocale(next);
    try {
      localStorage.setItem("harbor.locale", this.locale);
    } catch {
      // Ignore
    }
    this.syncDocument();
  }

  setTheme(next: ThemePreference): void {
    this.themePreference = next;
    try {
      localStorage.setItem("harbor.themePreference", next);
      localStorage.setItem("harbor.theme", this.theme);
    } catch {
      // Ignore
    }
    this.syncDocument();
  }

  setAccentPreset(id: string): void {
    if (ACCENT_PRESETS.some((p) => p.id === id)) {
      this.presetId = id;
      this.customAccentColor = null;
      try {
        localStorage.setItem("harbor.accentPreset", id);
        localStorage.removeItem("harbor.customAccent");
      } catch {
        // Ignore
      }
      this.syncDocument();
    }
  }

  setCustomAccent(hex: string | null): void {
    if (hex && isHexColor(hex)) {
      this.customAccentColor = hex;
      try {
        localStorage.setItem("harbor.customAccent", hex);
      } catch {
        // Ignore
      }
    } else {
      this.customAccentColor = null;
      try {
        localStorage.removeItem("harbor.customAccent");
      } catch {
        // Ignore
      }
    }
    this.syncDocument();
  }

  setGpuProfile(profile: GpuProfile): void {
    this.gpuProfile = profile;
    try {
      localStorage.setItem("harbor.gpuProfile", profile);
    } catch {
      // Ignore
    }
    this.syncDocument();
  }

  setMotionLevel(level: MotionLevel): void {
    this.motionLevel = level;
    try {
      localStorage.setItem("harbor.motionLevel", level);
    } catch {
      // Ignore
    }
    this.syncDocument();
  }

  setTimeZone(tz: string): void {
    this.timeZoneId = tz || "Asia/Shanghai";
  }

  applyRemoteAppearance(appearance: {
    themePreference?: ThemePreference;
    accentPresetId?: string;
    customAccentColor?: string | null;
    gpuProfile?: GpuProfile;
    motionLevel?: MotionLevel;
    timeZoneId?: string;
  }): void {
    if (appearance.themePreference === "light" || appearance.themePreference === "dark" || appearance.themePreference === "system") {
      this.themePreference = appearance.themePreference;
      try {
        localStorage.setItem("harbor.themePreference", appearance.themePreference);
      } catch {
        // Ignore
      }
    }
    if (appearance.accentPresetId && ACCENT_PRESETS.some((p) => p.id === appearance.accentPresetId)) {
      this.presetId = appearance.accentPresetId;
      try {
        localStorage.setItem("harbor.accentPreset", appearance.accentPresetId);
      } catch {
        // Ignore
      }
    }
    if (appearance.customAccentColor !== undefined) {
      this.customAccentColor = isHexColor(appearance.customAccentColor) ? appearance.customAccentColor : null;
      try {
        if (this.customAccentColor) {
          localStorage.setItem("harbor.customAccent", this.customAccentColor);
        } else {
          localStorage.removeItem("harbor.customAccent");
        }
      } catch {
        // Ignore
      }
    }
    if (appearance.gpuProfile === "standard" || appearance.gpuProfile === "low") {
      this.gpuProfile = appearance.gpuProfile;
      try {
        localStorage.setItem("harbor.gpuProfile", appearance.gpuProfile);
      } catch {
        // Ignore
      }
    }
    if (appearance.motionLevel === "full" || appearance.motionLevel === "reduced" || appearance.motionLevel === "off") {
      this.motionLevel = appearance.motionLevel;
      try {
        localStorage.setItem("harbor.motionLevel", appearance.motionLevel);
      } catch {
        // Ignore
      }
    }
    if (appearance.timeZoneId) {
      this.timeZoneId = appearance.timeZoneId;
    }
    this.syncDocument();
  }

  syncDocument(): void {
    applyHarborDocumentTheme({
      theme: this.theme,
      accentColor: this.accentColor,
      gpuProfile: this.gpuProfile,
      motionLevel: this.effectiveMotion,
      locale: this.locale,
    });
  }
}

export const harborEnv = new HarborEnvironmentState();

/**
 * 为组件或模块创建绑定全局 harborEnv.locale 信号的响应式翻译函数 t(key, params)。
 */
export function createReactiveTranslator(catalog: TranslationCatalog) {
  return (key: string, params?: TranslationParams): string =>
    translateMessage(catalog, harborEnv.locale, key, params);
}
