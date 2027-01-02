import type { EditorTypographyPreferences } from "../workspace/layout";
import { categories, category } from "../extensions/tokens";
import type { Theme } from "../extensions/types";
import type * as Monaco from "monaco-editor";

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
  surfaceSubtle: RgbaTuple;
  text: RgbaTuple;
  textStrong: RgbaTuple;
  textMuted: RgbaTuple;
  textSubtle: RgbaTuple;
  border: RgbaTuple;
  borderStrong: RgbaTuple;
  accent: RgbaTuple;
  onAccent: RgbaTuple;
  danger: RgbaTuple;
  success: RgbaTuple;
  warning: RgbaTuple;
}

export function readHostSemanticPalette(): HostSemanticPalette {
  const isDark =
    typeof document !== "undefined" && document.documentElement.dataset.theme === "dark";
  const mode: "light" | "dark" = isDark ? "dark" : "light";

  // 离线预览可能没有 DOM, 此时仅提供对比鲜明的默认前景与背景。
  const ink = isDark ? 255 : 0;
  const paper = 255 - ink;
  const surfaceFallback = { r: paper, g: paper, b: paper, a: 1 };
  const textFallback = { r: ink, g: ink, b: ink, a: 1 };
  return {
    mode,
    surface: resolveTokenViaDom("--surface", surfaceFallback),
    surfaceMuted: resolveTokenViaDom("--surface-muted", surfaceFallback),
    surfaceElevated: resolveTokenViaDom("--surface-elevated", surfaceFallback),
    surfaceSubtle: resolveTokenViaDom("--surface-subtle", surfaceFallback),
    text: resolveTokenViaDom("--text", textFallback),
    textStrong: resolveTokenViaDom("--text-strong", textFallback),
    textMuted: resolveTokenViaDom("--text-muted", textFallback),
    textSubtle: resolveTokenViaDom("--text-subtle", textFallback),
    border: resolveTokenViaDom("--border", textFallback),
    borderStrong: resolveTokenViaDom("--border-strong", textFallback),
    accent: resolveTokenViaDom("--accent", textFallback),
    onAccent: resolveTokenViaDom("--on-accent", surfaceFallback),
    danger: resolveTokenViaDom("--danger", textFallback),
    success: resolveTokenViaDom("--success", textFallback),
    warning: resolveTokenViaDom("--warning", textFallback),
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
      "editorSuggestWidget.foreground": formatMonacoHex(palette.text, false),
      "editorSuggestWidget.selectedForeground": formatMonacoHex(palette.textStrong, false),
      "editorSuggestWidget.selectedIconForeground": formatMonacoHex(palette.textStrong, false),
      "editorSuggestWidget.focusHighlightForeground": formatMonacoHex(palette.textStrong, false),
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
      "diffEditor.insertedTextBackground": formatMonacoHex(
        withAlpha(palette.success, isDark ? 0.2 : 0.16),
        true,
      ),
      "diffEditor.removedTextBackground": formatMonacoHex(
        withAlpha(palette.danger, isDark ? 0.22 : 0.16),
        true,
      ),
      "diffEditor.insertedLineBackground": formatMonacoHex(
        withAlpha(palette.success, isDark ? 0.12 : 0.1),
        true,
      ),
      "diffEditor.removedLineBackground": formatMonacoHex(
        withAlpha(palette.danger, isDark ? 0.14 : 0.1),
        true,
      ),
      "scrollbarSlider.background": formatMonacoHex(
        withAlpha(palette.textMuted, isDark ? 0.28 : 0.24),
        true,
      ),
      "scrollbarSlider.hoverBackground": formatMonacoHex(withAlpha(palette.accent, 0.45), true),
      "scrollbarSlider.activeBackground": formatMonacoHex(palette.accent, false),
    },
  };
}

// 以语义色区分 Rider 和 VS Code 语法角色, 同时覆盖 Monarch 和 TextMate 标记。
const syntaxRoles = [
  ["text", "text", "identifier variable variable.other local"],
  ["textMuted", "success", "comment"],
  ["success", "success", "comment.doc comment.block.documentation comment.line.documentation"],
  ["success", "warning", "string string.value attribute.value meta.embedded.string"],
  ["warning", "accent", "keyword storage modifier storage.modifier constant.language"],
  ["danger", "danger", "keyword.control keyword.flow keyword.control.flow"],
  ["accent", "success", "number number.hex number.float constant.numeric"],
  ["accent", "accent", "string.escape constant.character.escape"],
  ["warning", "warning", "regexp string.regexp regexp.escape"],
  [
    "accent",
    "accent",
    "type type.identifier typeParameter entity.name.type support.type storage.type struct namespace",
  ],
  ["success", "accent", "class entity.name.class entity.name.type.class support.class"],
  ["accent", "success", "interface entity.name.type.interface entity.name.interface"],
  ["accent", "accent", "enum entity.name.type.enum entity.name.enum"],
  ["accent", "warning", "function entity.name.function support.function variable.function"],
  ["warning", "warning", "method entity.name.function.method entity.name.method support.method"],
  [
    "danger",
    "accent",
    "property field variable.other.property variable.other.field entity.name.property string.key key",
  ],
  ["text", "accent", "parameter variable.parameter entity.name.parameter"],
  [
    "accent",
    "accent",
    "constant enumMember variable.other.constant variable.readonly entity.name.constant",
  ],
  [
    "warning",
    "warning",
    "decorator annotation entity.name.function.decorator storage.type.annotation",
  ],
  ["warning", "accent", "tag entity.name.tag delimiter.html"],
  ["accent", "accent", "attribute.name entity.other.attribute-name support.type.property-name"],
  ["text", "text", "operator keyword.operator"],
  [
    "textMuted",
    "textMuted",
    "delimiter punctuation delimiter.bracket delimiter.parenthesis delimiter.square delimiter.curly",
  ],
] as const;

function syntaxTheme(
  mode: HostSemanticPalette["mode"],
  palette: HostSemanticPalette,
  vscode: boolean,
) {
  // 用户可以单独设置编辑器明暗模式。与宿主相反时继承 Monaco 对应模式的前景与背景。
  const data = buildMonacoThemeData(palette);
  data.base = mode === "dark" ? "vs-dark" : "vs";
  if (mode !== palette.mode) {
    data.colors = {};
    return data;
  }
  data.rules = syntaxRoles.flatMap(([rider, vs, selectors]) => {
    const foreground = formatMonacoHex(palette[vscode ? vs : rider], false).slice(1);
    return selectors.split(" ").map((token) => ({ token, foreground }));
  });
  data.colors["editorBracketMatch.background"] = formatMonacoHex(withAlpha(palette.accent, 0.2));
  data.colors["editorBracketMatch.border"] = formatMonacoHex(palette.borderStrong);
  return data;
}

export function buildRiderTheme(mode: "dark" | "light", palette: HostSemanticPalette) {
  return syntaxTheme(mode, palette, false);
}
export function buildVsCodeDarkTheme(palette: HostSemanticPalette) {
  return syntaxTheme("dark", palette, true);
}

export function syncMonacoThemeFromDocument(
  monacoApi: typeof Monaco,
  theme?: Theme,
  colorScheme: EditorTypographyPreferences["colorScheme"] = theme ? "extension" : "rider-auto",
): string {
  const palette = readHostSemanticPalette();
  const custom = colorScheme === "extension" ? theme : undefined;
  const mode = custom
    ? custom.dark
      ? "dark"
      : "light"
    : colorScheme === "rider-dark"
      ? "dark"
      : colorScheme === "rider-light"
        ? "light"
        : palette.mode;
  const data =
    colorScheme === "vscode-dark" ? buildVsCodeDarkTheme(palette) : buildRiderTheme(mode, palette);
  if (custom) {
    data.colors = { ...data.colors, ...custom.colors };
    if (custom.colors["editor.background"] && !custom.colors["editorGutter.background"])
      data.colors["editorGutter.background"] = custom.colors["editor.background"];
    const aliases = new Map<string, string>();
    for (const rule of custom.rules) {
      const token = categories[category([rule.token])];
      if (token && token !== "identifier") aliases.set(token, rule.foreground);
    }
    data.rules.push(
      ...Array.from(aliases, ([token, foreground]) => ({ token, foreground })),
      ...custom.rules,
    );
  }
  const themeName = custom
    ? "mistyberry-extension"
    : colorScheme === "vscode-dark"
      ? "mistyberry-vscode-dark"
      : "mistyberry-rider-" + mode;
  monacoApi.editor.defineTheme(themeName, data);
  monacoApi.editor.setTheme(themeName);
  return themeName;
}
