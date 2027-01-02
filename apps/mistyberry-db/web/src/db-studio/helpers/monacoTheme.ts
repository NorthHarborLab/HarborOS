import type * as Monaco from "monaco-editor/esm/vs/editor/editor.api";

export interface RgbaTuple {
  r: number;
  g: number;
  b: number;
  a: number;
}

function clampByte(n: number): number {
  return Math.max(0, Math.min(255, Math.round(n)));
}

function byteHex(n: number): string {
  return clampByte(n).toString(16).padStart(2, "0");
}

export function formatMonacoHex(rgba: RgbaTuple, allowAlpha = true): string {
  const prefix = String.fromCharCode(35);
  const rgbPart = `${byteHex(rgba.r)}${byteHex(rgba.g)}${byteHex(rgba.b)}`;
  if (!allowAlpha || rgba.a >= 0.999) {
    return `${prefix}${rgbPart}`;
  }
  const alphaByte = clampByte(rgba.a * 255);
  return `${prefix}${rgbPart}${byteHex(alphaByte)}`;
}

export function parseCssColorToRgba(raw: string): RgbaTuple | null {
  const value = raw.trim();
  if (!value) return null;

  if (value.charCodeAt(0) === 35) {
    const hex = value.slice(1);
    if (hex.length === 3 || hex.length === 4) {
      const r = parseInt(hex[0]! + hex[0]!, 16);
      const g = parseInt(hex[1]! + hex[1]!, 16);
      const b = parseInt(hex[2]! + hex[2]!, 16);
      const a = hex.length === 4 ? parseInt(hex[3]! + hex[3]!, 16) / 255 : 1;
      if ([r, g, b, a].every(Number.isFinite)) return { r, g, b, a };
    } else if (hex.length === 6 || hex.length === 8) {
      const r = parseInt(hex.slice(0, 2), 16);
      const g = parseInt(hex.slice(2, 4), 16);
      const b = parseInt(hex.slice(4, 6), 16);
      const a = hex.length === 8 ? parseInt(hex.slice(6, 8), 16) / 255 : 1;
      if ([r, g, b, a].every(Number.isFinite)) return { r, g, b, a };
    }
    return null;
  }

  const fnMatch = /^rgba?\((.+)\)$/i.exec(value);
  if (fnMatch?.[1]) {
    const inner = fnMatch[1].trim();
    const slashParts = inner.split("/");
    const colorPart = (slashParts[0] ?? "").trim();
    const channels = colorPart.includes(",")
      ? colorPart.split(",").map((s) => s.trim())
      : colorPart.split(/\s+/).filter(Boolean);
    if (channels.length < 3) return null;

    const parseChannel = (token: string): number => {
      if (token.endsWith("%")) {
        return (parseFloat(token.slice(0, -1)) / 100) * 255;
      }
      return parseFloat(token);
    };

    const r = parseChannel(channels[0]!);
    const g = parseChannel(channels[1]!);
    const b = parseChannel(channels[2]!);
    let a = 1;
    const rawAlpha = slashParts[1]?.trim() ?? channels[3]?.trim();
    if (rawAlpha !== undefined && rawAlpha.length > 0) {
      a = rawAlpha.endsWith("%") ? parseFloat(rawAlpha.slice(0, -1)) / 100 : parseFloat(rawAlpha);
    }
    if ([r, g, b, a].every(Number.isFinite)) {
      return {
        r: clampByte(r),
        g: clampByte(g),
        b: clampByte(b),
        a: Math.max(0, Math.min(1, a)),
      };
    }
  }

  return null;
}

export function withAlpha(base: RgbaTuple, alpha: number): RgbaTuple {
  return {
    r: base.r,
    g: base.g,
    b: base.b,
    a: Math.max(0, Math.min(1, alpha)),
  };
}

function resolveTokenViaDom(tokenName: string, fallback: RgbaTuple): RgbaTuple {
  if (typeof document === "undefined" || typeof getComputedStyle !== "function") {
    return fallback;
  }
  const root = document.documentElement;
  const directRaw = getComputedStyle(root).getPropertyValue(tokenName).trim();
  if (directRaw) {
    const directParsed = parseCssColorToRgba(directRaw);
    if (directParsed) return directParsed;
  }
  if (!document.body) return fallback;
  const probe = document.createElement("span");
  probe.style.position = "fixed";
  probe.style.pointerEvents = "none";
  probe.style.opacity = "0";
  probe.style.color = `var(${tokenName})`;
  document.body.appendChild(probe);
  try {
    const computedColor = getComputedStyle(probe).color;
    return parseCssColorToRgba(computedColor) ?? fallback;
  } finally {
    probe.remove();
  }
}

export interface HostSemanticPalette {
  mode: "light" | "dark";
  surface: RgbaTuple;
  surfaceMuted: RgbaTuple;
  surfaceElevated: RgbaTuple;
  text: RgbaTuple;
  textStrong: RgbaTuple;
  textMuted: RgbaTuple;
  textSubtle: RgbaTuple;
  border: RgbaTuple;
  borderStrong: RgbaTuple;
  accent: RgbaTuple;
}

export function readHostSemanticPalette(): HostSemanticPalette {
  const isDark =
    typeof document !== "undefined" && document.documentElement.dataset.theme === "dark";
  const mode: "light" | "dark" = isDark ? "dark" : "light";

  const surfaceFallback: RgbaTuple = isDark
    ? { r: 39, g: 39, b: 39, a: 1 }
    : { r: 255, g: 255, b: 255, a: 1 };
  const mutedFallback: RgbaTuple = isDark
    ? { r: 28, g: 28, b: 28, a: 1 }
    : { r: 249, g: 249, b: 249, a: 1 };
  const elevatedFallback: RgbaTuple = isDark
    ? { r: 44, g: 44, b: 44, a: 1 }
    : { r: 255, g: 255, b: 255, a: 1 };
  const textFallback: RgbaTuple = isDark
    ? { r: 230, g: 230, b: 230, a: 1 }
    : { r: 50, g: 50, b: 50, a: 1 };
  const textStrongFallback: RgbaTuple = isDark
    ? { r: 255, g: 255, b: 255, a: 1 }
    : { r: 27, g: 27, b: 27, a: 1 };
  const textMutedFallback: RgbaTuple = isDark
    ? { r: 197, g: 197, b: 197, a: 1 }
    : { r: 96, g: 96, b: 96, a: 1 };
  const textSubtleFallback: RgbaTuple = isDark
    ? { r: 141, g: 141, b: 141, a: 1 }
    : { r: 138, g: 138, b: 138, a: 1 };
  const borderFallback: RgbaTuple = isDark
    ? { r: 255, g: 255, b: 255, a: 0.08 }
    : { r: 229, g: 229, b: 229, a: 1 };
  const borderStrongFallback: RgbaTuple = isDark
    ? { r: 255, g: 255, b: 255, a: 0.14 }
    : { r: 204, g: 204, b: 204, a: 1 };
  const accentFallback: RgbaTuple = isDark
    ? { r: 96, g: 205, b: 255, a: 1 }
    : { r: 0, g: 103, b: 192, a: 1 };

  return {
    mode,
    surface: resolveTokenViaDom("--surface", surfaceFallback),
    surfaceMuted: resolveTokenViaDom("--surface-muted", mutedFallback),
    surfaceElevated: resolveTokenViaDom("--surface-elevated", elevatedFallback),
    text: resolveTokenViaDom("--text", textFallback),
    textStrong: resolveTokenViaDom("--text-strong", textStrongFallback),
    textMuted: resolveTokenViaDom("--text-muted", textMutedFallback),
    textSubtle: resolveTokenViaDom("--text-subtle", textSubtleFallback),
    border: resolveTokenViaDom("--border", borderFallback),
    borderStrong: resolveTokenViaDom("--border-strong", borderStrongFallback),
    accent: resolveTokenViaDom("--accent", accentFallback),
  };
}

export function buildMonacoThemeData(
  palette: HostSemanticPalette,
): Monaco.editor.IStandaloneThemeData {
  const isDark = palette.mode === "dark";
  return {
    base: isDark ? "vs-dark" : "vs",
    inherit: true,
    rules: [],
    colors: {
      "editor.background": formatMonacoHex(palette.surface, false),
      "editor.foreground": formatMonacoHex(palette.text, false),
      "editorLineNumber.foreground": formatMonacoHex(palette.textSubtle, false),
      "editorLineNumber.activeForeground": formatMonacoHex(palette.textStrong, false),
      "editorCursor.foreground": formatMonacoHex(palette.accent, false),
      "editor.selectionBackground": formatMonacoHex(
        withAlpha(palette.accent, isDark ? 0.28 : 0.2),
        true,
      ),
      "editor.inactiveSelectionBackground": formatMonacoHex(
        withAlpha(palette.accent, isDark ? 0.16 : 0.12),
        true,
      ),
      "editor.lineHighlightBackground": formatMonacoHex(
        withAlpha(palette.text, isDark ? 0.05 : 0.035),
        true,
      ),
      "editorGutter.background": formatMonacoHex(palette.surface, false),
      "editorWidget.background": formatMonacoHex(palette.surfaceElevated, false),
      "editorWidget.foreground": formatMonacoHex(palette.text, false),
      "editorWidget.border": formatMonacoHex(palette.borderStrong, true),
      "editorSuggestWidget.background": formatMonacoHex(palette.surfaceElevated, false),
      "editorSuggestWidget.border": formatMonacoHex(palette.borderStrong, true),
      "editorSuggestWidget.selectedBackground": formatMonacoHex(
        withAlpha(palette.accent, isDark ? 0.24 : 0.14),
        true,
      ),
      "input.background": formatMonacoHex(palette.surfaceMuted, false),
      "input.foreground": formatMonacoHex(palette.text, false),
      "input.border": formatMonacoHex(palette.borderStrong, true),
      focusBorder: formatMonacoHex(palette.accent, false),
      "editorIndentGuide.background1": formatMonacoHex(palette.border, true),
      "editorIndentGuide.activeBackground1": formatMonacoHex(palette.borderStrong, true),
      "scrollbarSlider.background": formatMonacoHex(
        withAlpha(palette.textMuted, isDark ? 0.28 : 0.24),
        true,
      ),
      "scrollbarSlider.hoverBackground": formatMonacoHex(withAlpha(palette.accent, 0.45), true),
      "scrollbarSlider.activeBackground": formatMonacoHex(palette.accent, false),
    },
  };
}

export function syncMonacoThemeFromDocument(monacoApi: typeof Monaco): string {
  const palette = readHostSemanticPalette();
  const themeName = palette.mode === "dark" ? "mistyberry-db-dark" : "mistyberry-db-light";
  monacoApi.editor.defineTheme(themeName, buildMonacoThemeData(palette));
  monacoApi.editor.setTheme(themeName);
  return themeName;
}
