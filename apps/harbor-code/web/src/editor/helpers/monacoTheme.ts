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

  const surfaceFallback: RgbaTuple = isDark
    ? { r: 39, g: 39, b: 39, a: 1 }
    : { r: 255, g: 255, b: 255, a: 1 };
  const mutedFallback: RgbaTuple = isDark
    ? { r: 28, g: 28, b: 28, a: 1 }
    : { r: 249, g: 249, b: 249, a: 1 };
  const elevatedFallback: RgbaTuple = isDark
    ? { r: 44, g: 44, b: 44, a: 1 }
    : { r: 255, g: 255, b: 255, a: 1 };
  const subtleFallback: RgbaTuple = isDark
    ? { r: 50, g: 50, b: 50, a: 1 }
    : { r: 240, g: 240, b: 240, a: 1 };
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
  const onAccentFallback: RgbaTuple = isDark
    ? { r: 0, g: 0, b: 0, a: 1 }
    : { r: 255, g: 255, b: 255, a: 1 };
  const dangerFallback: RgbaTuple = isDark
    ? { r: 255, g: 153, b: 164, a: 1 }
    : { r: 196, g: 43, b: 28, a: 1 };
  const successFallback: RgbaTuple = isDark
    ? { r: 108, g: 203, b: 95, a: 1 }
    : { r: 15, g: 123, b: 15, a: 1 };
  const warningFallback: RgbaTuple = isDark
    ? { r: 252, g: 225, b: 0, a: 1 }
    : { r: 157, g: 93, b: 0, a: 1 };

  return {
    mode,
    surface: resolveTokenViaDom("--surface", surfaceFallback),
    surfaceMuted: resolveTokenViaDom("--surface-muted", mutedFallback),
    surfaceElevated: resolveTokenViaDom("--surface-elevated", elevatedFallback),
    surfaceSubtle: resolveTokenViaDom("--surface-subtle", subtleFallback),
    text: resolveTokenViaDom("--text", textFallback),
    textStrong: resolveTokenViaDom("--text-strong", textStrongFallback),
    textMuted: resolveTokenViaDom("--text-muted", textMutedFallback),
    textSubtle: resolveTokenViaDom("--text-subtle", textSubtleFallback),
    border: resolveTokenViaDom("--border", borderFallback),
    borderStrong: resolveTokenViaDom("--border-strong", borderStrongFallback),
    accent: resolveTokenViaDom("--accent", accentFallback),
    onAccent: resolveTokenViaDom("--on-accent", onAccentFallback),
    danger: resolveTokenViaDom("--danger", dangerFallback),
    success: resolveTokenViaDom("--success", successFallback),
    warning: resolveTokenViaDom("--warning", warningFallback),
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

// 每行分别对应 Rider Dark、Rider Light 和 VS Code Dark+。
// 同时覆盖 Monaco 的 Monarch 标记、语义标记及常见 TextMate 作用域。
const tokenColors = [
  ["BCBEC4", "080808", "D4D4D4", "identifier variable variable.other local"],
  ["7A8A82", "758375", "6A9955", "comment"],
  [
    "6AAB73",
    "5F826B",
    "608B4E",
    "comment.doc comment.block.documentation comment.line.documentation",
  ],
  ["6AAB73", "067D17", "CE9178", "string string.value attribute.value meta.embedded.string"],
  ["CF8E6D", "0033B3", "569CD6", "keyword storage modifier storage.modifier constant.language"],
  ["C77DBB", "871094", "C586C0", "keyword.control keyword.flow keyword.control.flow"],
  ["2AACB8", "1750EB", "B5CEA8", "number number.hex number.float constant.numeric"],
  ["56A8F5", "00627A", "D7BA7D", "string.escape constant.character.escape"],
  ["B3AE60", "067D17", "D16969", "regexp string.regexp regexp.escape"],
  [
    "56B6C2",
    "00627A",
    "4EC9B0",
    "type type.identifier typeParameter entity.name.type support.type storage.type struct namespace",
  ],
  ["6FC2B0", "007E76", "4EC9B0", "class entity.name.class entity.name.type.class support.class"],
  ["69C3C6", "007487", "B8D7A3", "interface entity.name.type.interface entity.name.interface"],
  ["75BFC4", "00627A", "4EC9B0", "enum entity.name.type.enum entity.name.enum"],
  [
    "56A8F5",
    "0066BB",
    "DCDCAA",
    "function entity.name.function support.function variable.function",
  ],
  [
    "FFC66D",
    "0066BB",
    "DCDCAA",
    "method entity.name.function.method entity.name.method support.method",
  ],
  [
    "C77DBB",
    "871094",
    "9CDCFE",
    "property field variable.other.property variable.other.field entity.name.property string.key key",
  ],
  ["D4D4D4", "30343B", "9CDCFE", "parameter variable.parameter entity.name.parameter"],
  [
    "C77DBB",
    "871094",
    "4FC1FF",
    "constant enumMember variable.other.constant variable.readonly entity.name.constant",
  ],
  [
    "B3AE60",
    "9E6500",
    "DCDCAA",
    "decorator annotation entity.name.function.decorator storage.type.annotation",
  ],
  ["E8BF6A", "0033B3", "569CD6", "tag entity.name.tag delimiter.html"],
  [
    "BABABA",
    "174AD4",
    "9CDCFE",
    "attribute.name entity.other.attribute-name support.type.property-name",
  ],
  ["BCBEC4", "303030", "D4D4D4", "operator keyword.operator"],
  [
    "A1A7B3",
    "45494A",
    "D4D4D4",
    "delimiter punctuation delimiter.bracket delimiter.parenthesis delimiter.square delimiter.curly",
  ],
] as const;

function syntaxTheme(
  mode: HostSemanticPalette["mode"],
  palette: HostSemanticPalette,
  vscode: boolean,
) {
  const dark = mode === "dark";
  const data = buildMonacoThemeData(palette);
  data.base = dark ? "vs-dark" : "vs";
  const index = vscode ? 2 : dark ? 0 : 1;
  data.rules = tokenColors.flatMap((row) =>
    row[3].split(" ").map((token) => ({ token, foreground: row[index] })),
  );
  const background = vscode ? "#1E1E1E" : dark ? "#1E1F22" : "#FFFFFF";
  const foreground = vscode ? "#D4D4D4" : dark ? "#BCBEC4" : "#080808";
  Object.assign(data.colors, {
    "editor.background": background,
    "editor.foreground": foreground,
    "editorGutter.background": background,
    "editorCursor.foreground": foreground,
    "editorLineNumber.foreground": dark ? "#858995" : "#767980",
    "editorLineNumber.activeForeground": foreground,
    "editor.selectionBackground": vscode ? "#264F78" : dark ? "#214283" : "#A6D2FF",
    "editor.inactiveSelectionBackground": dark ? "#3D4655" : "#DCE3EB",
    "editor.lineHighlightBackground": dark ? "#FFFFFF08" : "#00000008",
    "editorIndentGuide.background1": dark ? "#393B40" : "#E0E0E0",
    "editorIndentGuide.activeBackground1": dark ? "#60636A" : "#B0B0B0",
    "editorBracketMatch.background": dark ? "#45627370" : "#D4E7FF",
    "editorBracketMatch.border": dark ? "#747A80" : "#9BBADD",
  });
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
    ? "harbor-extension"
    : colorScheme === "vscode-dark"
      ? "harbor-vscode-dark"
      : "harbor-rider-" + mode;
  monacoApi.editor.defineTheme(themeName, data);
  monacoApi.editor.setTheme(themeName);
  return themeName;
}
