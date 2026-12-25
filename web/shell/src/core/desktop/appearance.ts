import type { GpuProfile, MotionLevel, ThemePreference } from "@harbor/app-sdk";

export interface WallpaperPreset {
  readonly id: string;
  readonly nameZh: string;
  readonly nameEn: string;
  readonly background: string;
}

export const WALLPAPER_PRESETS: readonly WallpaperPreset[] = [
  {
    id: "aurora",
    nameZh: "极光",
    nameEn: "Aurora",
    background: "url('/wallpapers/aurora.svg') center / cover no-repeat, #1d5ca0",
  },
  {
    id: "deep-harbor",
    nameZh: "深港灯塔",
    nameEn: "Deep Harbor",
    background: "url('/login-assets/deep-harbor.png') center / cover no-repeat, #06172a",
  },
  {
    id: "graphite-gateway",
    nameZh: "石墨门户",
    nameEn: "Graphite Gateway",
    background: "url('/login-assets/graphite-gateway.png') center / cover no-repeat, #111921",
  },
  {
    id: "quiet-console",
    nameZh: "静谧控制台",
    nameEn: "Quiet Console",
    background: "url('/login-assets/quiet-console.png') center / cover no-repeat, #10212b",
  },
  {
    id: "dusk",
    nameZh: "暮色",
    nameEn: "Dusk",
    background:
      "radial-gradient(ellipse at 75% 20%, #dbac8188, transparent 50%), linear-gradient(135deg, #34293e, #6b485c 60%, #99705e)",
  },
  {
    id: "forest",
    nameZh: "林间",
    nameEn: "Forest",
    background:
      "radial-gradient(ellipse at 20% 20%, #78a69666, transparent 60%), linear-gradient(145deg, #112f2b, #2c4e3f 60%, #1d302a)",
  },
  {
    id: "solid",
    nameZh: "纯色",
    nameEn: "Solid Color",
    background: "#12243b",
  },
];

export interface DesktopAppearanceSettings {
  readonly themePreference: ThemePreference;
  readonly accentPresetId: string;
  readonly customAccentColor: string | null;
  readonly wallpaperId: string;
  readonly backgroundColor: string;
  readonly gpuProfile: GpuProfile;
  readonly motionLevel: MotionLevel;
  readonly shortcutAppIds: string[];
}

export const DEFAULT_APPEARANCE: DesktopAppearanceSettings = {
  themePreference: "dark",
  accentPresetId: "win-blue",
  customAccentColor: null,
  wallpaperId: "deep-harbor",
  backgroundColor: "#12243b",
  gpuProfile: "standard",
  motionLevel: "full",
  shortcutAppIds: [
    "harbor-file",
    "harbor-terminal",
    "app-store",
    "harbor-resources",
    "harbor-disks",
    "harbor-services",
    "harbor-apt",
    "harbor-net",
    "ai-playground",
    "calculator",
    "calendar",
    "memos",
  ],
};

export function resolveWallpaperCss(wallpaperId: string, solidColor: string): string {
  if (wallpaperId === "solid") {
    return /^#[0-9a-fA-F]{6}$/.test(solidColor) ? solidColor : "#12243b";
  }
  const found = WALLPAPER_PRESETS.find((w) => w.id === wallpaperId);
  return found?.background ?? WALLPAPER_PRESETS[0]!.background;
}

export const APPEARANCE_APP_ID = "__desktop__";
export const APPEARANCE_KEY = "appearance:v1";
export const LOCK_VERIFIER_KEY = "screen-lock:v1";
