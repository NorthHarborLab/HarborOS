/**
 * Svelte 5 Runes 响应式全局语言、时区与 Win11 主题状态中心。
 * 切换语言或主题时，整个桌面及所有打开的 T0 同源工具窗口 0 刷新实时重绘。
 */

import {
  applyHarborDocumentTheme,
  type GpuProfile,
  type ThemeMode,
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
  { id: "win-blue", light: "#0067c0", dark: "#60cdff", labelZh: "Windows 默认蓝", labelEn: "Windows Blue" },
  { id: "seafoam", light: "#008272", dark: "#4ad4c2", labelZh: "海沫青", labelEn: "Seafoam Teal" },
  { id: "iris", light: "#5c2d91", dark: "#b4a0ff", labelZh: "鸢尾紫", labelEn: "Iris Purple" },
  { id: "crimson", light: "#a4262c", dark: "#ff99a4", labelZh: "绯红", labelEn: "Crimson" },
  { id: "forest", light: "#107c10", dark: "#6ccb5f", labelZh: "松林绿", labelEn: "Forest Green" },
  { id: "slate", light: "#4a5459", dark: "#9fb0b8", labelZh: "岩石灰", labelEn: "Slate Gray" },
] as const;

class HarborEnvironmentState {
  locale = $state<LocaleCode>(detectInitialLocale());
  theme = $state<ThemeMode>("dark");
  presetId = $state<string>("win-blue");
  timeZoneId = $state<string>("Asia/Shanghai");
  gpuProfile = $state<GpuProfile>(detectRecommendedGpuProfile());

  readonly accentColor = $derived.by(() => {
    const preset = ACCENT_PRESETS.find((p) => p.id === this.presetId) ?? ACCENT_PRESETS[0];
    return this.theme === "dark" ? preset.dark : preset.light;
  });

  constructor() {
    if (typeof localStorage !== "undefined") {
      try {
        const savedTheme = localStorage.getItem("harbor.theme");
        if (savedTheme === "light" || savedTheme === "dark") {
          this.theme = savedTheme;
        }
        const savedPreset = localStorage.getItem("harbor.accentPreset");
        if (savedPreset && ACCENT_PRESETS.some((p) => p.id === savedPreset)) {
          this.presetId = savedPreset;
        }
        const savedGpu = localStorage.getItem("harbor.gpuProfile");
        if (savedGpu === "standard" || savedGpu === "low") {
          this.gpuProfile = savedGpu;
        }
      } catch {
        // Ignore storage errors
      }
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

  setTheme(next: ThemeMode): void {
    this.theme = next;
    try {
      localStorage.setItem("harbor.theme", next);
    } catch {
      // Ignore
    }
    this.syncDocument();
  }

  setAccentPreset(id: string): void {
    if (ACCENT_PRESETS.some((p) => p.id === id)) {
      this.presetId = id;
      try {
        localStorage.setItem("harbor.accentPreset", id);
      } catch {
        // Ignore
      }
      this.syncDocument();
    }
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

  setTimeZone(tz: string): void {
    this.timeZoneId = tz || "Asia/Shanghai";
  }

  syncDocument(): void {
    applyHarborDocumentTheme({
      theme: this.theme,
      accentColor: this.accentColor,
      gpuProfile: this.gpuProfile,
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
